using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using AutoHangulEnglish.Core;

namespace AutoHangulEnglish.App;

/// <summary>
/// Low-level hooks -> Engine -> SendInput.
/// Lives on the UI thread; typed text is kept in memory only and never logged.
/// </summary>
internal sealed class KeyboardService : IDisposable
{
    // dwExtraInfo tag of the events we inject ourselves.
    private static readonly UIntPtr OwnMark = 0x41484501;

    private const int VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12,
        VK_CAPITAL = 0x14, VK_HANGUL = 0x15, VK_SPACE = 0x20, VK_LWIN = 0x5B, VK_RWIN = 0x5C,
        VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;

    private static readonly Dictionary<int, (char Plain, char Shifted)> Symbols = new()
    {
        [0x30] = ('0', ')'), [0x31] = ('1', '!'), [0x32] = ('2', '@'), [0x33] = ('3', '#'), [0x34] = ('4', '$'),
        [0x35] = ('5', '%'), [0x36] = ('6', '^'), [0x37] = ('7', '&'), [0x38] = ('8', '*'), [0x39] = ('9', '('),
        [0xBA] = (';', ':'), [0xBB] = ('=', '+'), [0xBC] = (',', '<'), [0xBD] = ('-', '_'), [0xBE] = ('.', '>'),
        [0xBF] = ('/', '?'), [0xC0] = ('`', '~'), [0xDB] = ('[', '{'), [0xDC] = ('\\', '|'), [0xDD] = (']', '}'),
        [0xDE] = ('\'', '"'),
    };

    private readonly Engine _engine;
    private readonly Settings _settings;
    private readonly Control _ui;
    private readonly Native.HookProc _keyProc, _mouseProc;
    private IntPtr _keyHook, _mouseHook, _window;
    private bool _busy;                       // an edit is being applied
    private int _generation;                  // bumped when a pending edit must be dropped
    private readonly Queue<(Native.KBDLLHOOKSTRUCT Key, bool Shift)> _held = new();
    private readonly HashSet<int> _down = new();
    private readonly HashSet<int> _swallowed = new();
    private readonly Dictionary<uint, (string Name, bool Blocked)> _processes = new();

    public event Action? EnabledChanged;
    public string ForegroundApp { get; private set; } = "";

    public KeyboardService(Engine engine, Settings settings, Control ui)
    {
        _engine = engine;
        _settings = settings;
        _ui = ui;
        _keyProc = KeyHook;
        _mouseProc = MouseHook;
    }

    public void Start()
    {
        var module = Native.GetModuleHandle(null);
        _keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyProc, module, 0);
        _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, module, 0);
        if (_keyHook == IntPtr.Zero) throw new InvalidOperationException("키보드 후크를 설치하지 못했습니다: " + Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_keyHook);
        if (_mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_mouseHook);
        _keyHook = _mouseHook = IntPtr.Zero;
    }

    public void SetEnabled(bool enabled)
    {
        _settings.Enabled = enabled;
        _settings.Save();
        Cancel();
        EnabledChanged?.Invoke();
    }

    private IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (int)wParam is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN)
            Cancel();
        return Native.CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private IntPtr KeyHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            bool isDown = (int)wParam is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
            if (key.dwExtraInfo != OwnMark)
            {
                try
                {
                    if (Handle(key, isDown)) return 1;
                }
                catch (Exception e)
                {
                    Trace.TraceError(e.ToString());   // never take the keyboard down with us
                    _engine.Reset();
                }
            }
        }
        return Native.CallNextHookEx(_keyHook, code, wParam, lParam);
    }

    /// <returns>true to swallow the event.</returns>
    private bool Handle(Native.KBDLLHOOKSTRUCT key, bool isDown)
    {
        int vk = (int)key.vkCode;
        if (!isDown)
        {
            _down.Remove(vk);
            return _swallowed.Remove(vk);
        }
        bool repeat = !_down.Add(vk);

        if (_busy || _held.Count > 0)  // keep order: handle after the edit is in
        {
            // Modifiers are never held back, and a shortcut goes straight through:
            // the pending edit is dropped instead of being typed under Ctrl/Alt/Win.
            if (IsModifier(vk)) return false;
            if (ShortcutHeld()) { Cancel(); return false; }
            _held.Enqueue((key, Held(VK_SHIFT)));
            _swallowed.Add(vk);
            return true;
        }

        return Judge(key, Held(VK_SHIFT), repeat);
    }

    /// <returns>true to swallow the key.</returns>
    private bool Judge(Native.KBDLLHOOKSTRUCT key, bool shift, bool repeat)
    {
        int vk = (int)key.vkCode;

        // 1+2+3 together pauses, as in version 1.
        if (vk is 0x31 or 0x32 or 0x33 && _down.Contains(0x31) && _down.Contains(0x32) && _down.Contains(0x33))
        {
            _ui.BeginInvoke(() => SetEnabled(!_settings.Enabled));
            return false;
        }
        if (!_settings.Enabled) return false;

        if (vk is VK_LSHIFT or VK_RSHIFT)
        {
            // Both Shift keys: flip the last word by hand.
            if (!repeat && Held(vk == VK_LSHIFT ? VK_RSHIFT : VK_LSHIFT)) Manual();
            return false;
        }
        if (vk is VK_CAPITAL or VK_SHIFT) return false;
        if (vk == VK_HANGUL) { _engine.Reset(); return false; }
        if (ShortcutHeld()) { _engine.Reset(); return false; }

        if (!Refresh()) { _engine.Reset(); return false; }

        if (vk == VK_BACK)
        {
            bool undo = _engine.HasPendingUndo;
            var back = _engine.Backspace();
            if (back == null) return false;
            Swallow(vk);
            Apply(back, passed: 0, swallowedKey: VK_BACK);
            if (undo) SaveExceptions();
            return true;
        }

        if (vk is >= 'A' and <= 'Z')
        {
            var mode = Ime.CurrentMode(_window);
            if (mode == null) { _engine.Reset(); return false; }
            bool caps = (Native.GetKeyState(VK_CAPITAL) & 1) != 0;
            char letter = (char)(vk + 32);
            _engine.Letter(shift ? char.ToUpperInvariant(letter) : letter,
                           shift ^ caps ? char.ToUpperInvariant(letter) : letter, mode.Value);
            return false;
        }

        char? ch = vk switch
        {
            VK_SPACE => ' ',
            VK_RETURN => '\n',
            VK_TAB => '\t',
            >= 0x60 and <= 0x6F => '0',     // numpad: treated like digits
            _ => Symbols.TryGetValue(vk, out var s) ? (shift ? s.Shifted : s.Plain) : null,
        };
        if (ch == null || (shift && ch is '\n' or '\t')) { _engine.Reset(); return false; }

        var current = Ime.CurrentMode(_window);
        if (current == null) { _engine.Reset(); return false; }
        var edit = _engine.Boundary(ch.Value, current.Value);
        if (edit == null) return false;

        if (ch is '\n' or '\t')
        {
            // Hold Enter/Tab back: the text must be fixed before it is sent.
            Swallow(vk);
            Apply(edit, passed: 0, swallowedKey: vk);
            return true;
        }
        // Space and punctuation go through first, which commits the IME composition.
        Apply(edit, passed: 1, swallowedKey: 0);
        return false;
    }

    private static bool Held(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool ShortcutHeld() => Held(VK_CONTROL) || Held(VK_MENU) || Held(VK_LWIN) || Held(VK_RWIN);

    private static bool IsModifier(int vk) => vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_CAPITAL or VK_LWIN or VK_RWIN or (>= 0xA0 and <= 0xA5);

    /// <summary>Swallow the matching key-up too, but only if the key is still physically down.</summary>
    private void Swallow(int vk)
    {
        if (_down.Contains(vk)) _swallowed.Add(vk);
    }

    private void Cancel()
    {
        _generation++;
        _engine.Reset();
    }

    /// <summary>Tracks the focused window and decides whether we may act in it.</summary>
    private bool Refresh()
    {
        var window = Ime.FocusedWindow();
        if (window != _window)
        {
            _window = window;
            _engine.Reset();
        }
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
        if (!_processes.TryGetValue(pid, out var process))
        {
            string name = "";
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName.ToLowerInvariant(); }
            catch (ArgumentException) { }
            // Windows drops input sent to elevated windows from a normal process.
            process = (name, IsElevated(pid) && !Environment.IsPrivilegedProcess);
            if (_processes.Count > 256) _processes.Clear();
            _processes[pid] = process;
        }
        ForegroundApp = process.Name;
        return !process.Blocked && !_settings.ExcludedApps.Contains(process.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsElevated(uint pid)
    {
        const uint queryLimited = 0x1000, tokenQuery = 8;
        const int tokenElevation = 20;
        var process = Native.OpenProcess(queryLimited, false, pid);
        if (process == IntPtr.Zero) return true;
        try
        {
            if (!Native.OpenProcessToken(process, tokenQuery, out var token)) return true;
            try { return Native.GetTokenInformation(token, tokenElevation, out int elevated, 4, out _) && elevated != 0; }
            finally { Native.CloseHandle(token); }
        }
        finally { Native.CloseHandle(process); }
    }

    private void Manual()
    {
        if (!Refresh()) return;
        var mode = Ime.CurrentMode(_window);
        if (mode == null) return;
        var edit = _engine.Force(mode.Value);
        if (edit != null) Apply(edit, passed: 0, swallowedKey: 0);
    }

    private void SaveExceptions()
    {
        _settings.Exceptions = _engine.Exceptions.OrderBy(w => w, StringComparer.Ordinal).ToList();
        try { _settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.TraceError(e.Message); }
    }

    private static bool IsPasswordField()
    {
        try { return AutomationElement.FocusedElement?.Current.IsPassword == true; }
        catch (Exception) { return true; }     // cannot tell: leave the field alone
    }

    /// <param name="passed">Characters of the trigger key that already reached the window.</param>
    /// <param name="swallowedKey">Key held back for this edit, to resend if the edit is dropped (0: none).</param>
    private async void Apply(Edit edit, int passed, int swallowedKey)
    {
        _busy = true;
        var window = _window;
        int generation = _generation;
        try
        {
            await Task.Yield();     // let the trigger key reach the window first
            // UI Automation must not run on the hook thread and may hang in a frozen app.
            var check = Task.Run(IsPasswordField);
            bool answered = await Task.WhenAny(check, Task.Delay(250)) == check;
            bool safe = answered && check.IsCompletedSuccessfully && !check.Result;
            if (safe) await ReleaseShift();
            // Nothing may have moved while we waited: no click, shortcut or focus change.
            bool same = generation == _generation && Ime.FocusedWindow() == window && !ShortcutHeld();

            if (safe && same)
            {
                Send(edit, passed);
                await Settle(window, edit.Mode);
            }
            else
            {
                _engine.Reset();
                if (swallowedKey != 0 && same) Tap(swallowedKey);
            }
        }
        finally
        {
            _busy = false;
            Drain();
        }
    }

    /// <summary>A held Shift would turn the Enter we send into Shift+Enter.</summary>
    private static async Task ReleaseShift()
    {
        for (int i = 0; i < 20 && Held(VK_SHIFT); i++) await Task.Delay(10);
    }

    private void Send(Edit edit, int passed)
    {
        var mode = Ime.CurrentMode(_window);
        var inputs = new List<Native.INPUT>();
        bool toggle = mode != null && mode != edit.Mode && Ime.UsesKoreanLayout(_window);
        // The Han/Eng key commits any composing syllable before we delete.
        if (toggle) AddKey(inputs, VK_HANGUL, OwnMark);
        for (int i = 0; i < edit.Delete + passed; i++) AddKey(inputs, VK_BACK, OwnMark);
        foreach (char c in edit.Text)
        {
            if (c == '\n') AddKey(inputs, VK_RETURN, OwnMark);
            else if (c == '\t') AddKey(inputs, VK_TAB, OwnMark);
            else AddUnicode(inputs, c);
        }
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());

        if (edit.Mode == Lang.Ko && !Ime.UsesKoreanLayout(_window)) Ime.SwitchToKoreanLayout(_window);
    }

    /// <summary>The next key must be judged in the new mode, so wait until the IME reports it.</summary>
    private static async Task Settle(IntPtr window, Lang target)
    {
        await Task.Delay(20);
        for (int i = 0; i < 30 && Ime.FocusedWindow() == window; i++)
        {
            if (Ime.CurrentMode(window) is not { } now || now == target) return;
            if (i == 10) Ime.Set(window, target);     // the toggle key did not take
            await Task.Delay(10);
        }
    }

    private static void Tap(int vk)
    {
        var inputs = new List<Native.INPUT>();
        AddKey(inputs, vk, OwnMark);
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
    }

    /// <summary>Handles the keys typed during an edit, strictly in order.</summary>
    private void Drain()
    {
        while (!_busy && _held.TryDequeue(out var held))
        {
            var (key, shift) = held;
            if (Judge(key, shift, repeat: false)) continue;     // swallowed by an edit
            var inputs = new List<Native.INPUT>();
            bool wrap = shift && !Held(VK_SHIFT);
            var input = new Native.INPUT { type = 1 };
            if (wrap) { input.u.ki = new Native.KEYBDINPUT { wVk = VK_LSHIFT, dwExtraInfo = OwnMark }; inputs.Add(input); }
            input.u.ki = new Native.KEYBDINPUT { wVk = (ushort)key.vkCode, wScan = (ushort)key.scanCode, dwFlags = key.flags & 1, dwExtraInfo = OwnMark };
            inputs.Add(input);
            input.u.ki.dwFlags |= Native.KEYEVENTF_KEYUP;
            inputs.Add(input);
            if (wrap) { input.u.ki = new Native.KEYBDINPUT { wVk = VK_LSHIFT, dwFlags = Native.KEYEVENTF_KEYUP, dwExtraInfo = OwnMark }; inputs.Add(input); }
            Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
        }
    }

    private static void AddKey(List<Native.INPUT> inputs, int vk, UIntPtr mark)
    {
        var input = new Native.INPUT { type = 1 };
        input.u.ki = new Native.KEYBDINPUT { wVk = (ushort)vk, dwExtraInfo = mark };
        inputs.Add(input);
        input.u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
        inputs.Add(input);
    }

    private static void AddUnicode(List<Native.INPUT> inputs, char c)
    {
        var input = new Native.INPUT { type = 1 };
        input.u.ki = new Native.KEYBDINPUT { wScan = c, dwFlags = Native.KEYEVENTF_UNICODE, dwExtraInfo = OwnMark };
        inputs.Add(input);
        input.u.ki.dwFlags |= Native.KEYEVENTF_KEYUP;
        inputs.Add(input);
    }
}
