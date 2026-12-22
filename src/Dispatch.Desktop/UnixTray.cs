using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dispatch.Desktop;

sealed class LinuxTray : ITray
{
    const string Gtk="libgtk-3.so.0";
    delegate void Handler(nint sender,nint data);
    [DllImport(Gtk)] static extern int gtk_init_check(nint argc,nint argv);
    [DllImport(Gtk)] static extern nint gtk_status_icon_new_from_icon_name(string name);
    [DllImport(Gtk)] static extern void gtk_status_icon_set_tooltip_text(nint icon,string text);
    [DllImport(Gtk)] static extern void gtk_main();
    [DllImport(Gtk)] static extern void gtk_main_quit();
    [DllImport("libgobject-2.0.so.0")] static extern ulong g_signal_connect_data(nint instance,string signal,Handler callback,nint data,nint notify,int flags);
    delegate void Popup(nint sender,uint button,uint time,nint data);
    [DllImport("libgobject-2.0.so.0",EntryPoint="g_signal_connect_data")] static extern ulong ConnectPopup(nint instance,string signal,Popup callback,nint data,nint notify,int flags);
    [DllImport(Gtk)] static extern nint gtk_menu_new();
    [DllImport(Gtk)] static extern nint gtk_menu_item_new_with_label(string label);
    [DllImport(Gtk)] static extern void gtk_menu_shell_append(nint menu,nint item);
    [DllImport(Gtk)] static extern void gtk_widget_show_all(nint widget);
    [DllImport(Gtk)] static extern void gtk_menu_popup_at_pointer(nint menu,nint eventPointer);
    volatile bool initialized;
    public void Start(Action<bool> open,Action quit)
    {
        new Thread(()=>{
            try
            {
                if(gtk_init_check(0,0)==0)return;
                var icon=gtk_status_icon_new_from_icon_name("mail-unread");
                gtk_status_icon_set_tooltip_text(icon,"Dispatch · Open inbox");
                Handler handler=(_,_)=>open(false);
                g_signal_connect_data(icon,"activate",handler,0,0,0);
                var menu=gtk_menu_new();
                List<Handler> callbacks=[];
                void Add(string title, Action action)
                {
                    var item=gtk_menu_item_new_with_label(title);
                    Handler callback=(_,_)=>action();
                    callbacks.Add(callback);
                    g_signal_connect_data(item,"activate",callback,0,0,0);
                    gtk_menu_shell_append(menu,item);
                }
                Add("Open Dispatch",()=>open(false));
                Add("Review next",()=>open(true));
                Add("Quit Dispatch",quit);
                gtk_widget_show_all(menu);
                Popup popup=(_,_,_,_)=>gtk_menu_popup_at_pointer(menu,0);
                ConnectPopup(icon,"popup-menu",popup,0,0,0);
                initialized=true;
                gtk_main();
                GC.KeepAlive(handler); GC.KeepAlive(callbacks); GC.KeepAlive(popup);
            }
            catch(DllNotFoundException){Console.Error.WriteLine("GTK tray unavailable.");}
        }){IsBackground=true}.Start();
    }
    public void Review()
    {
        if(File.Exists("/usr/bin/notify-send"))
            Process.Start("/usr/bin/notify-send","Dispatch \"A conversation needs review.\"")?.Dispose();
    }
    public void Dispose(){if(initialized) gtk_main_quit();}
}

sealed class MacTray : ITray
{
    Process? menu;
    // AppKit runs on its own main thread. Only fixed commands cross the pipe.
    const string Script="""
        ObjC.import('AppKit')
        const app = $.NSApplication.sharedApplication
        const item = $.NSStatusBar.systemStatusBar.statusItemWithLength(-1)
        item.button.title = '✉'
        ObjC.registerSubclass({name:'DispatchActions',methods:{
          'chosen:': {types:['void',['id']],implementation:function(sender){
            $.NSFileHandle.fileHandleWithStandardOutput.writeData($(String(sender.tag)+'\n').dataUsingEncoding($.NSUTF8StringEncoding))
          }}
        }})
        const target = $.DispatchActions.alloc.init
        const menu = $.NSMenu.alloc.initWithTitle('Dispatch')
        ;['Open Dispatch','Review next','Quit Dispatch'].forEach((label,i)=>{
          const command=$.NSMenuItem.alloc.initWithTitleActionKeyEquivalent(label,'chosen:','')
          command.target=target
          command.tag=i
          menu.addItem(command)
        })
        item.menu=menu
        app.run
        """;
    public void Start(Action<bool> open,Action quit)
    {
        menu=new Process{StartInfo=new ProcessStartInfo("/usr/bin/osascript"){
            UseShellExecute=false, RedirectStandardOutput=true, ArgumentList={"-l","JavaScript","-e",Script}}};
        menu.OutputDataReceived+=(_,e)=>{
            if(e.Data=="2") quit();
            else if(e.Data is "0" or "1") open(e.Data=="1");
        };
        menu.Start();
        menu.BeginOutputReadLine();
    }
    public void Review()=>Process.Start(new ProcessStartInfo("/usr/bin/osascript"){
        ArgumentList={"-e","display notification \"A conversation needs review.\" with title \"Dispatch\""}})?.Dispose();
    public void Dispose(){if(menu is {HasExited:false})menu.Kill(); menu?.Dispose();}
}
