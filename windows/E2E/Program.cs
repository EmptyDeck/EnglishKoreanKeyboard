// End-to-end test against the real Microsoft Korean IME.
// Start AutoHangulEnglish.exe first, then run: E2E.exe <report.txt>
// It types into its own window and stops as soon as that window loses focus.
using System.Runtime.InteropServices;
using System.Text;
using AutoHangulEnglish.App;
using AutoHangulEnglish.Core;

ApplicationConfiguration.Initialize();
var report = args.Length > 0 ? args[0] : "e2e-report.txt";
var form = new Form { Text = "AutoHangulEnglish E2E - 키보드를 잠시 만지지 마세요", Width = 700, Height = 300, TopMost = true, StartPosition = FormStartPosition.CenterScreen };
var box = new TextBox { Multiline = true, AcceptsReturn = true, AcceptsTab = true, Dock = DockStyle.Fill, Font = new Font("Malgun Gothic", 16) };
form.Controls.Add(box);

var cases = new (string Name, Lang Mode, string Keys, string Expected, int Delay)[]
{
    ("한글을 영어 상태로", Lang.En, "dkssudgktpdy ", "안녕하세요 ", 40),
    ("영어를 한글 상태로", Lang.Ko, "hello ", "hello ", 40),
    ("영어 그대로", Lang.En, "hello world this is fine ", "hello world this is fine ", 30),
    ("한글 그대로", Lang.Ko, "dkssud qksrkqtmqslek ", "안녕 반갑습니다 ", 30),
    ("짧은 단어 소급", Lang.En, "sks dhsmf wlqdp rksek ", "난 오늘 집에 간다 ", 40),
    ("영어 소급", Lang.Ko, "I want to go home ", "I want to go home ", 40),
    ("Enter", Lang.En, "dkssudgktpdy\n", "안녕하세요\r\n", 40),
    ("Enter 한글 상태", Lang.Ko, "hello\n", "hello\r\n", 40),
    ("문장부호", Lang.En, "dkssudgktpdy. ", "안녕하세요. ", 40),
    ("되돌리기", Lang.En, "dkssud \b", "dkssud ", 80),
    ("수동 전환", Lang.En, "rm^", "그", 80),
    ("교체 중 Ctrl+A", Lang.En, "dkssud %", "dkssud |안녕 ", 0),
    ("큐를 거친 Enter", Lang.En, "dkssud qksrkqtmqslek\n\n", "안녕 반갑습니다\r\n\r\n", 4),
    ("교체 직전 클릭", Lang.En, "dkssud &", "dkssud |안녕 ", 0),
    ("빠른 타자", Lang.En, "dkssudgktpdy qksrkqtmqslek dhsmf skfTlrk whgsp ", "안녕하세요 반갑습니다 오늘 날씨가 좋네 ", 8),
};

var log = new StringBuilder();
form.Shown += async (_, _) =>
{
    int passed = 0;
    try
    {
        // A background process may not take focus by itself; a click always can.
        await Task.Delay(300);
        Click(box.PointToScreen(new Point(30, 30)));
        await Task.Delay(500);
        foreach (var test in cases)
        {
            box.Clear();
            box.Focus();
            // Leaving and re-entering the box clears the engine's memory of earlier text.
            Click(box.PointToScreen(new Point(box.Width - 20, box.Height - 20)));
            await Task.Delay(150);
            Ime.Set(box.Handle, test.Mode);
            await Task.Delay(200);
            foreach (char c in test.Keys)
            {
                if (c == '&') { Click(box.PointToScreen(new Point(box.Width - 20, box.Height - 20))); continue; }
                if (Native.GetForegroundWindow() != form.Handle) throw new InvalidOperationException("창이 포커스를 잃어 중단");
                Type(c);
                await Task.Delay(test.Delay);
            }
            await Task.Delay(700);
            // Close any composition so TextBox.Text is complete.
            Click(box.PointToScreen(new Point(box.Width - 20, box.Height - 20)));
            await Task.Delay(200);
            bool ok = test.Expected.Split('|').Contains(box.Text);
            if (ok) passed++;
            log.AppendLine($"{(ok ? "PASS" : "FAIL")} {test.Name}: got {Show(box.Text)} want {Show(test.Expected)} mode={Ime.CurrentMode(box.Handle)}");
        }
    }
    catch (Exception e)
    {
        log.AppendLine("ABORT " + e.Message);
    }
    log.AppendLine($"{passed}/{cases.Length} passed");
    File.WriteAllText(report, log.ToString());
    form.Close();
};
Application.Run(form);

static string Show(string s) => "[" + s.Replace("\r", "\\r").Replace("\n", "\\n") + "]";

static void Type(char c)
{
    const int back = 0x08, enter = 0x0D, space = 0x20, lshift = 0xA0, rshift = 0xA1;
    if (c == '%') { Key(0xA2, false); Key('A', false); Key('A', true); Key(0xA2, true); return; }
    if (c == '^') { Key(lshift, false); Key(rshift, false); Key(rshift, true); Key(lshift, true); return; }
    int vk = c switch { '\b' => back, '\n' => enter, ' ' => space, '.' => 0xBE, _ => char.ToUpperInvariant(c) };
    bool shift = char.IsAsciiLetterUpper(c);
    if (shift) Key(lshift, false);
    Key(vk, false);
    Key(vk, true);
    if (shift) Key(lshift, true);
}

static void Key(int vk, bool up)
{
    var input = new Native.INPUT { type = 1 };
    input.u.ki = new Native.KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)MapVirtualKey((uint)vk, 0), dwFlags = up ? Native.KEYEVENTF_KEYUP : 0 };
    Native.SendInput(1, new[] { input }, Marshal.SizeOf<Native.INPUT>());
}

static void Click(Point p)
{
    Cursor.Position = p;
    var down = new Native.INPUT { type = 0 };
    down.u.mi = new Native.MOUSEINPUT { dwFlags = 2 };
    var up = new Native.INPUT { type = 0 };
    up.u.mi = new Native.MOUSEINPUT { dwFlags = 4 };
    Native.SendInput(2, new[] { down, up }, Marshal.SizeOf<Native.INPUT>());
}

[DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
