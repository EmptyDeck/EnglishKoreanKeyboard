using System.Diagnostics;
using Microsoft.Win32;
using AutoHangulEnglish.Core;

namespace AutoHangulEnglish.App;

internal static class Program
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "AutoHangulEnglish";

    [STAThread]
    private static void Main()
    {
        using var single = new Mutex(true, "Local\\" + AppName, out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        try
        {
            Run();
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void Run()
    {
        var settings = Settings.Load();
        var model = Model.Load(Path.Combine(AppContext.BaseDirectory, "model"));
        var engine = new Engine(model, settings.Exceptions);
        using var ui = new Control();
        ui.CreateControl();
        _ = ui.Handle;
        using var service = new KeyboardService(engine, settings, ui);

        using var on = MakeIcon("한", Color.FromArgb(0, 103, 192));
        using var off = MakeIcon("한", Color.Gray);
        using var tray = new NotifyIcon { Visible = true };
        var menu = new ContextMenuStrip();

        var enabled = new ToolStripMenuItem("자동 변환 (1+2+3)");
        enabled.Click += (_, _) => service.SetEnabled(!settings.Enabled);

        var exclude = new ToolStripMenuItem();
        string lastApp = "";
        exclude.Click += (_, _) =>
        {
            if (lastApp == "") return;
            if (settings.ExcludedApps.RemoveAll(a => a.Equals(lastApp, StringComparison.OrdinalIgnoreCase)) == 0)
                settings.ExcludedApps.Add(lastApp);
            settings.Save();
        };

        var startup = new ToolStripMenuItem("Windows 시작 시 실행");
        startup.Click += (_, _) =>
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key.GetValue(AppName) == null) key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(AppName);
        };

        var forget = new ToolStripMenuItem("되돌린 단어 목록 비우기");
        forget.Click += (_, _) =>
        {
            engine.Exceptions.Clear();
            settings.Exceptions.Clear();
            settings.Save();
        };

        var open = new ToolStripMenuItem("설정 파일 열기 (수정 후 다시 실행)");
        open.Click += (_, _) =>
        {
            settings.Save();
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Settings.FilePath}\"") { UseShellExecute = true });
        };

        var help = new ToolStripMenuItem("사용법: 양쪽 Shift = 직전 단어 바꾸기, 바로 Backspace = 되돌리기") { Enabled = false };
        var quit = new ToolStripMenuItem("종료");
        quit.Click += (_, _) => Application.Exit();

        menu.Items.AddRange(new ToolStripItem[] { enabled, exclude, startup, new ToolStripSeparator(), forget, open, help, new ToolStripSeparator(), quit });
        menu.Opening += (_, _) =>
        {
            enabled.Checked = settings.Enabled;
            // Opening the tray menu focuses the shell, so remember the app used before it.
            if (service.ForegroundApp is not ("" or "explorer") && service.ForegroundApp != AppName.ToLowerInvariant()) lastApp = service.ForegroundApp;
            exclude.Visible = lastApp != "";
            exclude.Text = $"{lastApp} 에서 끄기";
            exclude.Checked = settings.ExcludedApps.Contains(lastApp, StringComparer.OrdinalIgnoreCase);
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            startup.Checked = key?.GetValue(AppName) != null;
        };
        tray.ContextMenuStrip = menu;

        void Refresh()
        {
            tray.Icon = settings.Enabled ? on : off;
            tray.Text = settings.Enabled ? "한영 자동 변환: 켜짐" : "한영 자동 변환: 꺼짐";
        }
        service.EnabledChanged += Refresh;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) service.SetEnabled(!settings.Enabled); };
        Refresh();

        service.Start();
        Application.Run();
        tray.Visible = false;
    }

    private static Icon MakeIcon(string glyph, Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, 0, 0, 31, 31);
            using var font = new Font("Malgun Gothic", 17, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph, font, Brushes.White, new RectangleF(0, 0, 32, 32), format);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }
}
