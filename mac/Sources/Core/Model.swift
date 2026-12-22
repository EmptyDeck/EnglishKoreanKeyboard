// Scorer: how likely is it that a run of keys was meant as Korean?
// Port of tools/scorer.py; features are computed exactly as there.

import Foundation

public enum ModelError: Error, CustomStringConvertible {
    case badFile(String)

    public var description: String {
        switch self {
        case .badFile(let name): return "invalid model file: \(name)"
        }
    }
}

public final class Model: Sendable {
    let koWords: [String: Double]  // hangul eojeol -> log10(count)
    let enWords: [String: Double]  // lowercase word -> log10(count)
    private let koTri: [Double]
    private let enTri: [Double]
    private let weights: [Double]  // [bias] + features
    private let particles: Set<String>

    private struct File: Decodable {
        let weights: [Double]
        let particles: [String]
        let ko_tri: [Double]
        let en_tri: [Double]
    }

    private static let symbols = 34  // word boundary + "a"..."z" + "QWERTOP"

    public init(directory: URL) throws {
        let json = try Data(contentsOf: directory.appendingPathComponent("model.json"))
        let file = try JSONDecoder().decode(File.self, from: json)
        let size = Model.symbols * Model.symbols * Model.symbols
        guard file.ko_tri.count == size, file.en_tri.count == size, file.weights.count == 17 else {
            throw ModelError.badFile("model.json")
        }
        koTri = file.ko_tri
        enTri = file.en_tri
        weights = file.weights
        particles = Set(file.particles)
        koWords = try Model.lexicon(directory.appendingPathComponent("ko_words.tsv"), capacity: 200_000)
        enWords = try Model.lexicon(directory.appendingPathComponent("en_words.tsv"), capacity: 60_100)
    }

    private static func lexicon(_ url: URL, capacity: Int) throws -> [String: Double] {
        let data = try Data(contentsOf: url)
        var words = [String: Double](minimumCapacity: capacity)
        for var line in data.split(separator: UInt8(ascii: "\n")) {
            if line.last == UInt8(ascii: "\r") { line = line.dropLast() }
            guard let tab = line.firstIndex(of: UInt8(ascii: "\t")),
                  let score = Double(String(decoding: line[line.index(after: tab)...], as: UTF8.self))
            else { throw ModelError.badFile(url.lastPathComponent) }
            words[String(decoding: line[line.startIndex..<tab], as: UTF8.self)] = score
        }
        return words
    }

    /// Positive means Korean.
    public func logit(_ keys: String) -> Double {
        var z = weights[0]
        for (w, f) in zip(weights.dropFirst(), features(keys)) { z += w * f }
        return z
    }

    private func trigramLogP(_ table: [Double], _ seq: String) -> Double {
        let v = Model.symbols
        var a = 0
        var b = 0
        var sum = 0.0
        for ch in seq.unicodeScalars {
            let c = Model.index(ch)
            sum += table[a * v * v + b * v + c]
            a = b
            b = c
        }
        return sum + table[a * v * v + b * v]
    }

    private static func index(_ c: Unicode.Scalar) -> Int {
        switch c {
        case "a"..."z": return Int(c.value) - 96
        case "Q": return 27
        case "W": return 28
        case "E": return 29
        case "R": return 30
        case "T": return 31
        case "O": return 32
        case "P": return 33
        default: return 0  // never produced by letter keys
        }
    }

    /// Eojeol not listed: known word + known particle/ending.
    private func stemScore(_ text: String) -> Double {
        let scalars = text.unicodeScalars
        var cut = scalars.endIndex
        while cut != scalars.startIndex {
            scalars.formIndex(before: &cut)
            if cut == scalars.startIndex { break }
            if particles.contains(String(scalars[cut...])), let score = koWords[String(scalars[..<cut])] {
                return score
            }
        }
        return 0.0
    }

    private func features(_ rawKeys: String) -> [Double] {
        let keys = String(String.UnicodeScalarView(rawKeys.unicodeScalars.filter { $0 != "'" }))
        let kk = koreanNorm(keys)
        let ek = keys.lowercased()
        let syl = Hangul.split(kk.unicodeScalars)
        var view = String.UnicodeScalarView()
        for s in syl { view.append(s.text) }
        let text = String(view)
        let n = keys.unicodeScalars.count
        let lk = trigramLogP(koTri, kk)
        let le = trigramLogP(enTri, ek)
        let llr = (lk - le) / Double(n + 1)
        let lone = syl.filter { !isSyllable($0.text) }.count
        let chat = isChatJamo(text)
        let kw = koWords[text] ?? 0.0
        let ew = enWords[ek] ?? 0.0
        let stem = kw != 0 ? 0.0 : stemScore(text)
        let innerUpper = keys.unicodeScalars.dropFirst().contains(where: isUpper)
        let oddShift = keys.unicodeScalars.contains { isUpper($0) && !isShiftKey($0) }
        return [
            max(-8.0, min(8.0, llr)),
            max(-30.0, min(30.0, lk - le)) / 10.0,
            kw / 5.0,
            kw != 0 ? 1.0 : 0.0,
            ew / 7.0,
            ew != 0 ? 1.0 : 0.0,
            stem / 5.0,
            stem != 0 ? 1.0 : 0.0,
            chat || syl.isEmpty ? 0.0 : Double(lone) / Double(syl.count),
            (lone > 0 && !chat) ? 1.0 : 0.0,
            chat ? 1.0 : 0.0,
            Double(min(n, 12)) / 12.0,
            n <= 2 ? 1.0 : 0.0,
            innerUpper ? 1.0 : 0.0,
            oddShift ? 1.0 : 0.0,
            (ew - kw) / 7.0,
        ]
    }
}
