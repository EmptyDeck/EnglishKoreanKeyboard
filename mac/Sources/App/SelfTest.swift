import Cocoa
import Core

/// `AutoHangulEnglish --selftest <report.txt>`: types into its own window through the
/// real event tap and input method. Stops as soon as the window loses focus.
final class SelfTest {
    private static let codes: [Character: Int] = [
        "a": 0, "b": 11, "c": 8, "d": 2, "e": 14, "f": 3, "g": 5, "h": 4, "i": 34, "j": 38, "k": 40, "l": 37,
        "m": 46, "n": 45, "o": 31, "p": 35, "q": 12, "r": 15, "s": 1, "t": 17, "u": 32, "v": 9, "w": 13,
        "x": 7, "y": 16, "z": 6, " ": 49, "\n": 36, ".": 47, "\u{8}": 51,
    ]

    private struct Case {
        let name: String
        let mode: Lang
        let keys: String        // "^" = both Shift keys
        let expected: String
        var delay = 0.04
    }

    private let cases = [
        Case(name: "한글을 영어 상태로", mode: .en, keys: "dkssudgktpdy ", expected: "안녕하세요 "),
        Case(name: "영어를 한글 상태로", mode: .ko, keys: "hello ", expected: "hello "),
        Case(name: "영어 그대로", mode: .en, keys: "hello world this is fine ", expected: "hello world this is fine "),
        Case(name: "한글 그대로", mode: .ko, keys: "dkssud qksrkqtmqslek ", expected: "안녕 반갑습니다 "),
        Case(name: "짧은 단어 소급", mode: .en, keys: "sks dhsmf wlqdp rksek ", expected: "난 오늘 집에 간다 "),
        Case(name: "영어 소급", mode: .ko, keys: "I want to go home ", expected: "I want to go home "),
        Case(name: "Enter", mode: .en, keys: "dkssudgktpdy\n", expected: "안녕하세요\n"),
        Case(name: "Enter 한글 상태", mode: .ko, keys: "hello\n", expected: "hello\n"),
        Case(name: "문장부호", mode: .en, keys: "dkssudgktpdy. ", expected: "안녕하세요. "),
        Case(name: "되돌리기", mode: .en, keys: "dkssud \u{8}", expected: "dkssud ", delay: 0.15),
        Case(name: "수동 전환", mode: .en, keys: "rm^", expected: "그", delay: 0.08),
        Case(name: "빠른 타자", mode: .en, keys: "dkssudgktpdy qksrkqtmqslek dhsmf skfTlrk whgsp ",
             expected: "안녕하세요 반갑습니다 오늘 날씨가 좋네 ", delay: 0.008),
    ]

    private let report: URL
    private let reset: () -> Void
    private var window: NSWindow!
    private var text: NSTextView!
    private var steps: [(Double, () -> Void)] = []
    private var log = ""
    private var passed = 0

    init(report: URL, reset: @escaping () -> Void) {
        self.report = report
        self.reset = reset
    }

    func run() {
        NSApp.setActivationPolicy(.regular)
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 640, height: 220),
                          styleMask: [.titled], backing: .buffered, defer: false)
        window.title = "자체 시험 중 - 키보드를 만지지 마세요"
        window.level = .floating
        text = NSTextView(frame: window.contentView!.bounds)
        text.font = .systemFont(ofSize: 18)
        // Autocorrect would rewrite the test words behind our back.
        text.isAutomaticSpellingCorrectionEnabled = false
        text.isAutomaticTextReplacementEnabled = false
        text.isAutomaticQuoteSubstitutionEnabled = false
        text.isContinuousSpellCheckingEnabled = false
        window.contentView!.addSubview(text)
        window.center()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        window.makeFirstResponder(text)

        for test in cases {
            steps.append((0.3, { [self] in
                text.inputContext?.discardMarkedText()
                text.string = ""
                reset()
                InputSource.select(test.mode)
            }))
            var delay = 0.4
            for character in test.keys {
                steps.append((delay, { [self] in press(character) }))
                delay = test.delay
            }
            steps.append((0.9, { [self] in check(test) }))
        }
        steps.append((0.2, { [self] in finish("\(passed)/\(cases.count) passed") }))
        next()
    }

    private func next() {
        guard !steps.isEmpty else { return }
        let (delay, step) = steps.removeFirst()
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [self] in
            guard NSApp.isActive, window.isKeyWindow else {
                finish("ABORT: 창이 포커스를 잃어 중단 (\(passed) passed)")
                return
            }
            step()
            next()
        }
    }

    private func check(_ test: Case) {
        let got = text.string
        let ok = got == test.expected
        if ok { passed += 1 }
        let shown = got.replacingOccurrences(of: "\n", with: "\\n")
        let wanted = test.expected.replacingOccurrences(of: "\n", with: "\\n")
        log += "\(ok ? "PASS" : "FAIL") \(test.name): got [\(shown)] want [\(wanted)] mode=\(InputSource.current?.rawValue ?? "?")\n"
    }

    private func finish(_ summary: String) {
        steps = []
        try? (log + summary + "\n").write(to: report, atomically: true, encoding: .utf8)
        NSApp.terminate(nil)
    }

    private func press(_ character: Character) {
        if character == "^" {
            shift(56, flags: 0x20002)
            shift(60, flags: 0x20006)
            shift(60, flags: 0x20002)
            shift(56, flags: 0)
            return
        }
        guard let code = Self.codes[Character(character.lowercased())] else { return }
        let shifted = character.isUppercase
        for down in [true, false] {
            guard let event = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(code), keyDown: down) else { continue }
            event.flags = shifted ? .maskShift : []
            event.post(tap: .cghidEventTap)
        }
    }

    private func shift(_ code: Int, flags: UInt64) {
        guard let event = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(code), keyDown: flags != 0) else { return }
        event.type = .flagsChanged
        event.flags = CGEventFlags(rawValue: flags)
        event.post(tap: .cghidEventTap)
    }
}
