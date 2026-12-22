using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyProduct("Happ Tray Toggle")]
[assembly: AssemblyVersion("1.6.0.0")]
[assembly: AssemblyTitle("Happ Tray Toggle")]
[assembly: AssemblyDescription("Unofficial one-click tray switch for Happ on Windows")]

internal static class Program
{
    private const string Instance = @"Local\HappTrayWidget.B632F790.1.instance";
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 1) return 2;
        var startup = Startup.ForCurrentUser();
        string option = args.Length == 0 ? "/tray" : args[0].ToLowerInvariant();
        if (option == "/install" || option == "/uninstall") {
            try {
                if (!startup.Set(option == "/install")) return 1;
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
                startup.FirstRun(args.Length == 0);
                using (var tray = new Widget(
                    delegate { return Happ.Read(Happ.Find()); },
                    delegate { QuietSwitch.Send(Happ.Find()); }, startup.Change)) {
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
    private const int PollMs = 750;
    private readonly Icon on, off;
    private readonly Icon[] onPulse = new Icon[Art.PulseFrames];
    private readonly Icon[] offPulse = new Icon[Art.PulseFrames];
    private long pulseStart = -1;
    private bool active;
    private readonly NotifyIcon icon;
    private readonly Timer timer = new Timer();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Func<Mode> read;
    private readonly Action toggle;
    private readonly Action configureStartup;
    private long nextClick;

    internal Widget(Func<Mode> read, Action toggle, Action configureStartup = null)
    {
        this.read = read;
        this.toggle = toggle;
        this.configureStartup = configureStartup;
        int size = Math.Min(256, Math.Max(16, SystemInformation.SmallIconSize.Width));
        on = Art.Make(size, "on");
        off = Art.Make(size, "off");
        // Cache both states once. No drawing or icon allocation in the click path.
        for (int i = 0; i < Art.PulseFrames; i++) {
            onPulse[i] = Art.MakePulse(size, true, i);
            offPulse[i] = Art.MakePulse(size, false, i);
        }
        icon = new NotifyIcon { Icon = off, Text = "Happ" };
        icon.MouseClick += TrayMouseClick;
        timer.Interval = PollMs;
        timer.Tick += delegate { Tick(); };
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
        if (e.Button == MouseButtons.Right) {
            if (Control.ModifierKeys == Keys.Control) ExitThread();
            else if (Control.ModifierKeys == Keys.Shift && configureStartup != null) configureStartup();
            return;
        }
        // .NET Framework NotifyIcon reports zero clicks even for a normal left click.
        long now = clock.ElapsedMilliseconds;
        if (e.Button != MouseButtons.Left || now < nextClick) return;
        nextClick = now + Math.Max(700, SystemInformation.DoubleClickTime + 50);

        pulseStart = now;
        timer.Interval = Art.FrameMs / 2;
        icon.Icon = active ? onPulse[0] : offPulse[0];

        // A slow handoff to Happ must not block the next click or the indicator.
        ThreadPool.QueueUserWorkItem(delegate(object unused) {
            try { toggle(); }
            catch (Exception) { /* Do not retry a toggle with an uncertain result. */ }
        });
    }

    private void Tick()
    {
        if (pulseStart >= 0) {
            // Use elapsed time so a delayed shell update never stretches the effect.
            long frame = (clock.ElapsedMilliseconds - pulseStart) / Art.FrameMs;
            if (frame < Art.PulseFrames) {
                Icon next = (active ? onPulse : offPulse)[frame];
                if (icon.Icon != next) icon.Icon = next;
                return;
            }
            pulseStart = -1;
            timer.Interval = PollMs;
        }
        // Read the real state as the pulse ends, even if the command failed.
        Refresh();
    }

    private void Refresh()
    {
        Mode state;
        try { state = read(); }
        catch (Exception) { state = Mode.Unknown; }
        active = Indicator(state) == "on";
        Icon next = active ? on : off;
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
            foreach (var frame in onPulse) frame.Dispose();
            foreach (var frame in offPulse) frame.Dispose();
            on.Dispose();
            off.Dispose();
        }
        base.Dispose(disposing);
    }
}
