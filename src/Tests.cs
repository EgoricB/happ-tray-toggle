using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Threading;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

#if STUB
[assembly: AssemblyProduct("HappTray isolated test fixture")]
[assembly: AssemblyVersion("3.3.6.591")]
class Stub
{
    // Keep an unowned top-level window for EnumWindows. ShowInTaskbar=false
    // would give it a hidden owner, so use a non-activating tool window.
    sealed class FixtureWindow : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get {
                var p = base.CreateParams;
                p.ExStyle = (p.ExStyle & ~0x40000) | 0x80 | 0x08000000;
                return p;
            }
        }
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        public bool PaintSuppressed() {
            IntPtr region = CreateRectRgn(0,0,0,0);
            try { return GetWindowRgn(Handle, region)==1; }
            finally { DeleteObject(region); }
        }
    }

    static void Flag(string name) {
        File.WriteAllText(name+".tmp", "ok");
        File.Move(name+".tmp", name);
    }

    [STAThread] static int Main(string[] args)
    {
        if (!String.Equals(Path.GetFullPath(".").TrimEnd('\\'), Application.StartupPath.TrimEnd('\\'),
                           StringComparison.OrdinalIgnoreCase)) return 2;
        if (args.Length != 1) return 3;
        if (args[0] == "happ://toggle") {
            File.AppendAllText("received.txt", args[0] + Environment.NewLine);
            Flag("toggle");
            return 0;
        }
        if (args[0] != "fixture") return 4;
        using (var form = new FixtureWindow())
        using (var timer = new System.Windows.Forms.Timer()) {
            form.Text = "Happ 3.3.6 (591)";
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-16000, -16000);
            form.FormClosing += delegate(object sender, FormClosingEventArgs e) {
                e.Cancel = true;
                form.Hide();
                File.AppendAllText("closes.txt", "close" + Environment.NewLine);
            };
            IntPtr handle = form.Handle;
            if (handle == IntPtr.Zero) return 5;
            var clock = Stopwatch.StartNew();
            int received = 0;
            timer.Interval = 20;
            timer.Tick += delegate {
                if (File.Exists("stop") || clock.ElapsedMilliseconds > 30000) {
                    timer.Stop(); Application.ExitThread(); return;
                }
                if (File.Exists("toggle")) {
                    File.Delete("toggle");
                    form.WindowState = FormWindowState.Normal;
                    form.Show();
                    Flag("handled" + (++received));
                }
                if (File.Exists("manual")) {
                    File.Delete("manual"); form.Show(); Flag("opened");
                }
                if (File.Exists("minimize")) {
                    File.Delete("minimize");
                    form.WindowState = FormWindowState.Minimized;
                }
                if (File.Exists("query")) {
                    File.Delete("query");
                    string state = !form.Visible ? "hidden" :
                        form.WindowState == FormWindowState.Minimized ? "minimized" : "visible";
                    Flag("state-" + (form.PaintSuppressed() ? "masked" : state));
                }
            };
            timer.Start(); Flag("ready");
            Application.Run();
        }
        return 0;
    }
}
#else
class Tests
{
    static int checks;
    static void OK(bool c, string name) { checks++; if (!c) throw new Exception(name); }

    // All startup scenarios use in-memory values and deterministic answers.
    sealed class StartupStore : IStartupStore
    {
        string command;
        bool? choice;
        public bool FailRead, FailCommand, FailChoice;
        public int Writes;
        public string Command {
            get { if (FailRead) throw new UnauthorizedAccessException(); return command; }
            set { Writes++; if (FailCommand) throw new UnauthorizedAccessException(); command=value; }
        }
        public bool? Choice {
            get { if (FailRead) throw new UnauthorizedAccessException(); return choice; }
            set { Writes++; if (FailChoice) throw new UnauthorizedAccessException(); choice=value; }
        }
    }

    static void CheckStartup()
    {
        const string exe=@"C:\Test Folder\HappTray.exe";
        const string own="\""+exe+"\" /tray";
        const string other="\"C:\\Another Folder\\HappTray.exe\" /tray";
        int prompts=0, warnings=0;
        bool answer=true, previous=false;
        Func<StartupStore,Startup> create = store => new Startup(store,exe,
            enabled => { prompts++; previous=enabled; return answer; }, () => warnings++);

        var fresh=new StartupStore();
        create(fresh).FirstRun(false);
        OK(prompts==0 && fresh.Writes==0 && warnings==0, "silent launch skips startup setup");
        create(fresh).FirstRun(true);
        OK(prompts==1 && !previous && fresh.Command==own && fresh.Choice==true,
           "opt-in quotes the exact executable and uses /tray");
        create(fresh).FirstRun(true);
        OK(prompts==1, "no repeat after opt-in");

        answer=false;
        create(fresh).Change();
        OK(prompts==2 && previous && fresh.Command==null && fresh.Choice==false,
           "explicit change disables current startup entry");
        var declined=new StartupStore();
        create(declined).FirstRun(true);
        create(declined).FirstRun(true);
        OK(prompts==3 && !previous && declined.Choice==false && declined.Command==null,
           "declining is remembered across launches");
        answer=true;
        create(declined).Change();
        OK(prompts==4 && !previous && declined.Choice==true && declined.Command==own,
           "explicit change still allows opting in later");

        var existing=new StartupStore { Command=own };
        create(existing).FirstRun(true);
        var moved=new StartupStore { Choice=true };
        create(moved).FirstRun(true);
        var foreign=new StartupStore { Command=other };
        create(foreign).FirstRun(true);
        OK(prompts==4 && existing.Command==own && foreign.Command==other && warnings==0,
           "prior choice or existing command suppresses first-run prompt");
        OK(!create(foreign).Set(false) && foreign.Command==other, "never delete another copy's entry");

        var direct=new StartupStore();
        var setup=create(direct);
        OK(setup.Set(true) && direct.Command==own && direct.Choice==true, "explicit startup enable");
        OK(setup.Set(false) && direct.Command==null && direct.Choice==false, "explicit startup disable");
        OK(prompts==4, "direct changes do not prompt");

        var blocked=new StartupStore { FailRead=true };
        create(blocked).FirstRun(true);
        OK(prompts==4 && blocked.Writes==0, "unreadable startup state does not disrupt launch");
        var denied=new StartupStore { FailCommand=true };
        warnings=0;
        create(denied).FirstRun(true);
        OK(prompts==5 && warnings==1 && denied.Command==null && denied.Choice==null,
           "registration failure warns once and does not remember opt-in");
        var forgetful=new StartupStore { FailChoice=true };
        warnings=0;
        answer=false;
        create(forgetful).FirstRun(true);
        OK(prompts==6 && warnings==1 && forgetful.Choice==null && forgetful.Command==null,
           "failure to save opt-out warns once");
    }

    static void CheckCircle(int size, bool on)
    {
        string state = on ? "on" : "off";
        string id = state + " " + size + "px ";
        using (var icon = Art.Make(size, state))
        using (var bitmap = icon.ToBitmap()) {
            OK(bitmap.Width == size && bitmap.Height == size, id + "dimensions");
            bool transparent = true, green = true, center = true, rim = true;
            int width = 0, height = 0, area = 0;
            for (int y=0; y<size; y++) for (int x=0; x<size; x++) {
                var c = bitmap.GetPixel(x, y);
                double dx = (x+.5)/size-.5, dy = (y+.5)/size-.5;
                double r = Math.Sqrt(dx*dx+dy*dy);
                if (r > .48 && c.A > 8) transparent = false;
                if (r < .20 && (on ? c.A < 240 : c.A > 8)) center = false;
                if (r > .314 && r < .37 && c.A < 235) rim = false;
                if (c.A >= 128) {
                    if (c.G < c.R+50 || c.G < c.B+20) green = false;
                    area++;
                    if (y == size/2) width++;
                    if (x == size/2) height++;
                }
            }
            OK(transparent && green, id + "green with transparent exterior");
            OK(center && rim, id + "solid disc or hollow ring");
            OK(width > 0 && Math.Abs(width-height)<=1, id + "round proportions");
            double expected = Math.PI*(.413*.413 - (on ? 0 : .272*.272))*size*size;
            OK(Math.Abs(area-expected) < .16*expected, id + "area");
        }
    }

    static void CheckPulse(int size, bool active)
    {
        string id = (active ? "on" : "off") + " pulse " + size + "px ";
        bool center = true, green = true;
        var coverage = new int[Art.PulseFrames];
        for (int frame=0; frame<coverage.Length; frame++)
        using (var icon = Art.MakePulse(size, active, frame))
        using (var bmp = icon.ToBitmap()) {
            int alpha = bmp.GetPixel(size/2, size/2).A;
            center &= active ? alpha>=240 : alpha<=8;
            for (int y=0; y<size; y++) for (int x=0; x<size; x++) {
                var c = bmp.GetPixel(x, y);
                coverage[frame] += c.A;
                if (c.A>=128 && (c.G<c.R+50 || c.G<c.B+20)) green=false;
            }
        }
        OK(center && green, id + "preserves the green connection indicator throughout");
        OK(coverage.Distinct().Count()>=3, id + "has multiple visible stages");
    }

    static void CheckTrayClick(bool twice)
    {
        int calls = 0, reads = 0, tick = 0;
        bool quiet = true, noUI = true;
        using (var sample = new Widget(
            // In the duplicate-click case the client never confirms a change.
            delegate { Interlocked.Increment(ref reads); return twice || Volatile.Read(ref calls)==0 ? Mode.Idle : Mode.Tun; },
            delegate { Interlocked.Increment(ref calls); }))
        using (var timer = new System.Windows.Forms.Timer()) {
            var icons = typeof(Widget).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Where(f => f.FieldType == typeof(NotifyIcon)).Select(f => (NotifyIcon)f.GetValue(sample)).ToArray();
            OK(icons.Length == 1, "one tray icon");
            // Raise the installed framework event on our own test icon. No desktop input.
            MethodInfo up=typeof(NotifyIcon).GetMethod("WmMouseUp",BindingFlags.NonPublic|BindingFlags.Instance);
            OK(up!=null && up.GetParameters().Length==2,".NET Framework NotifyIcon mouse release");
            int count=-1;
            icons[0].MouseClick+=delegate(object sender,MouseEventArgs e) {
                if(e.Button==MouseButtons.Left) count=e.Clicks;
            };
            Action<MouseButtons> click = b => up.Invoke(icons[0],new object[]{new Message(),b});
            Icon rest = null, pressed = null;
            bool advanced = false;
            timer.Interval = 120;
            timer.Tick += delegate {
                tick++;
                if (tick==1) rest=icons[0].Icon;
                if (tick==2) click(MouseButtons.Right);
                if (tick==3) click(MouseButtons.Middle);
                if (tick==2 || tick==3) OK(icons[0].Icon==rest, "non-left click has no pulse");
                if (tick==5) {
                    quiet = Volatile.Read(ref calls)==0;
                    click(MouseButtons.Left);
                    pressed=icons[0].Icon;
                    OK(pressed!=rest, "pulse starts immediately on an accepted click");
                }
                if (twice && (tick==6 || tick==7)) {
                    Icon before=icons[0].Icon;
                    advanced |= before!=rest && before!=pressed;
                    if (tick==6) click(MouseButtons.Left);
                    else sample.TrayMouseClick(null,new MouseEventArgs(MouseButtons.Left,1,0,0,0));
                    OK(icons[0].Icon==before, "ignored repeat does not restart the pulse");
                }
                noUI &= Application.OpenForms.Count==0 && icons[0].ContextMenuStrip==null && icons[0].ContextMenu==null;
                if (twice && tick==14) OK(advanced && icons[0].Icon==rest, "pulse advances and returns to the unchanged state");
                if (tick>=14) { timer.Stop(); sample.ExitThread(); }
            };
            timer.Start(); sample.Begin(); Application.Run(sample);
            OK(count==0,"actual NotifyIcon raises Clicks=0");
        }
        OK(tick>=14 && reads>0, "tray polled and exited");
        OK(quiet, "startup, right and middle buttons do not connect");
        OK(noUI, "no form or menu");
        OK(calls==1, twice ? "duplicate click suppressed" : "one click sends one command");
    }

    static void CheckToggleAgain()
    {
        int calls=0, firstDone=0, overlapped=0;
        bool first=false, second=false, ring=false, solid=false, noUI=true;
        var clock=Stopwatch.StartNew();
        using (var sample=new Widget(
            delegate { return Volatile.Read(ref calls)==1 ? Mode.Idle : Mode.Tun; },
            delegate {
                int n=Interlocked.Increment(ref calls); // State changes now, before the sender returns.
                if (n==1) { Thread.Sleep(3000); Volatile.Write(ref firstDone,1); }
                if (n==2 && Volatile.Read(ref firstDone)==0) Volatile.Write(ref overlapped,1);
            }))
        using (var timer=new System.Windows.Forms.Timer()) {
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            var icon=(NotifyIcon)typeof(Widget).GetField("icon",flags).GetValue(sample);
            var up=typeof(NotifyIcon).GetMethod("WmMouseUp",flags);
            Action click=delegate { up.Invoke(icon,new object[]{new Message(),MouseButtons.Left}); };
            timer.Interval=50;
            timer.Tick+=delegate {
                noUI &= Application.OpenForms.Count==0 && icon.Visible;
                int alpha;
                using (var b=icon.Icon.ToBitmap()) alpha=b.GetPixel(b.Width/2,b.Height/2).A;
                long ms=clock.ElapsedMilliseconds;
                if (!first && alpha>=240) {
                    first=true; clock.Restart(); click(); return;
                }
                if (first && !second && ms>=2000) {
                    ring=alpha<=8 && Volatile.Read(ref calls)==1;
                    second=true; click();
                }
                if (second && ms>=4000 && Volatile.Read(ref firstDone)==1 && alpha>=240)
                    solid=true;
                if (solid || ms>=6000) { timer.Stop(); sample.ExitThread(); }
            };
            timer.Start(); sample.Begin(); Application.Run(sample);
        }
        OK(first && ring, "green disc becomes ring before second click");
        OK(second && calls==2 && overlapped==1, "second toggle accepted while first sender finishes");
        OK(solid, "green disc returns and survives delayed first completion");
        OK(noUI, "tray stays visible without forms during both switches");
    }

    static string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test client");
    static string Flag(string name) { return Path.Combine(folder, name); }
    static void Request(string name) {
        File.WriteAllText(Flag(name+".tmp"), "ok");
        File.Move(Flag(name+".tmp"), Flag(name));
    }
    static void WaitFor(string name) {
        var clock = Stopwatch.StartNew();
        while (!File.Exists(Flag(name)) && clock.ElapsedMilliseconds<4000) {
            Application.DoEvents(); Thread.Sleep(15);
        }
        OK(File.Exists(Flag(name)), "fixture marker " + name);
    }
    static void CheckState(string expected) {
        Request("query"); WaitFor("state-" + expected); File.Delete(Flag("state-" + expected));
    }
    static void CheckSwitch(string stub, int n, string state)
    {
        OK(QuietSwitch.Send(stub), "send in state " + state);
        WaitFor("handled" + n);
        for (int i=0; i<30; i++) { Application.DoEvents(); Thread.Sleep(15); }
        CheckState(state);
        string[] lines = File.ReadAllLines(Flag("received.txt"));
        OK(lines.Length==n && lines.All(s => s=="happ://toggle"), "exactly one command per request");
        OK(File.ReadAllLines(Flag("closes.txt")).Length==1, "only the initially hidden window is closed once");
    }

    static void CheckWindow()
    {
        // Test.cmd creates a fresh directory, embeds the freshly compiled mock in
        // Tests.exe and never looks up an installed copy. Lock it until test exit.
        string stub = Flag("Happ.exe");
        OK((File.GetAttributes(folder) & FileAttributes.ReparsePoint)==0 &&
           (File.GetAttributes(stub) & FileAttributes.ReparsePoint)==0, "no redirected fixture");
        using (var locked = File.Open(stub, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var expected = Assembly.GetExecutingAssembly().GetManifestResourceStream("fixture"))
        using (var bytes = new MemoryStream()) {
            OK(expected!=null && expected.Length==locked.Length, "embedded fixture size");
            expected.CopyTo(bytes);
            OK(FileVersionInfo.GetVersionInfo(stub).ProductName=="HappTray isolated test fixture" &&
               File.ReadAllBytes(stub).SequenceEqual(bytes.ToArray()), "fixture identity");
            OK(Happ.Handler("\""+stub+"\" \"%1\"")==stub, "registered path with spaces");
            OK(!QuietSwitch.Send(stub) && !File.Exists(Flag("received.txt")), "do not launch a closed client");
            using (var p = Process.Start(new ProcessStartInfo(stub, "fixture") {
                WorkingDirectory=folder, UseShellExecute=false, CreateNoWindow=true
            })) {
                try {
                    WaitFor("ready");
                    CheckState("hidden");
                    CheckSwitch(stub, 1, "hidden");
                    Request("manual"); WaitFor("opened"); CheckState("visible");
                    CheckSwitch(stub, 2, "visible");
                    Request("minimize"); CheckState("minimized");
                    CheckSwitch(stub, 3, "minimized");
                } finally {
                    Request("stop");
                    OK(p.WaitForExit(3000) && p.ExitCode==0, "fixture stopped normally");
                }
            }
        }
    }

    [STAThread] static int Main()
    {
        try {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Run();
            Console.WriteLine("Passed {0} checks. No VPN commands sent to the installed client.", checks);
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine("Check failed: " + ex);
            return 1;
        }
    }

    static void Run()
    {
        foreach(Mode state in Enum.GetValues(typeof(Mode))) {
            bool connected=state==Mode.Tun || state==Mode.Proxy;
            OK(Widget.Indicator(state)==(connected?"on":"off"),"tray state "+state);
        }
        foreach(int size in new[]{16,20,24,32}) {
            CheckCircle(size,true);
            CheckCircle(size,false);
            CheckPulse(size,true);
            CheckPulse(size,false);
        }
        OK(Happ.IsHappTun("happ-tun"),"tun");
        OK(Happ.IsHappTun("Happ TUN 2"),"tun 2");
        OK(Happ.IsHappTun("happ-xray"),"xray");
        OK(!Happ.IsHappTun("Happiness"),"substring");
        OK(!Happ.IsHappTun("Wintun"),"foreign");
        OK(!Happ.IsHappTun("OtherVPN"),"other");
        OK(!Happ.IsHappTun("Xray"),"unknown");
        OK(Happ.LocalPort("http=127.0.0.1:8080;https=127.0.0.1:8123",8123),"HTTP proxy");
        OK(Happ.LocalPort("localhost:12345",12345),"localhost");
        OK(Happ.LocalPort("[::1]:7777",7777),"ipv6");
        OK(!Happ.LocalPort("127.0.0.1:8888",80),"wrong port");
        OK(!Happ.LocalPort("myproxy.com:8080",8080),"not local");
        OK(!Happ.LocalPort("localhost:7777.test.com",7777),"invalid");
        OK(Happ.Handler(@"""C:\Windows\notepad.exe"" ""%1""")==null,"reject unrelated");
        OK(Happ.Handler(@"""\\unknown\Happ.exe"" ""%1""")==null,"reject UNC");
        OK(Happ.Read(null)==Mode.Missing,"missing");
        OK(Happ.Resolve(true,false,true,false,true)==Mode.Tun,"tun");
        OK(Happ.Resolve(true,false,false,true,true)==Mode.Unknown,"tun without confirmed core");
        OK(Happ.Resolve(false,true,true,false,true)==Mode.Proxy,"proxy");
        OK(Happ.Resolve(false,true,false,false,true)==Mode.Idle,"other proxy");
        OK(Happ.Resolve(false,false,true,false,true)==Mode.Core,"core only");
        OK(Happ.Resolve(false,false,false,true,true)==Mode.Unknown,"no process access");
        OK(Happ.Resolve(false,false,false,false,false)==Mode.Closed,"closed");
        OK(Happ.Resolve(false,false,false,false,true)==Mode.Idle,"idle");
        CheckStartup();
        CheckTrayClick(false);
        CheckTrayClick(true);
        CheckToggleAgain();
        CheckWindow();
    }
}
#endif
