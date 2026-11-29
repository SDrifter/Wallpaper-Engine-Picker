using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;

partial class LibraryWindow {
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);

    static readonly string[] AccentNames = {"Mint","Sky","Lavender","Rose","Amber","Peach"};
    static readonly string[] AccentColors = {"#A7DCCE","#9ECDF6","#CFBAF4","#F4B2CD","#EACB80","#F7BB96"};
    static readonly string[] DarkSelections = {"#334C48","#304859","#49405A","#573D4B","#4E4733","#564336"};
    static readonly string[] LightSelections = {"#C8E3D8","#D0E5F6","#E4D9F4","#F3D9E2","#F2E4BE","#F9DFCC"};

    void UpdateAppearance() {
        if (!Themed) return;
        bool light = catalog.theme == "Paper";
        bool glass = catalog.theme == "Translucent";
        var palette = light ? new[] {"#222827","#E5E9E6","#ADB7B0","#C8E3D8","#8CCCB6","#D9E4DF","#FAFBF9"}
                            : new[] {"#F0F1F1","#303335","#535859","#334C48","#A7DCCE","#343B3B",glass ? "#D0232729" : "#242729"};
        int accentIndex = Math.Max(0, Array.IndexOf(AccentNames,catalog.libraryAccent));
        palette[4] = AccentColors[accentIndex];
        palette[3] = (light ? LightSelections : DarkSelections)[accentIndex];
        var keys = new[] {"Text","Control","Line","Selected","Accent","Hover","Panel"};
        var converter = new System.Windows.Media.BrushConverter();
        for (int i=0;i<keys.Length;i++) Resources[keys[i]] = converter.ConvertFromString(palette[i]);
        SetResourceReference(ForegroundProperty,"Text");
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) {
            int dark = light ? 0 : 1, backdrop = glass ? 3 : 1;
            DwmSetWindowAttribute(hwnd,20,ref dark,4);
            glass = DwmSetWindowAttribute(hwnd,38,ref backdrop,4) == 0 && glass;
            var margins = new Margins { Left = glass ? -1 : 0 };
            glass = DwmExtendFrameIntoClientArea(hwnd,ref margins) == 0 && glass;
            var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
            if (source != null) source.CompositionTarget.BackgroundColor = glass ? System.Windows.Media.Colors.Transparent :
                (light ? System.Windows.Media.Colors.White : System.Windows.Media.Colors.Black);
        }
        Background = glass && hwnd != IntPtr.Zero ? System.Windows.Media.Brushes.Transparent :
            (System.Windows.Media.Brush)converter.ConvertFromString(light ? "#EDEFEA" : "#191C1D");
    }
    string originalShortcut, pendingShortcut;
    bool recording;
    Button recordKey;

    internal static string Shortcut(string value) {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"Wallpaper Engine Picker Shortcut.lnk");
        string exe = Path.Combine(Program.Root,"PickerShortcut.exe");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        try {
            dynamic link = shell.CreateShortcut(path);
            try {
                if (value == null) return File.Exists(path) ? (string)link.Description : "";
                int code = 0;
                if (value.Length > 0) {
                    var chord = (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(value);
                    code = ((int)chord.Modifiers << 8) | KeyInterop.VirtualKeyFromKey(chord.Key);
                }
                using (var process = Process.Start(new ProcessStartInfo(exe,code.ToString()) {UseShellExecute=false, CreateNoWindow=true})) {
                    // An existing listener acknowledges and exits. A new listener stays alive.
                    if (process.WaitForExit(750) && process.ExitCode != 0)
                        throw new IOException("That keyboard shortcut could not be registered.");
                }
                if (code == 0) File.Delete(path);
                else {
                    link.TargetPath=exe;
                    link.WorkingDirectory=Program.Root;
                    link.Arguments=code.ToString();
                    link.Description=value;
                    link.Save();
                }
                return value;
            } finally { Marshal.FinalReleaseComObject(link); }
        } finally { Marshal.FinalReleaseComObject(shell); }
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

    void RecordShortcut(object sender, KeyEventArgs e) {
        if (!recording) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) { StopRecording(); return; }
        e.Handled = true;
        if (key == Key.Escape) { StopRecording(); return; }
        var mods = Keyboard.Modifiers;
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 || mods.HasFlag(ModifierKeys.Windows)) return;
        if (!(key >= Key.A && key <= Key.Z || key >= Key.D0 && key <= Key.D9 || key >= Key.F1 && key <= Key.F12)) return;
        string letter = key >= Key.D0 && key <= Key.D9 ? (key - Key.D0).ToString() : key.ToString();
        string chord = (mods.HasFlag(ModifierKeys.Control) ? "CTRL+" : "") + (mods.HasFlag(ModifierKeys.Alt) ? "ALT+" : "")
                     + (mods.HasFlag(ModifierKeys.Shift) ? "SHIFT+" : "") + letter;
        if (!string.Equals(chord, originalShortcut, StringComparison.OrdinalIgnoreCase)) {
            if (!RegisterHotKey(IntPtr.Zero, 0x534B, (uint)mods, (uint)KeyInterop.VirtualKeyFromKey(key))) {
                status.Text = "That shortcut is already in use. Press another combination.";
                return;
            }
            UnregisterHotKey(IntPtr.Zero, 0x534B);
        }
        pendingShortcut = chord;
        status.Text = "";
        StopRecording();
    }

    void StopRecording() {
        recording = false;
        recordKey.Content = string.IsNullOrEmpty(pendingShortcut) ? "Set shortcut" : pendingShortcut;
    }

    FrameworkElement SettingsPanel() {
        FrameworkElement panel;
        using (var stream = typeof(LibraryWindow).Assembly.GetManifestResourceStream("Settings.xaml"))
            panel = (FrameworkElement)XamlReader.Load(stream);
        var style = (ComboBox)panel.FindName("StyleChoice");
        var theme = (ComboBox)panel.FindName("ThemeChoice");
        theme.ItemsSource = new[] {"Graphite","Paper","Translucent"};
        theme.SelectedItem = catalog.theme;
        if (theme.SelectedIndex < 0) theme.SelectedIndex = 0;
        theme.SelectionChanged += delegate { catalog.theme = (string)theme.SelectedItem; UpdateAppearance(); };
        theme.IsEnabled = Themed;
        var accents = (ComboBox)panel.FindName("AccentChoice");
        accents.ItemsSource = AccentNames;
        accents.SelectedIndex = Math.Max(0,Array.IndexOf(AccentNames,catalog.libraryAccent));
        accents.IsEnabled = Themed;
        accents.SelectionChanged += delegate { catalog.libraryAccent = (string)accents.SelectedItem; UpdateAppearance(); };
        var layouts = (ComboBox)panel.FindName("LayoutChoice");
        layouts.ItemsSource = new[] {"Studio","Panorama","Compact"};
        layouts.SelectedItem = catalog.layout;
        if (layouts.SelectedIndex < 0) layouts.SelectedIndex = 0;
        layouts.SelectionChanged += delegate { catalog.layout = (string)layouts.SelectedItem; ArrangeLibrary(); };
        var speed = (ComboBox)panel.FindName("SpeedChoice");
        var hover = (CheckBox)panel.FindName("HoverChoice");
        var scope = (ComboBox)panel.FindName("ScopeChoice");
        var modes = new[] {"Outline", "Pixel spread", "Crossfade", "Wipe"};
        Wallpaper target = null;
        bool updating = false;
        Action refresh = delegate {
            updating = true;
            target = scope.SelectedItem as Wallpaper;
            style.ItemsSource = target == null ? modes : new[] {"Use collection setting"}.Concat(modes).ToArray();
            style.SelectedItem = target == null ? catalog.effect : target.effect;
            if (style.SelectedIndex < 0) style.SelectedIndex = 0;
            updating = false;
        };
        scope.Items.Add("Entire collection");
        scope.SelectionChanged += delegate { refresh(); };
        scope.DropDownOpened += delegate {
            var previous = scope.SelectedItem;
            scope.Items.Clear();
            scope.Items.Add("Entire collection");
            foreach (var item in selected) scope.Items.Add(item);
            scope.SelectedItem = previous != null && scope.Items.Contains(previous) ? previous : scope.Items[0];
        };
        scope.SelectedIndex = 0;
        style.SelectionChanged += delegate {
            if (updating || style.SelectedIndex < 0) return;
            if (target == null) catalog.effect = (string)style.SelectedItem;
            else target.effect = style.SelectedIndex == 0 ? null : (string)style.SelectedItem;
        };
        speed.ItemsSource = new[] {"Quick", "Standard", "Slow"};
        speed.SelectedItem = catalog.speed;
        if (speed.SelectedIndex < 0) speed.SelectedIndex = 1;
        speed.SelectionChanged += delegate { catalog.speed = (string)speed.SelectedItem; };
        hover.IsChecked = catalog.hover;
        hover.Checked += delegate { catalog.hover = true; };
        hover.Unchecked += delegate { catalog.hover = false; };
        originalShortcut = pendingShortcut = Shortcut(null);
        recordKey = (Button)panel.FindName("RecordKey");
        StopRecording();
        recordKey.Click += delegate { recordKey.Focus(); recording = true; recordKey.Content = "Press a shortcut…"; };
        recordKey.LostKeyboardFocus += delegate { StopRecording(); };
        PreviewKeyDown += RecordShortcut;
        ((Button)panel.FindName("ClearKey")).Click += delegate { pendingShortcut = ""; StopRecording(); };
        return panel;
    }
}
