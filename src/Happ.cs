using System;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

internal enum Mode { Missing, Closed, Idle, Tun, Proxy, Core, Unknown }

internal static class Happ
{
    internal static string Find()
    {
        foreach (var root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                   Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)})
        {
            if (String.IsNullOrEmpty(root)) continue;
            string file=Path.Combine(root,"FlyFrogLLC","Happ","Happ.exe");
            if (File.Exists(file)) return file;
        }
        try {
            using (var key=Registry.ClassesRoot.OpenSubKey(@"happ\shell\open\command")) {
                if(key!=null) return Handler(key.GetValue(null) as string);
            }
        } catch { }
        return null;
    }

    internal static string Handler(string value)
    {
        if (String.IsNullOrWhiteSpace(value)) return null;
        var match=Regex.Match(value.Trim(),@"^(?:""([^""]+)""|([^\s""]+))");
        if (!match.Success) return null;
        string path=match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value;
        if(!Regex.IsMatch(path,@"^[a-zA-Z]:\\") || !String.Equals(Path.GetFileName(path),"Happ.exe",StringComparison.OrdinalIgnoreCase)) return null;
        return File.Exists(path) ? path : null;
    }

    // Only adapter aliases associated with Happ. An arbitrary Wintun adapter
    // or a different VPN must not turn our indicator green.
    internal static bool IsHappTun(string name)
    {
        return name!=null && Regex.IsMatch(name.Trim(),@"^happ(?:[-_ ]?(?:tun|xray))?(?:[-_ #]?\d+)*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }

    internal static bool LocalPort(string setting,int port)
    {
        if (String.IsNullOrEmpty(setting) || port<=0 || port>65535) return false;
        foreach (string part in setting.Split(';')) {
            string item=part.Trim();
            int eq=item.IndexOf('=');
            if(eq>=0) item=item.Substring(eq+1).Trim();
            var match=Regex.Match(item,@"^(?:(?:https?|socks[45]?)://)?(?:127\.0\.0\.1|localhost|\[::1\]):([0-9]{1,5})/?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(match.Success && Int32.Parse(match.Groups[1].Value)==port) return true;
        }
        return false;
    }

    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern IntPtr OpenProcess(int access,bool inherit,int id);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder name,ref int length);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    internal static string ImagePath(int pid)
    {
        IntPtr h=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if(h==IntPtr.Zero) return null;
        try {
            int length=4096; var buffer=new StringBuilder(length);
            return QueryFullProcessImageName(h,0,buffer,ref length)?buffer.ToString():null;
        } finally { CloseHandle(h); }
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr rows,ref int size,bool sort,int family,int table,uint reserved);

    // Check listening sockets only. No data leaves this computer.
    private static bool UsesProxy(HashSet<int> owners)
    {
        string setting;
        using (var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings")) {
            if(key==null || Convert.ToInt32(key.GetValue("ProxyEnable",0))!=1) return false;
            setting=key.GetValue("ProxyServer") as string;
        }
        if(String.IsNullOrEmpty(setting)) return false;
        foreach(int family in new[]{2,23}) {
            int size=0;
            if(GetExtendedTcpTable(IntPtr.Zero,ref size,false,family,3,0)!=122 || size<4 || size>16777216) continue;
            IntPtr memory=Marshal.AllocHGlobal(size);
            try {
                if(GetExtendedTcpTable(memory,ref size,false,family,3,0)!=0) continue;
                int stride=family==2?24:56;
                int count=Math.Min(Marshal.ReadInt32(memory),(size-4)/stride);
                for(int i=0;i<count;i++) {
                    int offset=4+i*stride;
                    if(!owners.Contains(Marshal.ReadInt32(memory,offset+stride-4))) continue;
                    byte[] address=new byte[family==2?4:16];
                    Marshal.Copy(IntPtr.Add(memory,offset+(family==2?4:0)),address,0,address.Length);
                    var ip=new IPAddress(address);
                    if(!ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any) && !IPAddress.IsLoopback(ip)) continue;
                    int p=offset+(family==2?8:20);
                    int port=(Marshal.ReadByte(memory,p)<<8)+Marshal.ReadByte(memory,p+1);
                    if(LocalPort(setting,port)) return true;
                }
            } finally { Marshal.FreeHGlobal(memory); }
        }
        return false;
    }

    internal static Mode Resolve(bool activeAdapter,bool ownProxy,bool core,bool uncertain,bool gui)
    {
        if(activeAdapter) return core?Mode.Tun:Mode.Unknown;
        if(ownProxy && core) return Mode.Proxy;
        if(core) return Mode.Core;
        if(uncertain) return Mode.Unknown;
        return gui?Mode.Idle:Mode.Closed;
    }

    internal static Mode Read(string path)
    {
        if (String.IsNullOrEmpty(path) || !File.Exists(path)) return Mode.Missing;
        bool tun=false,gui=false,uncertain=false;
        var owners=new HashSet<int>();
        string corePath=Path.Combine(Path.GetDirectoryName(path),"core","xray.exe");
        try {
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                if(nic.OperationalStatus==OperationalStatus.Up && IsHappTun(nic.Name)) { tun=true; break; }
            }
        } catch { uncertain=true; }
        try {
            foreach(var proc in Process.GetProcessesByName("Happ")) using(proc) {
                string image=ImagePath(proc.Id);
                if(image==null) uncertain=true;
                else if(String.Equals(image,path,StringComparison.OrdinalIgnoreCase)) gui=true;
            }
            foreach(var proc in Process.GetProcessesByName("xray")) using(proc) {
                string image=ImagePath(proc.Id);
                if (image==null) uncertain=true;
                else if (String.Equals(image,corePath,StringComparison.OrdinalIgnoreCase)) owners.Add(proc.Id);
            }
            bool core=owners.Count>0;
            bool proxy=core && !tun && UsesProxy(owners);
            return Resolve(tun,proxy,core,uncertain,gui);
        } catch {return Mode.Unknown;}
    }

    internal static bool Active(Mode m) {return m==Mode.Tun || m==Mode.Proxy;}
}
