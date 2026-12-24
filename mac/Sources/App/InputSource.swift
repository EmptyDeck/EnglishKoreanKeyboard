import Carbon
import Cocoa
import Core

/// Reads and selects the keyboard input source. Call on the main thread only.
enum InputSource {
    private static func string(_ source: TISInputSource, _ key: CFString) -> String {
        guard let pointer = TISGetInputSourceProperty(source, key) else { return "" }
        return Unmanaged<CFString>.fromOpaque(pointer).takeUnretainedValue() as String
    }

    private static func mode(of id: String) -> Lang? {
        // Only 2-beolsik: the engine's key map is meaningless for 3-beolsik.
        if id.contains("Korean.2SetKorean") || id.contains("inputmethod.Korean.2Set") { return .ko }
        // QWERTY layouts only: keys are read by position.
        if ["ABC", "US", "USExtended", "USInternational-PC", "British", "British-PC", "Australian", "Canadian", "Irish"]
            .contains(where: { id == "com.apple.keylayout." + $0 }) { return .en }
        return nil
    }

    static var current: Lang? {
        guard let source = TISCopyCurrentKeyboardInputSource()?.takeRetainedValue() else { return nil }
        return mode(of: string(source, kTISPropertyInputSourceID))
    }

    static var canSwitch: Bool { source(for: .en) != nil && source(for: .ko) != nil }

    static func select(_ target: Lang) {
        if let found = source(for: target) { TISSelectInputSource(found) }
    }

    /// Found sources, so the full list is scanned once instead of on every word.
    private static var cache: [Lang: TISInputSource] = [:]

    private static let watching: Bool = {
        // Forget the cache when the user adds or removes input sources.
        DistributedNotificationCenter.default().addObserver(
            forName: NSNotification.Name("com.apple.Carbon.TISNotifyEnabledKeyboardInputSourcesChanged"),
            object: nil, queue: .main) { _ in cache = [:] }
        return true
    }()

    private static func source(for target: Lang) -> TISInputSource? {
        _ = watching
        if let hit = cache[target] { return hit }
        let filter = [kTISPropertyInputSourceIsSelectCapable as String: true] as CFDictionary
        let list = TISCreateInputSourceList(filter, false)?.takeRetainedValue() as? [TISInputSource]
        let found = list?.first(where: { mode(of: string($0, kTISPropertyInputSourceID)) == target })
        if let found { cache[target] = found }
        return found
    }
}
