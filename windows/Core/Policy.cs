namespace AutoHangulEnglish.Core;

/// <summary>When to actually convert a finished word. Port of tools/policy.py.</summary>
internal static class Policy
{
    // logit thresholds (positive = Korean)
    private const double ToKo = 3.0;
    private const double ToEn = -3.0;
    private const double Context = 1.0;
    // log10(count) above which the current reading is a real word we never touch
    private const double EnKeep = 3.7;
    private const double KoKeep = 2.2;

    /// <summary>True when the word was meant for the other language.</summary>
    public static bool Decide(Model model, string keys, string latin, Lang mode, Lang? prev)
    {
        if (keys.Contains('\''))                              // I'm, don't, it's
        {
            var lower = keys.ToLowerInvariant();
            int at = lower.IndexOf('\'');
            var stem = lower[..at];
            var tail = lower[(at + 1)..];
            if (mode != Lang.Ko || tail is not ("s" or "m" or "ll" or "ve" or "d" or "t" or "re")
                || !(stem == "i" || model.EnWords.ContainsKey(stem)))
                return false;
            return Hangul.Compose(Model.KoreanNorm(keys)).Any(ch => !Hangul.IsSyllable(ch) && ch != '\'');
        }
        // ㅇㅇ ㄴㄴ ㄱㄱ with the English source on, unless an English sentence is under way.
        if (mode == Lang.En && latin is "dd" or "ss" or "rr" or "zz" && prev != Lang.En) return true;
        if (keys.Length < 2 || keys.Length > 40) return false;
        var ek = Model.EnglishNorm(keys);
        var koText = Hangul.Compose(Model.KoreanNorm(keys));
        double ew = model.EnWords.GetValueOrDefault(ek);
        double kw = model.KoWords.GetValueOrDefault(koText);
        bool broken = koText.Any(ch => !Hangul.IsSyllable(ch));
        double z = model.Logit(mode == Lang.En ? latin : keys);
        if (prev == Lang.Ko) z += Context;
        else if (prev == Lang.En) z -= Context;

        if (mode == Lang.En)
        {
            // ㅋㅋㅋㅋ, ㅠㅠㅠ typed with the English source on ("gg", "zz" stay).
            if (IsLower(latin) && keys.All(c => c == keys[0])
                && (keys.Length >= 4 && "ㅋㅎㅠㅜ".Contains(koText[0]) || keys.Length >= 3 && koText[0] == 'ㅠ'))
                return true;
            if (latin.Length > 1 && IsUpper(latin)) return false;          // acronym
            if (latin.Skip(1).Any(char.IsUpper) && latin.Skip(1).Any(c => char.IsUpper(c) && !Model.IsShiftKey(c)))
                return false;                                              // camelCase
            if (ew >= EnKeep && !(kw - ew > 0.5)) return false;
            if (z < ToKo) return false;
            if (broken && !Model.IsChatJamo(koText)) return false;
            if (keys.Length == 2 && !(kw >= 3.0 || Model.IsChatJamo(koText))) return false;
            return true;
        }
        if (kw >= KoKeep || Model.IsChatJamo(koText)) return false;
        if (z > ToEn && !(broken && ew >= 3.0)) return false;
        if (ew == 0.0 && !(broken && z <= ToEn - 2.0 && keys.Length >= 4)) return false;
        if (keys.Length == 2 && ew < 4.5) return false;
        return true;
    }

    /// <summary>
    /// An earlier short word, once a following word proved the input source was wrong.
    /// atStart: everything before it in this run is being converted too.
    /// </summary>
    public static bool Retro(Model model, string keys, string latin, Lang mode, bool atStart)
    {
        if (keys.Length > 5 || keys.Contains('\'')) return false;
        var ek = Model.EnglishNorm(keys);
        var koText = Hangul.Compose(Model.KoreanNorm(keys));
        double ew = model.EnWords.GetValueOrDefault(ek);
        double kw = model.KoWords.GetValueOrDefault(koText);
        if (mode == Lang.En)
        {
            if (latin.Length > 1 && IsUpper(latin)) return false;
            if (latin == "wha") return true;                // 좀
            if (keys.Length <= 3 && kw >= 3.0 && ew < EnKeep && kw - ew >= 0.7) return true;
            if (ew < 2.5 && kw >= 4.0) return true;
            return atStart && keys.Length <= 3 && kw >= 4.5;   // "so" / "to" opening a Korean sentence
        }
        if (keys.Length == 1) return ek is "a" or "i" or "u";
        if (ek is "cd" or "ls") return true;                // shell commands, not ㅊㅇ / ㅣㄴ
        if (keys.Length > 3 || ew < 4.5) return false;
        if (kw < KoKeep + 1.0 && ew - kw >= 1.5) return true;
        return atStart && ew >= 5.5;
    }

    // Python str.isupper / str.islower: at least one cased char, none of the other case.
    private static bool IsUpper(string s) => s.Any(char.IsUpper) && !s.Any(char.IsLower);

    private static bool IsLower(string s) => s.Any(char.IsLower) && !s.Any(char.IsUpper);
}
