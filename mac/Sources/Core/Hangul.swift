// 2-beolsik composition on QWERTY keystrokes. Port of tools/hangul.py.
// Everything works on unicode scalars, never on grapheme clusters.

typealias Scalar = Unicode.Scalar

public enum Hangul {
    public static func compose(_ keys: String) -> String {
        var out = String.UnicodeScalarView()
        for syllable in split(keys.unicodeScalars) { out.append(syllable.text) }
        return String(out)
    }

    /// [(text, keyCount)] as an OS IME would compose `keys`.
    public static func syllables(_ keys: String) -> [(text: String, count: Int)] {
        split(keys.unicodeScalars).map { (String($0.text), $0.count) }
    }

    static func split<S: Sequence>(_ keys: S) -> [(text: Unicode.Scalar, count: Int)] where S.Element == Unicode.Scalar {
        var out: [(text: Scalar, count: Int)] = []
        var cho: Scalar?
        var jung: Scalar?
        var jong: Scalar?
        var n = 0

        func flush() {
            if n > 0, let text = render(cho, jung, jong) {
                out.append((text, n))
            }
            cho = nil
            jung = nil
            jong = nil
            n = 0
        }

        for key in keys {
            guard let j = keyToJamo[key] else {  // apostrophe etc.: commits and passes through
                flush()
                out.append((key, 1))
                continue
            }
            if jungIndex[j] != nil {
                if let last = jong {
                    // The (last) final consonant moves to the new syllable.
                    let parts = jongSplit[last]
                    jong = parts?.0
                    let move = parts?.1 ?? last
                    n -= 1
                    flush()
                    cho = move
                    jung = j
                    n = 2
                } else if let v = jung, let pair = vowelPairs[Pair(v, j)] {
                    jung = pair
                    n += 1
                } else if cho != nil && jung == nil {
                    jung = j
                    n += 1
                } else {
                    flush()
                    jung = j
                    n = 1
                }
            } else {
                if cho != nil && jung != nil && jong == nil && jongIndex[j] != nil {
                    jong = j
                    n += 1
                } else if let last = jong, let pair = jongPairs[Pair(last, j)] {
                    jong = pair
                    n += 1
                } else {
                    flush()
                    cho = j
                    n = 1
                }
            }
        }
        flush()
        return out
    }

    private static func render(_ cho: Scalar?, _ jung: Scalar?, _ jong: Scalar?) -> Scalar? {
        if let c = cho, let v = jung {
            let code = 0xAC00 + choIndex[c]! * 588 + jungIndex[v]! * 28 + (jong.map { jongIndex[$0]! } ?? 0)
            return Scalar(UInt32(code))
        }
        return cho ?? jung
    }

    private struct Pair: Hashable {
        let a: Unicode.Scalar
        let b: Unicode.Scalar
        init(_ a: Unicode.Scalar, _ b: Unicode.Scalar) {
            self.a = a
            self.b = b
        }
    }

    private static func indexed(_ s: String, from start: Int) -> [Scalar: Int] {
        var d: [Scalar: Int] = [:]
        for (i, c) in s.unicodeScalars.enumerated() { d[c] = i + start }
        return d
    }

    private static let choIndex = indexed("ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ", from: 0)
    private static let jungIndex = indexed("ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ", from: 0)
    // Index 0 is "no final consonant".
    private static let jongIndex = indexed("ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ", from: 1)

    private static let keyToJamo: [Scalar: Scalar] = {
        var d: [Scalar: Scalar] = [:]
        for (k, j) in zip("qwertyuiopasdfghjklzxcvbnm".unicodeScalars,
                          "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ".unicodeScalars) {
            d[k] = j
        }
        for (k, j) in zip("QWERTOP".unicodeScalars, "ㅃㅉㄸㄲㅆㅒㅖ".unicodeScalars) { d[k] = j }
        for k in "YUIASDFGHJKLZXCVBNM".unicodeScalars { d[k] = d[Scalar(k.value + 32)!] }
        return d
    }()

    private static let vowelPairs: [Pair: Scalar] = [
        Pair("ㅗ", "ㅏ"): "ㅘ", Pair("ㅗ", "ㅐ"): "ㅙ", Pair("ㅗ", "ㅣ"): "ㅚ", Pair("ㅜ", "ㅓ"): "ㅝ",
        Pair("ㅜ", "ㅔ"): "ㅞ", Pair("ㅜ", "ㅣ"): "ㅟ", Pair("ㅡ", "ㅣ"): "ㅢ",
    ]

    private static let jongList: [(Scalar, Scalar, Scalar)] = [
        ("ㄱ", "ㅅ", "ㄳ"), ("ㄴ", "ㅈ", "ㄵ"), ("ㄴ", "ㅎ", "ㄶ"), ("ㄹ", "ㄱ", "ㄺ"), ("ㄹ", "ㅁ", "ㄻ"),
        ("ㄹ", "ㅂ", "ㄼ"), ("ㄹ", "ㅅ", "ㄽ"), ("ㄹ", "ㅌ", "ㄾ"), ("ㄹ", "ㅍ", "ㄿ"), ("ㄹ", "ㅎ", "ㅀ"),
        ("ㅂ", "ㅅ", "ㅄ"),
    ]
    private static let jongPairs: [Pair: Scalar] =
        Dictionary(uniqueKeysWithValues: jongList.map { (Pair($0.0, $0.1), $0.2) })
    private static let jongSplit: [Scalar: (Scalar, Scalar)] =
        Dictionary(uniqueKeysWithValues: jongList.map { ($0.2, ($0.0, $0.1)) })
}
