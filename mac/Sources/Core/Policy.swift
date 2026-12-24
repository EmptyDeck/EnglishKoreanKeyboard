// When to actually convert a finished word. A wrong conversion is far worse than a miss.
// Port of tools/policy.py.

// Logit thresholds (positive = Korean).
private let toKo = 3.0
private let toEn = -3.0
private let contextBonus = 1.0
private let contractions: Set<String> = ["s", "m", "ll", "ve", "d", "t", "re"]
// log10(count) above which the current reading is a real word we never touch.
private let enKeep = 3.7
private let koKeep = 2.2

/// keys: Shift-based letters of one word. latin: what an English layout prints.
/// mode: current input source. prev: language of the previous word, or nil.
/// Returns true when the word was meant for the other language.
func decide(_ model: Model, keys: String, latin: String, mode: Lang, prev: Lang?) -> Bool {
    let scalars = keys.unicodeScalars
    if scalars.contains("'") {  // I'm, don't, it's
        let lower = keys.lowercased().unicodeScalars
        guard let quote = lower.firstIndex(of: "'") else { return false }
        let base = String(lower[..<quote])
        let tail = String(lower[lower.index(after: quote)...])
        if mode != .ko || !contractions.contains(tail) || !(base == "i" || model.enWords[base] != nil) {
            return false
        }
        return Hangul.compose(koreanNorm(keys)).unicodeScalars.contains { !isSyllable($0) && $0 != "'" }
    }
    let count = scalars.count
    // ㅇㅇ ㄴㄴ ㄱㄱ with the English source on, unless an English sentence is under way.
    if mode == .en && (latin == "dd" || latin == "ss" || latin == "rr" || latin == "zz") && prev != .en { return true }
    if count < 2 || count > 40 { return false }
    let ek = keys.lowercased()
    let koText = Hangul.compose(koreanNorm(keys))
    let ew = model.enWords[ek] ?? 0.0
    let kw = model.koWords[koText] ?? 0.0
    let broken = koText.unicodeScalars.contains { !isSyllable($0) }
    var z = model.logit(mode == .en ? latin : keys)
    if prev == .ko {
        z += contextBonus
    } else if prev == .en {
        z -= contextBonus
    }

    if mode == .en {
        let latinScalars = latin.unicodeScalars
        // ㅋㅋㅋㅋ, ㅠㅠㅠ typed with the English source on ("gg", "zz" stay).
        if isAllLower(latin), Set(scalars).count == 1, let first = koText.unicodeScalars.first,
           (count >= 4 && "ㅋㅎㅠㅜ".unicodeScalars.contains(first)) || (count >= 3 && first == "ㅠ") {
            return true
        }
        if latinScalars.count > 1 && isAllUpper(latin) { return false }  // acronym
        let inner = latinScalars.dropFirst()
        if inner.contains(where: isUpper) && inner.contains(where: { isUpper($0) && !isShiftKey($0) }) {
            return false  // camelCase
        }
        if ew >= enKeep && !(kw - ew > 0.5) { return false }
        if z < toKo { return false }
        if broken && !isChatJamo(koText) { return false }
        if count == 2 && !(kw >= 3.0 || isChatJamo(koText)) { return false }
        return true
    }
    if kw >= koKeep || isChatJamo(koText) { return false }
    if z > toEn && !(broken && ew >= 3.0) { return false }
    if ew == 0.0 && !(broken && z <= toEn - 2.0 && count >= 4) { return false }
    if count == 2 && ew < 4.5 { return false }
    return true
}

/// An earlier short word, once a following word proved the input source was wrong.
/// atStart: everything before it in this run is being converted too.
func retro(_ model: Model, keys: String, latin: String, mode: Lang, atStart: Bool) -> Bool {
    let count = keys.unicodeScalars.count
    if count > 5 || keys.unicodeScalars.contains("'") { return false }
    let ek = keys.lowercased()
    let koText = Hangul.compose(koreanNorm(keys))
    let ew = model.enWords[ek] ?? 0.0
    let kw = model.koWords[koText] ?? 0.0
    if mode == .en {
        if latin.unicodeScalars.count > 1 && isAllUpper(latin) { return false }
        if latin == "wha" { return true }  // 좀
        if count <= 3 && kw >= 3.0 && ew < enKeep && kw - ew >= 0.7 { return true }
        if ew < 2.5 && kw >= 4.0 { return true }
        return atStart && count <= 3 && kw >= 4.5  // "so" / "to" opening a Korean sentence
    }
    if count == 1 { return ek == "a" || ek == "i" || ek == "u" }
    if ek == "cd" || ek == "ls" { return true }  // shell commands, not ㅊㅇ / ㅣㄴ
    if count > 3 || ew < 4.5 { return false }
    if kw < koKeep + 1.0 && ew - kw >= 1.5 { return true }
    return atStart && ew >= 5.5
}
