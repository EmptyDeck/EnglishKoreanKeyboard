// Platform-independent typing state machine. Port of tools/engine.py.
//
// The app feeds it what the user types; it answers with nil ("let the key through")
// or an Edit ("swallow the key and do this instead").

public enum Lang: String, Sendable {
    case en, ko

    var other: Lang { self == .en ? .ko : .en }
}

public struct Edit: Equatable, Sendable {
    public let delete: Int  // backspaces to send
    public let text: String  // text to type afterwards (includes the key that triggered it)
    public let mode: Lang  // input source to select
}

// Punctuation that ends a word and keeps the run going.
private let soft = Set(" .,?!;:'\"()-~".unicodeScalars)  // an apostrophe inside a word stays part of it
// Ends the run: the text before it can no longer be safely edited.
private let hard = Set("\n\t".unicodeScalars)
// Anything else (digits, @ / \ _ etc.) marks the token as code and protects it.
private let maxHistory = 6

private struct Word {
    let keys: String  // Shift-based keys (Korean reading)
    let latin: String  // what an English layout would print (Shift xor CapsLock)
    let screen: String  // what is on screen for it
    let mode: Lang
    var sep: String = ""
}

private struct Segment {
    var keys = String.UnicodeScalarView()
    var latin = String.UnicodeScalarView()
}

public final class Engine {
    private let model: Model
    /// koreanNorm(keys) never to convert.
    public var exceptions: Set<String>

    private var history: [Word] = []
    private var segments: [Segment] = []  // all but the last are committed
    private var composing = false
    private var wordMode: Lang?
    private var tainted = false
    private var undo: (words: [Word], converted: [Word])?

    public init(model: Model, exceptions: Set<String> = []) {
        self.model = model
        self.exceptions = exceptions
    }

    public var hasPendingUndo: Bool { undo != nil }

    // MARK: - state

    /// Mouse click, caret movement, app switch, shortcut: forget everything.
    public func reset() {
        history = []
        clearWord()
        undo = nil
    }

    private func clearWord() {
        segments = []
        composing = false
        wordMode = nil
        tainted = false
    }

    private func screen() -> String {
        if wordMode == .ko {
            return segments.map { Hangul.compose(String($0.keys)) }.joined()
        }
        return latinText()
    }

    private func keysText() -> String { segments.map { String($0.keys) }.joined() }

    private func latinText() -> String { segments.map { String($0.latin) }.joined() }

    // MARK: - input

    /// key: a-z/A-Z by Shift. latin: the character an English layout prints.
    public func letter(_ key: Character, _ latin: Character, mode: Lang) {
        undo = nil
        if let current = wordMode, current != mode {  // user switched by hand mid-word
            reset()
        }
        wordMode = mode
        if !composing || segments.isEmpty {
            segments.append(Segment())
            composing = true
        }
        segments[segments.count - 1].keys.append(contentsOf: key.unicodeScalars)
        segments[segments.count - 1].latin.append(contentsOf: latin.unicodeScalars)
    }

    public func backspace() -> Edit? {
        if undo != nil { return applyUndo() }
        guard let last = segments.last else {
            reset()
            return nil
        }
        var drop = 1
        if wordMode == .ko && !composing {
            drop = Hangul.split(last.keys).last?.count ?? 0
        }
        let keys = String.UnicodeScalarView(last.keys.dropLast(drop))
        let latin = String.UnicodeScalarView(last.latin.dropLast(drop))
        if keys.isEmpty {
            segments.removeLast()
            composing = false
        } else {
            segments[segments.count - 1] = Segment(keys: keys, latin: latin)
        }
        if segments.isEmpty {
            let wasTainted = tainted
            clearWord()
            tainted = wasTainted
        }
        return nil
    }

    /// ch: the printable character, "\n" or "\t".
    public func boundary(_ ch: Character, mode: Lang) -> Edit? {
        undo = nil
        let single = ch.unicodeScalars.count == 1 ? ch.unicodeScalars.first : nil
        if single == "'" && !segments.isEmpty && !tainted && wordMode == mode {
            var quote = Segment()
            quote.keys.append("'")
            quote.latin.append("'")
            segments.append(quote)
            composing = false
            return nil
        }
        let isHard = single.map { hard.contains($0) } ?? false
        let isSoft = single.map { soft.contains($0) } ?? false
        if !isSoft && !isHard {
            tainted = true
            history = []
            return nil
        }
        if tainted {
            if single == " " || isHard { reset() }
            return nil
        }
        guard !segments.isEmpty, let current = wordMode else {
            if isHard {
                reset()
            } else if !history.isEmpty {
                history[history.count - 1].sep.unicodeScalars.append(contentsOf: ch.unicodeScalars)
            }
            return nil
        }
        let word = Word(keys: keysText(), latin: latinText(), screen: screen(), mode: current, sep: String(ch))
        var edit: Edit?
        if mode == current {
            edit = convert(word, endsRun: isHard)
        }
        clearWord()
        if edit == nil {
            history = Array((history + [word]).suffix(maxHistory))
        }
        if isHard {
            history = []
            undo = nil
        }
        return edit
    }

    /// Manual hotkey: flip the word being typed, or the last finished one.
    public func force(mode: Lang) -> Edit? {
        undo = nil
        let word: Word
        if !segments.isEmpty && !tainted, let current = wordMode {
            word = Word(keys: keysText(), latin: latinText(), screen: screen(), mode: current)
            clearWord()
        } else if let last = history.popLast() {
            word = last
        } else {
            return nil
        }
        let target = word.mode.other
        let new = target == .en ? word.latin : Hangul.compose(word.keys)
        history = [Word(keys: word.keys, latin: word.latin, screen: new, mode: target, sep: word.sep)]
        return Edit(delete: word.screen.unicodeScalars.count + word.sep.unicodeScalars.count,
                    text: new + word.sep, mode: target)
    }

    // MARK: - conversion

    private func convert(_ word: Word, endsRun: Bool) -> Edit? {
        if exceptions.contains(koreanNorm(word.keys)) { return nil }
        if !decide(model, keys: word.keys, latin: word.latin, mode: word.mode, prev: history.last?.mode) {
            return nil
        }
        let target = word.mode.other
        var older: [Word] = []  // same source, same spaced run
        for w in history.reversed() {
            if w.mode != word.mode || !w.sep.unicodeScalars.contains(" ") { break }
            older.insert(w, at: 0)
        }
        var words = [word]
        for atStart in [true, false] {
            var chain: [Word] = []
            for w in older.reversed() {
                if exceptions.contains(koreanNorm(w.keys))
                    || !retro(model, keys: w.keys, latin: w.latin, mode: w.mode, atStart: atStart) {
                    break
                }
                chain.insert(w, at: 0)
            }
            // The lenient rule only holds if it reaches the start of the run.
            if !atStart || chain.count == older.count {
                words = chain + [word]
                break
            }
        }
        history.removeLast(words.count - 1)
        let converted = words.map { w in
            Word(keys: w.keys, latin: w.latin,
                 screen: target == .en ? w.latin : Hangul.compose(w.keys),
                 mode: target, sep: w.sep)
        }
        let old = words.map { $0.screen + $0.sep }.joined()
        let new = converted.map { $0.screen + $0.sep }.joined()
        // The separator being typed right now is not on screen yet.
        let delete = old.unicodeScalars.count - word.sep.unicodeScalars.count
        history = Array((history + converted).suffix(maxHistory))
        if !endsRun {
            undo = (words, converted)
        }
        return Edit(delete: delete, text: new, mode: target)
    }

    private func applyUndo() -> Edit? {
        guard let (words, converted) = undo, let last = words.last else { return nil }
        undo = nil
        for w in words { exceptions.insert(koreanNorm(w.keys)) }
        let old = converted.map { $0.screen + $0.sep }.joined()
        let new = words.map { $0.screen + $0.sep }.joined()
        history.removeLast(min(converted.count, history.count))
        history += words
        return Edit(delete: old.unicodeScalars.count, text: new, mode: last.mode)
    }
}
