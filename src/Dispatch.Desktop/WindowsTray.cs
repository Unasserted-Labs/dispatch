using System.Runtime.InteropServices;

namespace Dispatch.Desktop;

// A hidden top-level window receives Shell_NotifyIcon callbacks on its own message pump.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
sealed class WindowsTray : ITray
{
    const uint TrayMessage = 0x8001, Attention = 0x8002;
    delegate nint WindowProc(nint h,uint msg,nint w,nint l);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct IconData
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Tip;
        public uint State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint Balloon;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Msg {public nint Window; public uint Id; public nint W,L; public uint Time; public int X,Y; public uint Private;}
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint CreateWindowExW(int ex,string cls,string name,int style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32")] static extern nint SetWindowLongPtrW(nint h,int index,WindowProc proc);
    [DllImport("user32")] static extern nint CallWindowProcW(nint proc,nint h,uint msg,nint w,nint l);
    [DllImport("user32")] static extern int GetMessageW(out Msg msg,nint h,uint min,uint max);
    [DllImport("user32")] static extern nint DispatchMessageW(ref Msg msg);
    [DllImport("user32")] static extern bool PostMessageW(nint h,uint msg,nint w,nint l);
    [DllImport("user32")] static extern nint CreatePopupMenu();
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool AppendMenuW(nint menu,uint flags,nuint id,string title);
    [DllImport("user32")] static extern bool GetCursorPos(out System.Drawing.Point pt);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] static extern int TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint window,nint rect);
    [DllImport("user32")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint LoadImageW(nint module,string path,uint type,int w,int h,uint flags);
    [DllImport("shell32",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint command,ref IconData icon);
    nint handle;
    public void Start(Action<bool> open,Action quit)
    {
        var thread=new Thread(()=>{
            var file=Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()+".ico");
            using(var input=typeof(WindowsTray).Assembly.GetManifestResourceStream("Dispatch.Desktop.dispatch.ico")!)
            using(var output=new FileStream(file,FileMode.CreateNew)) input.CopyTo(output);
            var image=LoadImageW(0,file,1,32,32,16);
            File.Delete(file);
            handle=CreateWindowExW(0,"STATIC","Dispatch",0,0,0,0,0,0,0,0,0);
            var icon=new IconData{Size=Marshal.SizeOf<IconData>(),Window=handle,Id=1,Icon=image,Message=TrayMessage,Flags=7,Tip="Dispatch",Info="",Title="Dispatch"};
            nint original=0;
            WindowProc proc=(h,msg,w,l)=>{
                if(msg==Attention)
                {
                    icon.Flags=16;icon.Info="A conversation needs review.";icon.InfoFlags=1;
                    Shell_NotifyIconW(1,ref icon);
                    return 0;
                }
                if(msg==TrayMessage)
                {
                    switch((int)l&0xffff)
                    {
                        case 0x405: open(true); break;
                        case 0x202: open(false); break;
                        case 0x205:
                            var menu=CreatePopupMenu();
                            AppendMenuW(menu,0,1,"Open Dispatch");
                            AppendMenuW(menu,0,2,"Review next");
                            AppendMenuW(menu,0,3,"Quit Dispatch");
                            GetCursorPos(out var p);
                            SetForegroundWindow(h);
                            var item=TrackPopupMenu(menu,0x102,p.X,p.Y,0,h,0);
                            DestroyMenu(menu);
                            if(item==3) quit();
                            else if(item>0) open(item==2);
                            break;
                    }
                    return 0;
                }
                return CallWindowProcW(original,h,msg,w,l);
            };
            original=SetWindowLongPtrW(handle,-4,proc);
            Shell_NotifyIconW(0,ref icon);
            while(GetMessageW(out var msg,0,0,0)>0) DispatchMessageW(ref msg);
            Shell_NotifyIconW(2,ref icon);
            GC.KeepAlive(proc);
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
    public void Review(){if(handle!=0) PostMessageW(handle,Attention,0,0);}
    public void Dispose(){if(handle!=0) PostMessageW(handle,0x12,0,0);}
}
