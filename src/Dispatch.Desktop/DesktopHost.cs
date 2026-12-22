using System.Diagnostics;
using Photino.NET;

namespace Dispatch.Desktop;

// Native tray lives with the host. Each webview is a disposable child so closing a
// window actually returns its native heap to the OS. Never pass session URLs in argv.
public sealed class DesktopHost(Func<string> issue, string origin, Action quit) : IDisposable
{
    readonly List<Process> windows = [];
    ITray? tray;
    public void Start()
    {
        tray = OperatingSystem.IsWindows() ? new WindowsTray() :
            OperatingSystem.IsMacOS() ? new MacTray() : new LinuxTray();
        tray.Start(Open, quit);
        Open(false);
    }
    public void Review() => tray?.Review();
    void Open(bool focus)
    {
        var path = focus ? "/focus/review" : "/";
        var info = new ProcessStartInfo(Environment.ProcessPath!) {
            UseShellExecute=false, RedirectStandardInput=true, CreateNoWindow=true
        };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
        info.ArgumentList.Add("--window");
        try
        {
            var child=Process.Start(info)!;
            lock(windows)
            {
                windows.RemoveAll(p=>{if(!p.HasExited) return false; p.Dispose(); return true;});
                windows.Add(child);
            }
            child.StandardInput.WriteLine(origin+path+"#pair="+issue());
            child.StandardInput.Close();
        }
        catch(Exception e) { Console.Error.WriteLine("Cannot open Dispatch window: "+e.GetType().Name); }
    }

    public static void Render()
    {
        var url=Console.ReadLine();
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Host!="127.0.0.1" || uri.Scheme!="http")
            throw new InvalidOperationException("Expected local Dispatch window.");
        var focus=uri.AbsolutePath.StartsWith("/focus/");
        var window=new PhotinoWindow().SetLogVerbosity(0).SetTitle(focus?"Dispatch · Review":"Dispatch")
            .SetUseOsDefaultSize(false).SetSize(focus?550:1250,focus?710:820)
            .SetMinSize(360,440).SetDevToolsEnabled(false).SetGrantBrowserPermissions(false)
            .SetFileSystemAccessEnabled(false).SetWebSecurityEnabled(true);
        window.RegisterWebMessageReceivedHandler((_,message)=>{
            if (message=="expand") window.SetSize(1250,820);
            if (message=="close") window.Close();
        });
        window.Load(url!).WaitForClose();
    }
    public void Dispose()
    {
        tray?.Dispose();
        lock(windows) foreach(var process in windows)
        {
            if(!process.HasExited) process.Kill();
            process.Dispose();
        }
    }
}
interface ITray : IDisposable
{
    void Start(Action<bool> open, Action quit);
    void Review();
}
