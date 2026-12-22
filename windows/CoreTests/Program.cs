// Replays model/vectors.jsonl against the C# port.
// usage: CoreTests <path to vectors.jsonl>   (the model is loaded from the same folder)
using System.Globalization;
using System.Text;
using System.Text.Json;
using AutoHangulEnglish.Core;

const double Tolerance = 1e-4;
const int ShownFailures = 5;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length < 1)
{
    Console.Error.WriteLine("usage: CoreTests <path to vectors.jsonl>");
    return 2;
}

var path = Path.GetFullPath(args[0]);
var model = Model.Load(Path.GetDirectoryName(path)!);
var passed = new SortedDictionary<string, int>(StringComparer.Ordinal);
var failed = new SortedDictionary<string, int>(StringComparer.Ordinal);
var failures = new List<string>();
int lineNumber = 0;

foreach (var line in File.ReadLines(path, Encoding.UTF8))
{
    lineNumber++;
    using var json = JsonDocument.Parse(line);
    var record = json.RootElement;
    var type = record.GetProperty("t").GetString()!;
    passed.TryAdd(type, 0);
    failed.TryAdd(type, 0);
    string? error;
    try
    {
        error = type switch
        {
            "compose" => CheckCompose(record),
            "logit" => CheckLogit(record),
            "session" => CheckSession(record),
            _ => "unknown record type",
        };
    }
    catch (Exception e)
    {
        error = e.ToString();
    }
    if (error is null) passed[type]++;
    else
    {
        failed[type]++;
        if (failures.Count < ShownFailures) failures.Add($"line {lineNumber} ({type}): {error}");
    }
}

foreach (var type in passed.Keys)
    Console.WriteLine($"{type}: {passed[type]} passed, {failed[type]} failed");
foreach (var failure in failures) Console.WriteLine(failure);
return passed.Count > 0 && failed.Values.All(n => n == 0) ? 0 : 1;

string? CheckCompose(JsonElement record)
{
    var keys = record.GetProperty("keys").GetString()!;
    var wantText = record.GetProperty("text").GetString()!;
    var wantCounts = record.GetProperty("counts").EnumerateArray().Select(e => e.GetInt32()).ToArray();
    var text = Hangul.Compose(keys);
    var counts = Hangul.Syllables(keys).Select(s => s.Keys).ToArray();
    return text == wantText && counts.SequenceEqual(wantCounts)
        ? null
        : $"{keys}: got {text} [{string.Join(",", counts)}], want {wantText} [{string.Join(",", wantCounts)}]";
}

string? CheckLogit(JsonElement record)
{
    var keys = record.GetProperty("keys").GetString()!;
    var want = record.GetProperty("z").GetDouble();
    var got = model.Logit(keys);
    return Math.Abs(got - want) <= Tolerance
        ? null
        : string.Create(CultureInfo.InvariantCulture, $"{keys}: got {got:F6}, want {want:F6}");
}

string? CheckSession(JsonElement record)
{
    var engine = new Engine(model);
    var events = record.GetProperty("events").EnumerateArray().ToArray();
    var edits = record.GetProperty("edits").EnumerateArray().ToArray();
    if (events.Length != edits.Length) return "events and edits differ in length";
    for (int i = 0; i < events.Length; i++)
    {
        var e = events[i];
        string Arg(int n) => e[n].GetString()!;
        Edit? got = null;
        switch (Arg(0))
        {
            case "l": engine.Letter(Arg(1)[0], Arg(2)[0], Parse(Arg(3))); break;
            case "b": got = engine.Boundary(Arg(1)[0], Parse(Arg(2))); break;
            case "bs": got = engine.Backspace(); break;
            case "force": got = engine.Force(Parse(Arg(1))); break;
            case "reset": engine.Reset(); break;
            default: return $"unknown event {Arg(0)}";
        }
        var w = edits[i];
        var want = w.ValueKind == JsonValueKind.Null
            ? null
            : new Edit(w[0].GetInt32(), w[1].GetString()!, Parse(w[2].GetString()!));
        if (got != want)
            return $"event {i} {e.GetRawText()}: got {got?.ToString() ?? "null"}, want {want?.ToString() ?? "null"}";
    }
    return null;
}

static Lang Parse(string mode) => mode switch
{
    "ko" => Lang.Ko,
    "en" => Lang.En,
    _ => throw new InvalidDataException($"unknown mode {mode}"),
};
