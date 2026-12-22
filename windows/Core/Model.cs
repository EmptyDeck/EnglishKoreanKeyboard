using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AutoHangulEnglish.Core;

/// <summary>Word lists, trigram tables and the logistic scorer. Port of tools/scorer.py.</summary>
public sealed class Model
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyzQWERTOP"; // keys that change the Korean result
    private const int V = 34; // Alphabet.Length + 1; 0 = word boundary
    private const int Features = 16;
    private const string LoneOk = "ㅋㅎㅠㅜㅇㄱㄴㄷㅅㅂㅈ";

    internal Dictionary<string, double> KoWords { get; }  // hangul eojeol -> log10(count)
    internal Dictionary<string, double> EnWords { get; }  // lowercase word -> log10(count)
    private readonly double[] _koTri;
    private readonly double[] _enTri;
    private readonly double[] _weights;                    // [bias] + features
    private readonly HashSet<string> _particles;

    private Model(Dictionary<string, double> koWords, Dictionary<string, double> enWords,
                  double[] koTri, double[] enTri, double[] weights, HashSet<string> particles)
    {
        KoWords = koWords;
        EnWords = enWords;
        _koTri = koTri;
        _enTri = enTri;
        _weights = weights;
        _particles = particles;
    }

    public static Model Load(string directory)
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "model.json")));
        var root = json.RootElement;

        double[] Numbers(string name, int length)
        {
            var values = root.GetProperty(name).EnumerateArray().Select(e => e.GetDouble()).ToArray();
            if (values.Length != length)
                throw new InvalidDataException($"model.json: '{name}' has {values.Length} values, expected {length}.");
            return values;
        }

        return new Model(
            Lexicon(Path.Combine(directory, "ko_words.tsv")),
            Lexicon(Path.Combine(directory, "en_words.tsv")),
            Numbers("ko_tri", V * V * V),
            Numbers("en_tri", V * V * V),
            Numbers("weights", Features + 1),
            root.GetProperty("particles").EnumerateArray().Select(e => e.GetString()!)
                .ToHashSet(StringComparer.Ordinal));
    }

    private static Dictionary<string, double> Lexicon(string path)
    {
        var words = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            int tab = line.IndexOf('\t');
            if (tab < 0) throw new InvalidDataException($"{path}: line without a tab.");
            words[line[..tab]] = double.Parse(line.AsSpan(tab + 1), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        return words;
    }

    /// <summary>Shift only matters for QWERTOP; fold the rest.</summary>
    internal static string KoreanNorm(string keys) =>
        string.Create(keys.Length, keys, static (span, source) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                char c = source[i];
                span[i] = IsShiftKey(c) ? c : char.ToLowerInvariant(c);
            }
        });

    internal static string EnglishNorm(string keys) => keys.ToLowerInvariant();

    internal static bool IsShiftKey(char c) => "QWERTOP".Contains(c);

    private static double TrigramLogp(double[] table, string seq)
    {
        int a = 0, b = 0;
        double sum = 0;
        foreach (var ch in seq)
        {
            int c = Alphabet.IndexOf(ch) + 1;
            sum += table[a * V * V + b * V + c];
            (a, b) = (b, c);
        }
        return sum + table[a * V * V + b * V];
    }

    /// <summary>ㅋㅋ, ㅎㅎ, ㅠㅠ, ㅇㅇ, ㄱㄱ, ㅇㅋ ... : deliberate lone jamo.</summary>
    internal static bool IsChatJamo(string text)
    {
        if (text.Length < 2 || text.Any(ch => !LoneOk.Contains(ch))) return false;
        return text.All(ch => ch == text[0]) || text is "ㅇㅋ" or "ㄴㄴ" or "ㅇㅈ" or "ㄱㅅ" or "ㅈㅅ" or "ㅊㅋ";
    }

    /// <summary>Eojeol not listed: known word + known particle/ending.</summary>
    private double StemScore(string text)
    {
        for (int cut = text.Length - 1; cut > 0; cut--)
            if (_particles.Contains(text[cut..]) && KoWords.TryGetValue(text[..cut], out var score))
                return score;
        return 0.0;
    }

    private double[] ComputeFeatures(string keys)
    {
        keys = keys.Replace("'", "", StringComparison.Ordinal);
        var kk = KoreanNorm(keys);
        var ek = EnglishNorm(keys);
        var syl = Hangul.Syllables(kk);
        var text = string.Concat(syl.Select(s => s.Text));
        int n = keys.Length;
        double lk = TrigramLogp(_koTri, kk);
        double le = TrigramLogp(_enTri, ek);
        double llr = (lk - le) / (n + 1);
        int lone = syl.Count(s => !Hangul.IsSyllable(s.Text));
        bool chat = IsChatJamo(text);
        double kw = KoWords.GetValueOrDefault(text);
        double ew = EnWords.GetValueOrDefault(ek);
        double stem = kw != 0 ? 0.0 : StemScore(text);
        bool innerUpper = keys.Skip(1).Any(char.IsUpper);
        bool oddShift = keys.Any(c => char.IsUpper(c) && !IsShiftKey(c));
        return
        [
            Math.Max(-8.0, Math.Min(8.0, llr)),
            Math.Max(-30.0, Math.Min(30.0, lk - le)) / 10.0,
            kw / 5.0,
            kw != 0 ? 1.0 : 0.0,
            ew / 7.0,
            ew != 0 ? 1.0 : 0.0,
            stem / 5.0,
            stem != 0 ? 1.0 : 0.0,
            chat || syl.Count == 0 ? 0.0 : (double)lone / syl.Count,
            lone != 0 && !chat ? 1.0 : 0.0,
            chat ? 1.0 : 0.0,
            Math.Min(n, 12) / 12.0,
            n <= 2 ? 1.0 : 0.0,
            innerUpper ? 1.0 : 0.0,
            oddShift ? 1.0 : 0.0,
            (ew - kw) / 7.0,
        ];
    }

    /// <summary>Positive means the keys were meant as Korean.</summary>
    internal double Logit(string keys)
    {
        var f = ComputeFeatures(keys);
        double sum = 0;
        for (int i = 0; i < f.Length; i++) sum += _weights[i + 1] * f[i];
        return _weights[0] + sum;
    }
}
