import Cocoa
import Carbon
import Core

/// CGEventTap -> Engine -> synthetic events. Runs entirely on the main thread;
/// typed text is kept in memory only and never logged.
final class KeyboardService {
    /// Tags the events we post ourselves.
    private static let ownMark: Int64 = 0x41484501

    private static let letters: [Int: Character] = [
        0: "a", 11: "b", 8: "c", 2: "d", 14: "e", 3: "f", 5: "g", 4: "h", 34: "i", 38: "j", 40: "k",
        37: "l", 46: "m", 45: "n", 31: "o", 35: "p", 12: "q", 15: "r", 1: "s", 17: "t", 32: "u",
        9: "v", 13: "w", 7: "x", 16: "y", 6: "z",
    ]
    private static let symbols: [Int: (Character, Character)] = [
        18: ("1", "!"), 19: ("2", "@"), 20: ("3", "#"), 21: ("4", "$"), 23: ("5", "%"), 22: ("6", "^"),
        26: ("7", "&"), 28: ("8", "*"), 25: ("9", "("), 29: ("0", ")"), 27: ("-", "_"), 24: ("=", "+"),
        33: ("[", "{"), 30: ("]", "}"), 42: ("\\", "|"), 41: (";", ":"), 39: ("'", "\""), 43: (",", "<"),
        47: (".", ">"), 44: ("/", "?"), 50: ("`", "~"),
    ]
    private static let returnKey = 36, tabKey = 48, spaceKey = 49, deleteKey = 51
    /// Marks the no-op event that tells us the replayed keys have gone through.
    private static let drainMark: Int64 = 0x41484503
    private static let leftShift = 56, rightShift = 60

    private let engine: Engine
    private let settings: Settings
    private var tap: CFMachPort?
    private var applying = false        // an edit is being typed
    private var draining = false        // replayed keys are still on their way to the app
    private var generation = 0          // bumped when a pending edit must be dropped
    private var editSerial = 0          // identifies the latest edit, for the watchdog
    private var down: Set<Int> = []
    private var held: [CGEvent] = []
    private var swallowed: Set<Int> = []
    private var digitsDown: Set<Int> = []
    private var lastApp = ""

    var onEnabledChanged: (() -> Void)?
    var onPermissionLost: (() -> Void)?

    init(engine: Engine, settings: Settings) {
        self.engine = engine
        self.settings = settings
    }

    /// false when macOS has not granted Accessibility access yet.
    func start() -> Bool {
        let types: [CGEventType] = [.keyDown, .keyUp, .flagsChanged, .leftMouseDown, .rightMouseDown, .otherMouseDown]
        let mask = types.reduce(CGEventMask(0)) { $0 | (1 << CGEventMask($1.rawValue)) }
        let callback: CGEventTapCallBack = { _, type, event, info in
            let service = Unmanaged<KeyboardService>.fromOpaque(info!).takeUnretainedValue()
            return service.handle(type, event) ? nil : Unmanaged.passUnretained(event)
        }
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap,
                                          eventsOfInterest: mask, callback: callback,
                                          userInfo: Unmanaged.passUnretained(self).toOpaque())
        else { return false }
        self.tap = tap
        CFRunLoopAddSource(CFRunLoopGetMain(), CFMachPortCreateRunLoopSource(nil, tap, 0), .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        return true
    }

    func setEnabled(_ enabled: Bool) {
        settings.enabled = enabled
        cancel()
        onEnabledChanged?()
    }

    /// - Returns: true to swallow the event.
    private func handle(_ type: CGEventType, _ event: CGEvent) -> Bool {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            // Re-enabling without permission can freeze all input, so check first.
            if let tap {
                if AXIsProcessTrusted() {
                    CGEvent.tapEnable(tap: tap, enable: true)
                } else {
                    CFMachPortInvalidate(tap)
                    self.tap = nil
                    DispatchQueue.main.async { self.onPermissionLost?() }
                }
            }
            swallowed = []
            digitsDown = []
            down = []
            draining = false
            cancel()
            return false
        }
        let mark = event.getIntegerValueField(.eventSourceUserData)
        if mark == Self.ownMark { return false }
        if mark == Self.drainMark {
            draining = false
            if !applying { drain() }
            return true
        }
        if type == .leftMouseDown || type == .rightMouseDown || type == .otherMouseDown {
            cancel()
            return false
        }

        let code = Int(event.getIntegerValueField(.keyboardEventKeycode))
        if type == .keyUp {
            digitsDown.remove(code)
            down.remove(code)
            return swallowed.remove(code) != nil
        }
        let flags = event.flags
        if type == .flagsChanged {
            // Both Shift keys: flip the last word by hand (device-dependent bits for L and R).
            if settings.enabled, !applying, !draining, code == Self.leftShift || code == Self.rightShift,
               flags.rawValue & 0x6 == 0x6, allowed(), let mode = InputSource.current,
               let edit = engine.force(mode: mode) {
                apply(edit, passed: 0, swallowedKey: nil)
            }
            return false
        }

        down.insert(code)
        if applying || draining || !held.isEmpty {  // keep order: handle after the edit is in
            if let copy = event.copy() { held.append(copy) }
            swallowed.insert(code)
            return true
        }

        return process(event)
    }

    /// - Returns: true to swallow the key.
    private func process(_ event: CGEvent) -> Bool {
        let code = Int(event.getIntegerValueField(.keyboardEventKeycode))
        let flags = event.flags

        // 1+2+3 together pauses, as in version 1.
        if [18, 19, 20].contains(code) {
            digitsDown.insert(code)
            if digitsDown.count == 3 {
                setEnabled(!settings.enabled)
                return false
            }
        }
        if !settings.enabled { return false }

        if flags.contains(.maskCommand) || flags.contains(.maskControl) || flags.contains(.maskAlternate) || !allowed() {
            engine.reset()
            return false
        }

        if code == Self.deleteKey {
            let undo = engine.hasPendingUndo
            let mode = InputSource.current
            guard let edit = engine.backspace(), mode != nil else { return false }
            swallow(code)
            apply(edit, passed: 0, swallowedKey: Self.deleteKey)
            if undo { settings.exceptions = engine.exceptions }
            return true
        }

        guard let mode = InputSource.current else {
            engine.reset()
            return false
        }
        let shift = flags.contains(.maskShift)
        if let letter = Self.letters[code] {
            let upper = Character(letter.uppercased())
            let caps = flags.contains(.maskAlphaShift)
            engine.letter(shift ? upper : letter, shift != caps ? upper : letter, mode: mode)
            return false
        }

        let ch: Character
        if code == Self.spaceKey {
            ch = " "
        } else if code == Self.returnKey && !shift {
            ch = "\n"
        } else if code == Self.tabKey && !shift {
            ch = "\t"
        } else if let pair = Self.symbols[code] {
            ch = shift ? pair.1 : pair.0
        } else if (82...92).contains(code) {        // keypad
            ch = "0"
        } else {
            engine.reset()
            return false
        }
        guard let edit = engine.boundary(ch, mode: mode) else { return false }
        if ch == "\n" || ch == "\t" {
            // Hold Return/Tab back: the text must be fixed before it is sent.
            swallow(code)
            apply(edit, passed: 0, swallowedKey: code)
            return true
        }
        // Space and punctuation go through first, which commits the IME composition.
        apply(edit, passed: 1, swallowedKey: nil)
        return false
    }

    private func allowed() -> Bool {
        if IsSecureEventInputEnabled() { return false }        // password fields
        let app = NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? ""
        if app != lastApp {
            lastApp = app
            engine.reset()
        }
        return !settings.excludedApps.contains(app)
    }

    /// Swallow the matching key-up too, but only if the key is still physically down.
    private func swallow(_ code: Int) {
        if down.contains(code) { swallowed.insert(code) }
    }

    func cancel() {
        generation += 1
        engine.reset()
    }

    /// - Parameters:
    ///   - passed: characters of the trigger key that already reached the app.
    ///   - swallowedKey: key held back for this edit, resent if the edit is dropped.
    private func apply(_ edit: Edit, passed: Int, swallowedKey: Int?) {
        guard InputSource.canSwitch else {
            engine.reset()
            if let swallowedKey { press(swallowedKey) }
            return
        }
        applying = true
        editSerial += 1
        let serial = editSerial
        // Safety net: if the edit chain never reaches finish(), release the keyboard.
        later(1.0) { [self] in
            if applying && serial == editSerial { applying = false; engine.reset(); drain() }
        }
        let started = generation
        let app = NSWorkspace.shared.frontmostApplication?.processIdentifier
        // Leave the tap callback first so a passed-through key is delivered before our edit.
        later(0.015) { [self] in
            let sameApp = NSWorkspace.shared.frontmostApplication?.processIdentifier == app
            guard started == generation, sameApp, !IsSecureEventInputEnabled() else {
                engine.reset()
                if let swallowedKey, sameApp, started == generation { press(swallowedKey) }
                finish()
                return
            }
            // Leaving the Korean source commits a composing syllable, and with the
            // English layout selected the IME cannot reinterpret our events.
            InputSource.select(.en)
            later(0.03) { [self] in
                guard started == generation else {
                    engine.reset()
                    finish()
                    return
                }
                for _ in 0..<(edit.delete + passed) { press(Self.deleteKey) }
                type(edit.text)
                later(0.03) { [self] in
                    InputSource.select(edit.mode)
                    if edit.mode == .ko {
                        // macOS can report Korean without engaging the input method;
                        // switching away and back once makes it take.
                        later(0.03) { [self] in
                            InputSource.select(.en)
                            later(0.03) { [self] in
                                InputSource.select(.ko)
                                later(0.05) { [self] in finish() }
                            }
                        }
                    } else {
                        later(0.02) { [self] in finish() }
                    }
                }
            }
        }
    }

    private func later(_ seconds: Double, _ work: @escaping () -> Void) {
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: work)
    }

    private func finish() {
        applying = false
        if !draining { drain() }
    }

    /// Handles the keys typed during an edit, strictly in order.
    private func drain() {
        var posted = false
        while !applying && !held.isEmpty {
            let event = held.removeFirst()
            if process(event) { continue }               // swallowed by an edit
            event.setIntegerValueField(.eventSourceUserData, value: Self.ownMark)
            event.post(tap: .cghidEventTap)
            if let up = event.copy() {
                up.type = .keyUp
                up.post(tap: .cghidEventTap)
            }
            posted = true
        }
        // New keys stay queued until the replayed ones have passed the tap.
        if posted, let sentinel = CGEvent(keyboardEventSource: nil, virtualKey: 0x7F, keyDown: false) {
            draining = true
            sentinel.setIntegerValueField(.eventSourceUserData, value: Self.drainMark)
            sentinel.post(tap: .cghidEventTap)
            // Safety net: if the marker never comes back through the tap, stop holding keys.
            later(0.5) { [self] in
                if draining { draining = false; if !applying { drain() } }
            }
        }
    }

    private func press(_ code: Int) {
        for down in [true, false] {
            guard let event = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(code), keyDown: down) else { continue }
            event.flags = []
            event.setIntegerValueField(.eventSourceUserData, value: Self.ownMark)
            event.post(tap: .cghidEventTap)
        }
    }

    private func type(_ text: String) {
        for character in text {
            if character == "\n" { press(Self.returnKey); continue }
            if character == "\t" { press(Self.tabKey); continue }
            var units = Array(String(character).utf16)
            for down in [true, false] {
                guard let event = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: down) else { continue }
                event.flags = []
                event.keyboardSetUnicodeString(stringLength: units.count, unicodeString: &units)
                event.setIntegerValueField(.eventSourceUserData, value: Self.ownMark)
                event.post(tap: .cghidEventTap)
            }
        }
    }
}
