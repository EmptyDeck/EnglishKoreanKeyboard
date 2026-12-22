namespace AutoHangulEnglish.Core;

public enum Lang { En, Ko }

/// <summary>Send <c>Delete</c> backspaces, type <c>Text</c>, then select input source <c>Mode</c>.</summary>
public sealed record Edit(int Delete, string Text, Lang Mode);

/// <summary>
/// Platform-independent typing state machine. Port of tools/engine.py.
/// A null result means "let the key through"; an Edit means "swallow the key and do this instead".
/// </summary>
public sealed class Engine
{
    // Punctuation that ends a word and keeps the run going.
    private const string Soft = " .,?!;:'\"()-~";   // an apostrophe inside a word stays part of it
    // Ends the run: the text before it can no longer be safely edited.
    private const string Hard = "\n\t";
    // Anything else (digits, @ / \ _ etc.) marks the token as code and protects it.
    private const int MaxHistory = 6;

    private sealed class Word(string keys, string latin, string screen, Lang mode, string sep = "")
    {
        public string Keys { get; } = keys;        // Shift-based keys (Korean reading)
        public string Latin { get; } = latin;      // what an English layout would print
        public string Screen { get; } = screen;    // what is on screen for it
        public Lang Mode { get; } = mode;
        public string Sep { get; set; } = sep;
    }

    private readonly Model _model;
    private List<Word> _history = [];
    // All segments but the last are committed.
    private readonly List<(string Keys, string Latin)> _segments = [];
    private bool _composing;
    private Lang? _wordMode;
    private bool _tainted;
    private (List<Word> Words, List<Word> Converted)? _undo;

    public Engine(Model model, IEnumerable<string>? exceptions = null)
    {
        _model = model;
        Exceptions = new HashSet<string>(exceptions ?? [], StringComparer.Ordinal);
        Reset();
    }

    /// <summary>Korean-normalized keys never to convert.</summary>
    public HashSet<string> Exceptions { get; }

    public bool HasPendingUndo => _undo is not null;

    /// <summary>Mouse click, caret movement, app switch, shortcut: forget everything.</summary>
    public void Reset()
    {
        _history = [];
        ClearWord();
        _undo = null;
    }

    private void ClearWord()
    {
        _segments.Clear();
        _composing = false;
        _wordMode = null;
        _tainted = false;
    }

    private string Screen() => _wordMode == Lang.Ko
        ? string.Concat(_segments.Select(s => Hangul.Compose(s.Keys)))
        : string.Concat(_segments.Select(s => s.Latin));

    private Word CurrentWord(string sep = "") => new(
        string.Concat(_segments.Select(s => s.Keys)),
        string.Concat(_segments.Select(s => s.Latin)),
        Screen(), _wordMode!.Value, sep);

    /// <param name="key">a-z/A-Z by Shift.</param>
    /// <param name="latin">Char an English layout prints.</param>
    public void Letter(char key, char latin, Lang mode)
    {
        _undo = null;
        if (_wordMode is not null && _wordMode != mode) Reset();   // user switched by hand mid-word
        _wordMode = mode;
        if (!_composing || _segments.Count == 0)
        {
            _segments.Add(("", ""));
            _composing = true;
        }
        var (keys, printed) = _segments[^1];
        _segments[^1] = (keys + key, printed + latin);
    }

    public Edit? Backspace()
    {
        if (_undo is not null) return ApplyUndo();
        if (_segments.Count == 0)
        {
            Reset();
            return null;
        }
        var (keys, latin) = _segments[^1];
        int drop = _wordMode == Lang.Ko && !_composing ? Hangul.Syllables(keys)[^1].Keys : 1;
        keys = keys[..Math.Max(0, keys.Length - drop)];
        latin = latin[..Math.Max(0, latin.Length - drop)];
        if (keys.Length > 0)
        {
            _segments[^1] = (keys, latin);
        }
        else
        {
            _segments.RemoveAt(_segments.Count - 1);
            _composing = false;
        }
        if (_segments.Count == 0)
        {
            bool tainted = _tainted;
            ClearWord();
            _tainted = tainted;
        }
        return null;
    }

    /// <param name="ch">The printable character, '\n' or '\t'.</param>
    public Edit? Boundary(char ch, Lang mode)
    {
        _undo = null;
        if (ch == '\'' && _segments.Count > 0 && !_tainted && _wordMode == mode)
        {
            _segments.Add(("'", "'"));
            _composing = false;
            return null;
        }
        bool hard = Hard.Contains(ch);
        if (!Soft.Contains(ch) && !hard)
        {
            _tainted = true;
            _history = [];
            return null;
        }
        if (_tainted)
        {
            if (ch == ' ' || hard) Reset();
            return null;
        }
        if (_segments.Count == 0)
        {
            if (hard) Reset();
            else if (_history.Count > 0) _history[^1].Sep += ch;
            return null;
        }
        var word = CurrentWord(ch.ToString());
        var edit = mode == word.Mode ? Convert(word) : null;
        ClearWord();
        if (edit is null)
        {
            _history.Add(word);
            TrimHistory();
        }
        if (hard)
        {
            _history = [];
            _undo = null;
        }
        return edit;
    }

    /// <summary>Manual hotkey: flip the word being typed, or the last finished one.</summary>
    public Edit? Force(Lang mode)
    {
        _undo = null;
        Word word;
        if (_segments.Count > 0 && !_tainted)
        {
            word = CurrentWord();
            ClearWord();
        }
        else if (_history.Count > 0)
        {
            word = _history[^1];
            _history.RemoveAt(_history.Count - 1);
        }
        else
        {
            return null;
        }
        var target = Other(word.Mode);
        var flipped = Flip(word, target);
        _history = [flipped];
        return new Edit(word.Screen.Length + word.Sep.Length, flipped.Screen + word.Sep, target);
    }

    private static Lang Other(Lang mode) => mode == Lang.Ko ? Lang.En : Lang.Ko;

    private static Word Flip(Word w, Lang target) => new(
        w.Keys, w.Latin, target == Lang.En ? w.Latin : Hangul.Compose(w.Keys), target, w.Sep);

    private void TrimHistory()
    {
        if (_history.Count > MaxHistory) _history.RemoveRange(0, _history.Count - MaxHistory);
    }

    private void DropFromHistory(int count)
    {
        count = Math.Min(count, _history.Count);
        _history.RemoveRange(_history.Count - count, count);
    }

    private Edit? Convert(Word word)
    {
        if (Exceptions.Contains(Model.KoreanNorm(word.Keys))) return null;
        Lang? prev = _history.Count > 0 ? _history[^1].Mode : null;
        if (!Policy.Decide(_model, word.Keys, word.Latin, word.Mode, prev)) return null;
        var target = Other(word.Mode);

        var olderWords = new List<Word>();
        for (int i = _history.Count - 1; i >= 0; i--)        // same source, same spaced run
        {
            var older = _history[i];
            if (older.Mode != word.Mode || !older.Sep.Contains(' ')) break;
            olderWords.Insert(0, older);
        }

        var words = new List<Word> { word };
        foreach (var atStart in new[] { true, false })
        {
            var chain = new List<Word>();
            for (int i = olderWords.Count - 1; i >= 0; i--)
            {
                var older = olderWords[i];
                if (Exceptions.Contains(Model.KoreanNorm(older.Keys))
                    || !Policy.Retro(_model, older.Keys, older.Latin, older.Mode, atStart))
                    break;
                chain.Insert(0, older);
            }
            // The lenient rule only holds if it reaches the start of the run.
            if (!atStart || chain.Count == olderWords.Count)
            {
                words = [.. chain, word];
                break;
            }
        }

        DropFromHistory(words.Count - 1);
        var converted = words.Select(w => Flip(w, target)).ToList();
        var old = string.Concat(words.Select(w => w.Screen + w.Sep));
        var replacement = string.Concat(converted.Select(w => w.Screen + w.Sep));
        // The separator being typed right now is not on screen yet.
        int delete = old.Length - word.Sep.Length;
        _history.AddRange(converted);
        TrimHistory();
        if (!Hard.Contains(word.Sep, StringComparison.Ordinal)) _undo = (words, converted);
        return new Edit(delete, replacement, target);
    }

    private Edit ApplyUndo()
    {
        var (words, converted) = _undo!.Value;
        _undo = null;
        foreach (var w in words) Exceptions.Add(Model.KoreanNorm(w.Keys));
        var old = string.Concat(converted.Select(w => w.Screen + w.Sep));
        var restored = string.Concat(words.Select(w => w.Screen + w.Sep));
        DropFromHistory(converted.Count);
        _history.AddRange(words);
        return new Edit(old.Length, restored, words[^1].Mode);
    }
}
