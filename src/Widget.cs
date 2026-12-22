using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyProduct("Happ Tray Toggle")]
[assembly: AssemblyVersion("1.4.0.0")]
[assembly: AssemblyTitle("Happ Tray Toggle")]
[assembly: AssemblyDescription("Unofficial one-click tray switch for Happ on Windows")]

internal static class Program
{
    private const string Instance = @"Local\HappTrayWidget.B632F790.1.instance";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "HappTrayWidget";

    private static bool SetStartup(bool enable)
    {
        string command = "\"" + Application.ExecutablePath + "\" /tray";
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
            if (enable) key.SetValue(RunName, command, RegistryValueKind.String);
            bool registered = String.Equals(key.GetValue(RunName) as string, command,
                                            StringComparison.OrdinalIgnoreCase);
            if (enable) return registered;
            // Do not remove another copy's startup entry.
            if (registered) key.DeleteValue(RunName, false);
            return key.GetValue(RunName) == null;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 1) return 2;
        string option = args.Length == 0 ? "/tray" : args[0].ToLowerInvariant();
        if (option == "/install" || option == "/uninstall") {
            try {
                if (!SetStartup(option == "/install")) return 1;
            } catch (Exception) { return 1; }
            if (option == "/uninstall") return 0;
        } else if (option != "/tray") {
            return 2;
        }

        bool first;
        using (var gate = new Mutex(true, Instance, out first)) {
            if (!first) return 0;
            try {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var tray = new Widget(
                    delegate { return Happ.Read(Happ.Find()); },
                    delegate { QuietSwitch.Send(Happ.Find()); })) {
                    tray.Begin();
                    Application.Run(tray);
                }
            } finally { gate.ReleaseMutex(); }
        }
        return 0;
    }
}

internal sealed class Widget : ApplicationContext
{
    private readonly Icon on, off;
    private readonly NotifyIcon icon;
    private readonly Timer timer = new Timer();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Func<Mode> read;
    private readonly Action toggle;
    private long nextClick;

    internal Widget(Func<Mode> read, Action toggle)
    {
        this.read = read;
        this.toggle = toggle;
        int size = Math.Min(256, Math.Max(16, SystemInformation.SmallIconSize.Width));
        on = Art.Make(size, "on");
        off = Art.Make(size, "off");
        icon = new NotifyIcon { Icon = off, Text = "Happ" };
        icon.MouseClick += TrayMouseClick;
        timer.Interval = 750;
        timer.Tick += delegate { Refresh(); };
    }

    internal static string Indicator(Mode mode) { return Happ.Active(mode) ? "on" : "off"; }

    internal void Begin()
    {
        Refresh();
        icon.Visible = true;
        timer.Start();
    }

    internal void TrayMouseClick(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right && Control.ModifierKeys == Keys.Control) {
            ExitThread();
            return;
        }
        // .NET Framework NotifyIcon reports zero clicks even for a normal left click.
        long now = clock.ElapsedMilliseconds;
        if (e.Button != MouseButtons.Left || now < nextClick) return;
        nextClick = now + Math.Max(700, SystemInformation.DoubleClickTime + 50);

        // A slow handoff to Happ must not block the next click or the indicator.
        ThreadPool.QueueUserWorkItem(delegate(object unused) {
            try { toggle(); }
            catch (Exception) { /* Do not retry a toggle with an uncertain result. */ }
        });
    }

    private void Refresh()
    {
        Mode state;
        try { state = read(); }
        catch (Exception) { state = Mode.Unknown; }
        Icon next = Indicator(state) == "on" ? on : off;
        if (icon.Icon != next) icon.Icon = next;

        bool ru = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        string label;
        switch (state) {
            case Mode.Proxy:
            case Mode.Tun: label = ru ? "VPN включён" : "VPN on"; break;
            case Mode.Idle: label = ru ? "VPN выключен" : "VPN off"; break;
            case Mode.Closed:
            case Mode.Missing: label = ru ? "Запусти Happ" : "Start Happ first"; break;
            default: label = ru ? "Подключение не подтверждено" : "Connection not confirmed"; break;
        }
        string text = "Happ · " + label;
        if (icon.Text != text) icon.Text = text;
    }

    protected override void ExitThreadCore()
    {
        timer.Stop();
        icon.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) {
            timer.Dispose();
            icon.Visible = false;
            icon.Dispose();
            on.Dispose();
            off.Dispose();
        }
        base.Dispose(disposing);
    }
}
