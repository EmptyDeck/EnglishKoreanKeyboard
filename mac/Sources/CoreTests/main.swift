// Replays model/vectors.jsonl (written by tools/make_vectors.py) against the Swift port.
// usage: CoreTests <path/to/vectors.jsonl>   (the model is loaded from the same folder)

import Core
import Foundation

func die(_ message: String) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(1)
}

// Scalar-exact comparison: String == would accept canonically equivalent text.
func same(_ a: String, _ b: String) -> Bool { a.unicodeScalars.elementsEqual(b.unicodeScalars) }

guard CommandLine.arguments.count == 2 else { die("usage: CoreTests <vectors.jsonl>") }
let path = URL(fileURLWithPath: CommandLine.arguments[1])

let started = DispatchTime.now()
let model: Model
do {
    model = try Model(directory: path.deletingLastPathComponent())
} catch {
    die("cannot load model: \(error)")
}
let loadMs = Double(DispatchTime.now().uptimeNanoseconds - started.uptimeNanoseconds) / 1e6
print(String(format: "model loaded in %.0f ms", loadMs))

func language(_ value: Any) -> Lang {
    guard let s = value as? String, let lang = Lang(rawValue: s) else { die("bad language \(value)") }
    return lang
}

func character(_ value: Any) -> Character {
    guard let s = value as? String, s.count == 1 else { die("bad character \(value)") }
    return s.first!
}

/// Returns nil on success, else a description of the first mismatch.
func check(_ record: [String: Any]) -> String? {
    switch record["t"] as? String {
    case "compose":
        let keys = record["keys"] as! String
        let text = record["text"] as! String
        let counts = record["counts"] as! [Int]
        let got = Hangul.compose(keys)
        let gotCounts = Hangul.syllables(keys).map { $0.count }
        if same(got, text) && gotCounts == counts { return nil }
        return "compose \(keys): want \(text) \(counts), got \(got) \(gotCounts)"
    case "logit":
        let keys = record["keys"] as! String
        let want = (record["z"] as! NSNumber).doubleValue
        let got = model.logit(keys)
        return abs(got - want) <= 1e-4 ? nil : "logit \(keys): want \(want), got \(got)"
    case "session":
        let events = record["events"] as! [[Any]]
        let edits = record["edits"] as! [Any]
        if events.count != edits.count { return "session: events/edits length mismatch" }
        let engine = Engine(model: model)
        for (i, event) in events.enumerated() {
            var got: Edit?
            switch event[0] as! String {
            case "l": engine.letter(character(event[1]), character(event[2]), mode: language(event[3]))
            case "b": got = engine.boundary(character(event[1]), mode: language(event[2]))
            case "bs": got = engine.backspace()
            case "force": got = engine.force(mode: language(event[1]))
            case "reset": engine.reset()
            default: die("unknown event \(event)")
            }
            let want = edits[i] as? [Any]
            let matches: Bool
            if let w = want, let g = got {
                matches = g.delete == w[0] as! Int && same(g.text, w[1] as! String) && g.mode == language(w[2])
            } else {
                matches = want == nil && got == nil
            }
            if !matches {
                let typed = events[0...i].map { ($0.count > 1 ? $0[1] as? String : nil) ?? "<\($0[0])>" }.joined()
                return "session event \(i) \(event) after \(typed.debugDescription): want "
                    + "\(want.map { "\($0)" } ?? "nil"), got \(got.map { "\($0)" } ?? "nil")"
            }
        }
        return nil
    default:
        return "unknown record type \(record["t"] ?? "?")"
    }
}

guard let data = try? Data(contentsOf: path) else { die("cannot read \(path.path)") }
var passed: [String: Int] = [:]
var failed: [String: Int] = [:]
var messages: [String: [String]] = [:]
for line in data.split(separator: UInt8(ascii: "\n")) {
    guard let record = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any] else { die("bad JSON line") }
    let type = record["t"] as? String ?? "?"
    if let message = check(record) {
        failed[type, default: 0] += 1
        if messages[type, default: []].count < 5 { messages[type, default: []].append(message) }
    } else {
        passed[type, default: 0] += 1
    }
}

for type in Set(passed.keys).union(failed.keys).sorted() {
    print("\(type): \(passed[type] ?? 0) passed, \(failed[type] ?? 0) failed")
    for message in messages[type] ?? [] { print("  " + message) }
}
let failures = failed.values.reduce(0, +)
print("total: \(passed.values.reduce(0, +)) passed, \(failures) failed")
exit(failures == 0 && !passed.isEmpty ? 0 : 1)
