using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A message-only listener sleeps in the Windows message loop until the shortcut is pressed.
class PickerShortcut : NativeWindow {
    const int ApplyMessage = 0x8001;
    static string Caption { get { return "WallpaperEnginePicker.Hotkey." + AppDomain.CurrentDomain.BaseDirectory.ToUpperInvariant(); } }
    int binding, code;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle, int id);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr handle,uint message,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);

    bool Bind(int next) {
        if(next == code)return true;
        int id = binding==1 ? 2 : 1;
        if(next!=0 && !RegisterHotKey(Handle,id,(uint)((next>>8)|0x4000),(uint)(next&255)))return false;
        if(binding!=0)UnregisterHotKey(Handle,binding);
        binding = next==0 ? 0 : id;
        code=next;
        return true;
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==ApplyMessage) {
            int next=m.WParam.ToInt32();
            bool ok=Bind(next);
            m.Result=ok ? new IntPtr(1) : IntPtr.Zero;
            if(ok && next==0)Application.ExitThread();
        } else if(m.Msg==0x0312) {
            var picker = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WallpaperEnginePicker.exe");
            Process.Start(File.Exists(picker) ? picker : Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SakuraWallpaperPicker.exe"));
        } else base.WndProc(ref m);
    }
    [STAThread] static int Main(string[] args) {
        int next;
        if(args.Length!=1 || !int.TryParse(args[0],out next) || next<0 || next>2047)return 2;
        var messageOnly=new IntPtr(-3);
        var existing=FindWindowEx(messageOnly,IntPtr.Zero,null,Caption);
        if(existing!=IntPtr.Zero) {
            IntPtr result;
            return SendMessageTimeout(existing,ApplyMessage,new IntPtr(next),IntPtr.Zero,2,3000,out result)!=IntPtr.Zero && result!=IntPtr.Zero ? 0 : 1;
        }
        if(next==0)return 0;
        var window=new PickerShortcut();
        window.CreateHandle(new CreateParams { Caption=Caption,Parent=messageOnly });
        try {
            if(!window.Bind(next))return 1;
            Application.Run();
        } finally { window.DestroyHandle(); }
        return 0;
    }
}
