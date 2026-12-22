using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Only address the user's existing Happ main window. The secondary process
// forwards a single deep link. SW_HIDE on its STARTUPINFO alone is insufficient:
// the *existing* Qt instance may restore its own window on receipt.
internal sealed class QuietSwitch
{
    internal enum View { Hidden, Minimized, Visible }

    private delegate bool Visitor(IntPtr w,IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor callback,IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr w,int which);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr w,StringBuilder name,int n);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr w,StringBuilder text,int n);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr w);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr w,uint msg,IntPtr command,IntPtr arg);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr w,IntPtr region);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr w,IntPtr region,bool repaint);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int x,int y,int right,int bottom);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    private readonly IntPtr window;
    private readonly int pid;
    private readonly uint thread;
    private readonly long birth;
    private readonly string path;
    private readonly View before;

    private QuietSwitch(IntPtr hwnd,int id,uint tid,long created,string exe)
    {
        window=hwnd; pid=id; thread=tid; birth=created; path=exe;
        before=State(hwnd);
    }

    private static View State(IntPtr hwnd)
    {
        if(!IsWindowVisible(hwnd)) return View.Hidden;
        return IsIconic(hwnd)?View.Minimized:View.Visible;
    }

    private static bool MainWindow(IntPtr hwnd)
    {
        if(GetWindow(hwnd,4)!=IntPtr.Zero) return false; // GW_OWNER, exclude dialogs
        var name=new StringBuilder(160);
        if(GetClassName(hwnd,name,name.Capacity)==0) return false;
#if TESTS
        if(!name.ToString().StartsWith("WindowsForms10.Window.",StringComparison.Ordinal)) return false;
#else
        if(!Regex.IsMatch(name.ToString(),@"^Qt[56][\w]*QWindow[\w]*$")) return false;
#endif
        var title=new StringBuilder(128);
        return GetWindowText(hwnd,title,title.Capacity)>0 &&
            Regex.IsMatch(title.ToString(),@"^Happ(?:\s+\d+(?:\.\d+){1,3}(?:\s+\(\d+\))?)?$");
    }

    private static QuietSwitch Locate(string file)
    {
        if(!File.Exists(file) || !String.Equals(Path.GetFileName(file),"Happ.exe",StringComparison.OrdinalIgnoreCase)) return null;
#if TESTS
        if(FileVersionInfo.GetVersionInfo(file).ProductName!="HappTray isolated test fixture") return null;
#endif
        int session;
        using(var me=Process.GetCurrentProcess()) session=me.SessionId;
        QuietSwitch result=null;
        foreach(var p in Process.GetProcessesByName("Happ")) using(p) {
            try {
                if(p.SessionId!=session || !String.Equals(Happ.ImagePath(p.Id),file,StringComparison.OrdinalIgnoreCase)) continue;
                int id=p.Id;
                long stamp=p.StartTime.ToFileTimeUtc();
                bool duplicate=false;
                EnumWindows(delegate(IntPtr hwnd,IntPtr ignored) {
                    int owner;
                    uint tid=GetWindowThreadProcessId(hwnd,out owner);
                    if(owner==id && tid!=0 && MainWindow(hwnd)) {
                        if(result!=null) {duplicate=true;return false;}
                        result=new QuietSwitch(hwnd,id,tid,stamp,file);
                    }
                    return true;
                },IntPtr.Zero);
                if(duplicate) return null;
            } catch(InvalidOperationException) {}
              catch(System.ComponentModel.Win32Exception) {}
        }
        return result;
    }

    private bool SameHandle()
    {
        int owner;
        return GetWindowThreadProcessId(window,out owner)==thread && owner==pid;
    }
    private bool Valid()
    {
        try {
            if(!SameHandle() || !MainWindow(window) || IsHungAppWindow(window)) return false;
            using(var p=Process.GetProcessById(pid))
                return p.StartTime.ToFileTimeUtc()==birth &&
                    String.Equals(Happ.ImagePath(pid),path,StringComparison.OrdinalIgnoreCase);
        } catch {return false;}
    }

    // Prevent even the first painted frame while the normally hidden window
    // reacts to the link. Respect custom window shapes, and undo only our own
    // temporary empty region. Windows takes ownership on a successful call.
    private bool SuppressPaint()
    {
        if(before==View.Visible || !SameHandle() || State(window)!=before) return false;
        IntPtr empty=CreateRectRgn(0,0,0,0);
        if(empty==IntPtr.Zero) return false;
        if(GetWindowRgn(window,empty)==0 && SetWindowRgn(window,empty,false)!=0) return true;
        DeleteObject(empty);
        return false;
    }

    private void RestorePaint()
    {
        if(!SameHandle()) return;
        IntPtr check=CreateRectRgn(0,0,0,0);
        try {
            if(check==IntPtr.Zero || GetWindowRgn(window,check)==1) // NULLREGION
                SetWindowRgn(window,IntPtr.Zero,true);
        } finally {if(check!=IntPtr.Zero) DeleteObject(check);}
    }

    private bool Run()
    {
        if(!Valid() || State(window)!=before) return false;
        bool masked=SuppressPaint();
        try {
            if(!SameHandle() || State(window)!=before) return false;
            var info=new ProcessStartInfo(path,"happ://toggle") {
                WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false,
                WindowStyle=ProcessWindowStyle.Hidden,CreateNoWindow=true
            };
            using(var sender=Process.Start(info)) {
                if(sender==null) return false;
                if(before==View.Visible) return true;
                var clock=Stopwatch.StartNew();

                while(clock.ElapsedMilliseconds<1350 && SameHandle()) {
                    if(State(window)==View.Visible) {
                        if(!Valid()) break;
                        // Ask Qt to do its own close-to-tray once. A raw SW_HIDE
                        // would desynchronize the native tray and the QML window.
                        if(before==View.Hidden) PostMessage(window,0x0010,IntPtr.Zero,IntPtr.Zero);
                        else PostMessage(window,0x0112,new IntPtr(0xF020),IntPtr.Zero);
                        long limit=clock.ElapsedMilliseconds+700;
                        while(clock.ElapsedMilliseconds<limit && SameHandle() && State(window)==View.Visible)
                            Thread.Sleep(5);
                        break;
                    }

                    Thread.Sleep(4);
                }
            }
            return true;
        } finally {
            if(masked) RestorePaint();
        }
    }

    internal static bool Send(string file)
    {
        var target=Locate(file);
        return target!=null && target.Run();
    }
}
