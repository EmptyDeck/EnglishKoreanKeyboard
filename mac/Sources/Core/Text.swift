// Small helpers with the semantics of the Python reference.

func isUpper(_ c: Unicode.Scalar) -> Bool { c.properties.isUppercase }

/// The only keys where Shift changes the Korean result.
func isShiftKey(_ c: Unicode.Scalar) -> Bool { "QWERTOP".unicodeScalars.contains(c) }

/// Shift only matters for QWERTOP; fold the rest.
func koreanNorm(_ keys: String) -> String {
    var out = String.UnicodeScalarView()
    for c in keys.unicodeScalars {
        if isShiftKey(c) {
            out.append(c)
        } else {
            out.append(contentsOf: String(c).lowercased().unicodeScalars)
        }
    }
    return String(out)
}

/// Python str.isupper(): at least one cased character, and no cased one is lower or title case.
func isAllUpper(_ s: String) -> Bool {
    var cased = false
    for c in s.unicodeScalars {
        if c.properties.isLowercase || c.properties.generalCategory == .titlecaseLetter { return false }
        if c.properties.isUppercase { cased = true }
    }
    return cased
}

/// Python str.islower().
func isAllLower(_ s: String) -> Bool {
    var cased = false
    for c in s.unicodeScalars {
        if c.properties.isUppercase || c.properties.generalCategory == .titlecaseLetter { return false }
        if c.properties.isLowercase { cased = true }
    }
    return cased
}

func isSyllable(_ c: Unicode.Scalar) -> Bool { c >= "가" && c <= "힣" }

private let loneOK = Set("ㅋㅎㅠㅜㅇㄱㄴㄷㅅㅂㅈ".unicodeScalars)
private let chatPairs: Set<String> = ["ㅇㅋ", "ㄴㄴ", "ㅇㅈ", "ㄱㅅ", "ㅈㅅ", "ㅊㅋ"]

/// ㅋㅋ, ㅎㅎ, ㅠㅠ, ㅇㅇ, ㄱㄱ, ㅇㅋ ... : deliberate lone jamo.
func isChatJamo(_ text: String) -> Bool {
    let scalars = text.unicodeScalars
    if scalars.count < 2 || scalars.contains(where: { !loneOK.contains($0) }) { return false }
    return Set(scalars).count == 1 || chatPairs.contains(text)
}
