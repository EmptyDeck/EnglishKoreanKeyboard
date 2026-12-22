using AutoHangulEnglish.Core;

namespace AutoHangulEnglish.App;

/// <summary>Reads and sets the Korean/English state of the focused window.</summary>
internal static class Ime
{
    private const int Korean = 0x12, English = 0x09;

    public static IntPtr FocusedWindow()
    {
        var foreground = Native.GetForegroundWindow();
        uint thread = Native.GetWindowThreadProcessId(foreground, out _);
        var info = new Native.GUITHREADINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.GUITHREADINFO>() };
        return Native.GetGUIThreadInfo(thread, ref info) && info.hwndFocus != IntPtr.Zero ? info.hwndFocus : foreground;
    }

    private static int PrimaryLanguage(IntPtr window)
    {
        uint thread = Native.GetWindowThreadProcessId(window, out _);
        return (int)(Native.GetKeyboardLayout(thread).ToInt64() & 0x3FF);
    }

    private static bool Ask(IntPtr window, int command, int value, out long result)
    {
        result = 0;
        var ime = Native.ImmGetDefaultIMEWnd(window);
        if (ime == IntPtr.Zero) return false;
        const uint abortIfHung = 2;
        if (Native.SendMessageTimeout(ime, Native.WM_IME_CONTROL, command, value, abortIfHung, 40, out var reply) == IntPtr.Zero)
            return false;
        result = reply.ToInt64();
        return true;
    }

    /// <summary>null: a layout we must not touch (Japanese, Chinese, ...) or unknown state.</summary>
    public static Lang? CurrentMode(IntPtr window)
    {
        int language = PrimaryLanguage(window);
        // Console windows report no layout for their host thread; rely on the IME then.
        if (language == English) return Lang.En;
        if (language != Korean && language != 0) return null;
        if (!Ask(window, Native.IMC_GETOPENSTATUS, 0, out var open)) return null;
        if (open == 0) return Lang.En;
        return Ask(window, Native.IMC_GETCONVERSIONMODE, 0, out var mode) ? ((mode & 1) != 0 ? Lang.Ko : Lang.En) : null;
    }

    public static bool UsesKoreanLayout(IntPtr window) => PrimaryLanguage(window) is Korean or 0;

    public static void Set(IntPtr window, Lang target)
    {
        if (!Ask(window, Native.IMC_GETCONVERSIONMODE, 0, out var mode)) return;
        long wanted = target == Lang.Ko ? mode | 1 : mode & ~1L;
        if (target == Lang.Ko) Ask(window, Native.IMC_SETOPENSTATUS, 1, out _);
        Ask(window, Native.IMC_SETCONVERSIONMODE, (int)wanted, out _);
    }

    /// <summary>For users who keep a separate US layout next to the Korean IME.</summary>
    public static bool SwitchToKoreanLayout(IntPtr window)
    {
        int count = Native.GetKeyboardLayoutList(0, null);
        var layouts = new IntPtr[count];
        Native.GetKeyboardLayoutList(count, layouts);
        foreach (var layout in layouts)
        {
            if ((layout.ToInt64() & 0x3FF) != Korean) continue;
            Native.PostMessage(window, Native.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout);
            return true;
        }
        return false;
    }
}
