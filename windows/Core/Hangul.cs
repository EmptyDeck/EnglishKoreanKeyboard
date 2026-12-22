using System.Text;

namespace AutoHangulEnglish.Core;

/// <summary>2-beolsik composition on QWERTY keystrokes. Port of tools/hangul.py.</summary>
public static class Hangul
{
    private const string Cho = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    private const string Jung = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
    // Index 0 is "no final consonant"; '\0' stands for it.
    private const string Jong = "\0ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";
    private const char None = '\0';

    private static readonly Dictionary<char, char> KeyToJamo = BuildKeys();

    private static readonly Dictionary<(char, char), char> VowelPairs = new()
    {
        [('ㅗ', 'ㅏ')] = 'ㅘ', [('ㅗ', 'ㅐ')] = 'ㅙ', [('ㅗ', 'ㅣ')] = 'ㅚ', [('ㅜ', 'ㅓ')] = 'ㅝ',
        [('ㅜ', 'ㅔ')] = 'ㅞ', [('ㅜ', 'ㅣ')] = 'ㅟ', [('ㅡ', 'ㅣ')] = 'ㅢ',
    };

    private static readonly Dictionary<(char, char), char> JongPairs = new()
    {
        [('ㄱ', 'ㅅ')] = 'ㄳ', [('ㄴ', 'ㅈ')] = 'ㄵ', [('ㄴ', 'ㅎ')] = 'ㄶ', [('ㄹ', 'ㄱ')] = 'ㄺ',
        [('ㄹ', 'ㅁ')] = 'ㄻ', [('ㄹ', 'ㅂ')] = 'ㄼ', [('ㄹ', 'ㅅ')] = 'ㄽ', [('ㄹ', 'ㅌ')] = 'ㄾ',
        [('ㄹ', 'ㅍ')] = 'ㄿ', [('ㄹ', 'ㅎ')] = 'ㅀ', [('ㅂ', 'ㅅ')] = 'ㅄ',
    };

    private static readonly Dictionary<char, (char, char)> JongSplit =
        JongPairs.ToDictionary(p => p.Value, p => p.Key);

    private static Dictionary<char, char> BuildKeys()
    {
        var map = new Dictionary<char, char>();
        const string lower = "qwertyuiopasdfghjklzxcvbnm";
        const string jamo = "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ";
        for (int i = 0; i < lower.Length; i++) map[lower[i]] = jamo[i];
        const string shifted = "QWERTOP";
        const string shiftedJamo = "ㅃㅉㄸㄲㅆㅒㅖ";
        for (int i = 0; i < shifted.Length; i++) map[shifted[i]] = shiftedJamo[i];
        foreach (var k in "YUIASDFGHJKLZXCVBNM") map[k] = map[char.ToLowerInvariant(k)];
        return map;
    }

    private static char Render(char cho, char jung, char jong)
    {
        if (cho != None && jung != None)
            return (char)(0xAC00 + Cho.IndexOf(cho) * 588 + Jung.IndexOf(jung) * 28 + Jong.IndexOf(jong));
        return cho != None ? cho : jung;
    }

    /// <summary>(character, key count) pairs as an OS IME would compose <paramref name="keys"/>.</summary>
    internal static List<(char Text, int Keys)> Syllables(string keys)
    {
        var output = new List<(char, int)>();
        char cho = None, jung = None, jong = None;
        int n = 0;

        void Flush()
        {
            if (n != 0) output.Add((Render(cho, jung, jong), n));
            cho = jung = jong = None;
            n = 0;
        }

        foreach (var key in keys)
        {
            if (!KeyToJamo.TryGetValue(key, out var j))
            {
                Flush(); // apostrophe etc.: commits and passes through
                output.Add((key, 1));
                continue;
            }
            if (Jung.Contains(j))
            {
                if (jong != None)
                {
                    // The (last) final consonant moves to the new syllable.
                    var (keep, move) = JongSplit.TryGetValue(jong, out var split) ? split : (None, jong);
                    jong = keep;
                    n -= 1;
                    Flush();
                    (cho, jung, n) = (move, j, 2);
                }
                else if (jung != None && VowelPairs.TryGetValue((jung, j), out var vowel))
                {
                    jung = vowel;
                    n++;
                }
                else if (cho != None && jung == None)
                {
                    jung = j;
                    n++;
                }
                else
                {
                    Flush();
                    (jung, n) = (j, 1);
                }
            }
            else
            {
                if (cho != None && jung != None && jong == None && Jong.Contains(j))
                {
                    jong = j;
                    n++;
                }
                else if (jong != None && JongPairs.TryGetValue((jong, j), out var pair))
                {
                    jong = pair;
                    n++;
                }
                else
                {
                    Flush();
                    (cho, n) = (j, 1);
                }
            }
        }
        Flush();
        return output;
    }

    public static string Compose(string keys)
    {
        var text = new StringBuilder();
        foreach (var (c, _) in Syllables(keys)) text.Append(c);
        return text.ToString();
    }

    internal static bool IsSyllable(char c) => c >= '\uac00' && c <= '\ud7a3';
}
