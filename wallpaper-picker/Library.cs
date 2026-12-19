using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;

static class Library {
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    static string CatalogPath { get { return Path.Combine(Program.Root, "catalog.json"); } }

    internal static Catalog Load() {
        if (!File.Exists(CatalogPath)) return new Catalog { items = new Wallpaper[0] };
        var catalog = Program.Json.Deserialize<Catalog>(File.ReadAllText(CatalogPath));
        if (catalog == null || catalog.items == null || catalog.items.Any(item => item == null || string.IsNullOrWhiteSpace(item.project)))
            throw new InvalidDataException("Your wallpaper catalog could not be read. You can restore catalog.json from catalog.json.bak in the picker folder.");
        if (catalog.effect == "Automatic") catalog.effect = "Outline";
        foreach (var item in catalog.items)
            if (item.effect == "Automatic") item.effect = "Outline";
        return catalog;
    }

    internal static void Save(Catalog catalog) {
        var pending = CatalogPath + ".new";
        File.WriteAllText(pending, Program.Json.Serialize(catalog));
        if (File.Exists(CatalogPath)) File.Replace(pending, CatalogPath, CatalogPath + ".bak");
        else File.Move(pending, CatalogPath);
    }

    internal static bool NeedsArtwork(Wallpaper item) {
        return NeedsArtworkIn(Program.Root, item);
    }

    static bool NeedsArtworkIn(string root, Wallpaper item) {
        if (!File.Exists(item.project)) return false;
        if (!File.Exists(item.atlas) || !File.Exists(item.photo) || !File.Exists(item.poster)
                || (item.motion != null && !File.Exists(item.motion))) return true;
        // Leave manually prepared artwork alone. Only upgrade maps in our import folders.
        foreach (var legacy in new[] { "imports-v1", "imports-v2", "imports-v3" })
            if (item.atlas.StartsWith(Path.Combine(root, legacy) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)) return true;
        if (!item.atlas.StartsWith(Path.Combine(root, "imports-v4") + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)) return false;
        // The best frame can change during a rescan, so the map and poster must move together.
        var poster = Path.Combine(Path.GetDirectoryName(item.atlas), "outline-frame-v4.jpg");
        return !Paths.Equals(Path.GetFileName(item.atlas), "outline-v4.png")
            || !Paths.Equals(item.poster, poster) || !Paths.Equals(item.photo, poster);
    }

    internal static void PrepareArtwork(string engine, Wallpaper item) {
        // Cached frames can be rescanned offline. Only allow live capture when the engine is running.
        if (!IsEngine(engine) || !EngineRunning()) engine = "";
        var python = Path.Combine(Program.Root, @"offline-runtime\python.exe");
        if (!File.Exists(python)) python = Path.Combine(Program.Root, @"import-runtime\Scripts\python.exe");
        var worker = Path.Combine(Program.Root, "import_art.py");
        if (!File.Exists(python) || !File.Exists(worker))
            throw new FileNotFoundException("Run Wallpaper Engine Picker Setup to install the wallpaper import tools.");
        string args = "-I " + string.Join(" ", new[] {worker, engine, item.project}.Select(path => "\"" + path + "\""));
        var start = new ProcessStartInfo(python,args) { UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardOutput=true, RedirectStandardError=true };
        using (var process = Process.Start(start)) {
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new IOException(errors.Result.Trim());
            var files = Program.Json.Deserialize<Dictionary<string,string>>(output);
            if (!File.Exists(files["poster"]) || !File.Exists(files["atlas"]))
                throw new IOException("The wallpaper preview was not saved. Try saving again.");
            item.photo = item.poster = item.lockPhoto = files["poster"];
            item.atlas = files["atlas"];
            item.motion = files["motion"];
            item.Frame = null;
        }
    }

    static IEnumerable<string> SteamLibraries() {
        string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        steam = Path.GetFullPath(steam);
        yield return steam;
        var index = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(index)) yield break;
        foreach (Match match in Regex.Matches(File.ReadAllText(index), @"(?m)^\s*""(?:path|\d+)""\s*""([^""\r\n]+)""")) {
            string path = match.Groups[1].Value.Replace(@"\\", @"\");
            if (Directory.Exists(path)) yield return Path.GetFullPath(path);
        }
    }

    internal static bool IsEngine(string path) {
        return File.Exists(path) && (Paths.Equals(Path.GetFileName(path), "wallpaper64.exe")
            || Paths.Equals(Path.GetFileName(path), "wallpaper32.exe"));
    }

    internal static bool EngineRunning() {
        return new[] {"wallpaper64", "wallpaper32"}.Any(name => {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            return processes.Length > 0;
        });
    }

    internal static string FindEngine() {
        foreach (var name in new[] {"wallpaper64", "wallpaper32"}) {
            foreach (var process in Process.GetProcessesByName(name)) {
                using (process) {
                    try {
                        var exe = process.MainModule.FileName;
                        if (IsEngine(exe)) return exe;
                    } catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }
                }
            }
        }
        return SteamLibraries().SelectMany(root => new[] {"wallpaper64.exe", "wallpaper32.exe"}
            .Select(name => Path.Combine(root, "steamapps", "common", "wallpaper_engine", name)))
            .FirstOrDefault(IsEngine);
    }

    internal static Wallpaper ReadProject(string path) {
        path = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(path);
        var metadata = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
        if (metadata == null || !Paths.Equals(Path.GetFileName(path), "project.json"))
            throw new ArgumentException("Select a Wallpaper Engine project.json file.");
        string title = Field(metadata, "title");
        string type = Field(metadata, "type");
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(Field(metadata, "file")))
            throw new ArgumentException("The project is missing its wallpaper type or file.");
        var poster = ProjectFile(folder, Field(metadata, "preview"));
        var motion = string.Equals(type, "video", StringComparison.OrdinalIgnoreCase)
            ? ProjectFile(folder, Field(metadata, "file")) : null;
        return new Wallpaper {
            project = path,
            id = Path.GetFileName(folder),
            title = string.IsNullOrWhiteSpace(title) ? Path.GetFileName(folder) : title,
            poster = poster,
            photo = poster,
            lockPhoto = poster,
            motion = motion
        };
    }

    static string Field(Dictionary<string, object> metadata, string key) {
        object value;
        return metadata.TryGetValue(key, out value) ? value as string : null;
    }

    static string ProjectFile(string folder, string file) {
        if (string.IsNullOrWhiteSpace(file)) return null;
        var path = Path.GetFullPath(Path.Combine(folder, file));
        return path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && File.Exists(path) ? path : null;
    }

    internal static IEnumerable<Wallpaper> Discover(string engine) {
        string basePath = Path.GetDirectoryName(engine);
        var roots = SteamLibraries().Select(p => Path.Combine(p, "steamapps", "workshop", "content", "431960"))
            .Concat(new[] {"myprojects", "defaultprojects", "backup"}.Select(p => Path.Combine(basePath, "projects", p)));
        var common = Directory.GetParent(basePath);
        if (common != null && common.Parent != null)
            roots = roots.Concat(new[] {Path.Combine(common.Parent.FullName, "workshop", "content", "431960")});
        foreach (string root in roots.Distinct(Paths).Where(Directory.Exists)) {
            string[] folders;
            try { folders = Directory.GetDirectories(root); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (string folder in folders) {
                var project = Path.Combine(folder, "project.json");
                if (!File.Exists(project)) continue;
                Wallpaper item;
                try { item = ReadProject(project); }
                catch (IOException) { continue; }
                catch (ArgumentException) { continue; }
                catch (InvalidOperationException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                yield return item;
            }
        }
    }
}

partial class LibraryWindow : Window {
    readonly Catalog catalog;
    readonly List<Wallpaper> installed = new List<Wallpaper>();
    readonly List<Wallpaper> selected;
    readonly TextBox search = new TextBox { Padding = new Thickness(13,7,13,7), Margin = new Thickness(0,3,0,8) };
    readonly ListBox available = new ListBox { DisplayMemberPath = "DisplayTitle" };
    readonly ListBox favorites = new ListBox { DisplayMemberPath = "DisplayTitle" };
    readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock count = new TextBlock();
    readonly TextBlock previewHint = new TextBlock { Text = "Select a wallpaper to preview", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid columns = new Grid();
    readonly Grid artwork = new Grid { Margin = new Thickness(0,0,0,12) };
    DockPanel collectionPanel;
    readonly Image preview = new Image { Stretch = Stretch.UniformToFill };
    internal static void ApplyTheme(Window window) {
        if (!Themed) return;
        using (var theme = typeof(LibraryWindow).Assembly.GetManifestResourceStream("LibraryTheme.xaml"))
            window.Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(theme));
    }

    static bool Themed { get { return !SystemParameters.HighContrast; } }
    internal bool OpenPicker { get; private set; }

    internal LibraryWindow(Catalog catalog) {
        this.catalog = catalog;
        Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) { e.Cancel = preparing; };
        selected = catalog.items.ToList();
        Title = "Wallpaper Engine Picker | Library";
        Width = 1024; Height = Math.Min(724, SystemParameters.WorkArea.Height); MinWidth = 720; MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Themed ? new SolidColorBrush(Color.FromRgb(27,24,29)) : SystemColors.WindowBrush;
        Foreground = Themed ? Brushes.WhiteSmoke : SystemColors.WindowTextBrush;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        ApplyTheme(this);
        UpdateAppearance();
        SourceInitialized += delegate { UpdateAppearance(); };
        if (Themed) {
            search.SetResourceReference(BackgroundProperty, "Control");
            search.SetResourceReference(ForegroundProperty, "Text");
            search.SetResourceReference(TextBox.CaretBrushProperty, "Text");
            search.SetResourceReference(BorderBrushProperty, "Line");
        }
        var page = new DockPanel { Margin = new Thickness(26,18,26,18) };
        Content = page;
        var header = new DockPanel { Margin = new Thickness(0,0,0,15) };
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header);
        var tools = new Button { Content = "Sources...", VerticalAlignment = VerticalAlignment.Center };
        var sources = new ContextMenu { PlacementTarget = tools, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddSource(sources,"Refresh installed wallpapers",Refresh);
        AddSource(sources,"Add current wallpaper",AddCurrent);
        AddSource(sources,"Browse for project...",BrowseProject);
        AddSource(sources,"Find Wallpaper Engine",BrowseEngine);
        tools.Click += delegate { sources.IsOpen = true; };
        DockPanel.SetDock(tools, Dock.Right);
        header.Children.Add(tools);
        header.Children.Add(new TextBlock { Text = "Wallpaper library", FontSize = 28, FontWeight = FontWeights.SemiBold });
        var footer = new DockPanel { Margin = new Thickness(0,14,0,0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        page.Children.Add(footer);
        var save = Row(Action("Save", () => Save(false)), Action("Save and open picker", () => Save(true), true));
        DockPanel.SetDock(save, Dock.Right);
        footer.Children.Add(save);
        var feedback = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        feedback.Children.Add(count);
        feedback.Children.Add(status);
        footer.Children.Add(feedback);

        columns.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        columns.RowDefinitions.Add(new RowDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        var tabs = new TabControl {Background=Brushes.Transparent, BorderThickness=new Thickness(0), Padding=new Thickness(0,8,0,0)};
        tabs.Items.Add(new TabItem {Header="Library", Content=columns, Padding=new Thickness(16,6,16,6)});
        var preferences = new TabItem {Header="Settings", Content=Card(SettingsPanel()), Padding=new Thickness(16,6,16,6)};
        tabs.Items.Add(preferences);
        tabs.SelectionChanged += delegate {
            tools.Visibility = count.Visibility = preferences.IsSelected ? Visibility.Collapsed : Visibility.Visible;
        };
        page.Children.Add(tabs);
        var left = Column("Installed wallpapers", available);
        var searchLabel = new Label { Content = "_Search", Target = search, Padding = new Thickness(0) };
        searchLabel.SetBinding(ForegroundProperty,new Binding("Foreground") { Source=this });
        DockAbove(left,searchLabel);
        DockAbove(left, search);
        var add = Action("Add to picker", AddSelected);
        add.IsEnabled = false;
        Bottom(left, Row(add));
        var installedPanel = Card(left);
        Grid.SetRow(installedPanel,1);
        columns.Children.Add(installedPanel);
        var right = Column("In your picker", favorites);
        collectionPanel = right;
        artwork.SizeChanged += delegate {
            artwork.Clip = new RectangleGeometry(new Rect(artwork.RenderSize),14,14);
        };
        if (Themed) artwork.Background = Brushes.Black;
        if (Themed) previewHint.Foreground = Brushes.White;
        artwork.Children.Add(previewHint);
        artwork.Children.Add(preview);

        var remove = Action("Remove from picker", RemoveSelected);
        remove.IsEnabled = false;
        Bottom(right, Row(remove));
        var collection = Card(right);
        Grid.SetColumn(collection,2);
        Grid.SetRow(collection,1);
        columns.Children.Add(collection);
        ArrangeLibrary();
        SizeChanged += delegate { SizePreview(); };
        search.TextChanged += delegate { ShowAvailable(); };
        available.SelectionChanged += delegate {
            add.IsEnabled = available.SelectedItem != null;
            if (add.IsEnabled) ShowPreview(available.SelectedItem as Wallpaper);
        };
        favorites.SelectionChanged += delegate {
            remove.IsEnabled = favorites.SelectedItem != null;
            if (remove.IsEnabled) ShowPreview(favorites.SelectedItem as Wallpaper);
        };
        available.MouseDoubleClick += delegate { AddSelected(); };
        PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
            if (!e.Handled && e.Key == System.Windows.Input.Key.Escape) { Close(); e.Handled = true; }
        };
        Refresh();
        ShowFavorites();
        if (selected.Count > 0) favorites.SelectedIndex = 0;
        else if (available.Items.Count > 0) available.SelectedIndex = 0;
    }

    void SizePreview() {
        artwork.Height = Math.Max(84,Math.Min(catalog.layout == "Panorama" ? 216 : 190,ActualHeight * .36 - 60));
    }
    void ArrangeLibrary() {
        if (collectionPanel == null) return;
        var parent = artwork.Parent as Panel;
        if (parent != null) parent.Children.Remove(artwork);
        if (catalog.layout == "Panorama") {
            Grid.SetColumnSpan(artwork,3);
            columns.Children.Add(artwork);
        } else if (catalog.layout != "Compact") DockAbove(collectionPanel,artwork);
        SizePreview();
    }
    static void AddSource(ContextMenu menu, string name, Action action) {
        var entry = new MenuItem { Header = name };
        entry.Click += delegate { action(); };
        menu.Items.Add(entry);
    }
    static WrapPanel Row(params UIElement[] controls) {
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var control in controls) row.Children.Add(control);
        return row;
    }

    static Border Card(UIElement content) {
        var panel = new Border { Child = content, Padding = new Thickness(16), CornerRadius = new CornerRadius(18), Background = SystemColors.WindowBrush };
        if (Themed) panel.SetResourceReference(Border.BackgroundProperty, "Panel");
        return panel;
    }

    static Button Action(string text, Action click, bool primary = false) {
        var button = new Button { Content = text, Margin = new Thickness(0,5,6,0) };
        if (primary && Themed) {
            button.SetResourceReference(BackgroundProperty,"Accent");
            button.SetResourceReference(BorderBrushProperty,"Accent");
            button.Foreground = Brushes.Black;
        }
        button.Click += delegate { click(); };
        return button;
    }

    DockPanel Column(string title, ListBox list) {
        var items = new Style(typeof(ListBoxItem), Themed ? (Style)FindResource("LibraryItem") : null);
        items.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty, new Binding("DisplayTitle")));
        if (Themed) {
            list.Background = Brushes.Transparent;
            list.BorderThickness = new Thickness(0);
            list.SetResourceReference(ForegroundProperty,"Text");
        }
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        list.ItemContainerStyle = items;
        var panel = new DockPanel();
        panel.Children.Add(list);
        DockAbove(panel, new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 17, Margin = new Thickness(0,0,0,10) });
        System.Windows.Automation.AutomationProperties.SetName(list, title);
        return panel;
    }

    static void DockAbove(DockPanel panel, UIElement child) {
        // Place new controls above the final, fill-sized list.
        DockPanel.SetDock(child, Dock.Top);
        panel.Children.Insert(panel.Children.Count - 1, child);
    }

    static void Bottom(DockPanel panel, UIElement child) {
        DockPanel.SetDock(child, Dock.Bottom);
        panel.Children.Insert(panel.Children.Count - 1, child);
    }

    void BrowseEngine() {
        var dialog = new OpenFileDialog { Title = "Locate Wallpaper Engine", Filter = "Wallpaper Engine|wallpaper64.exe;wallpaper32.exe" };
        if (dialog.ShowDialog(this) != true) return;
        if (!Library.IsEngine(dialog.FileName)) { status.Text = "Select wallpaper64.exe or wallpaper32.exe."; return; }
        catalog.engine = dialog.FileName;
        Refresh();
    }

    void BrowseProject() {
        var dialog = new OpenFileDialog { Title = "Choose a Wallpaper Engine project", Filter = "Wallpaper Engine project|project.json" };
        if (dialog.ShowDialog(this) != true) return;
        try { Add(Library.ReadProject(dialog.FileName)); }
        catch (Exception error) { status.Text = "Unable to read the project. " + error.Message; }
    }

    void Refresh() {
        try {
            if (!Library.IsEngine(catalog.engine)) catalog.engine = Library.FindEngine();
            installed.Clear();
            if (catalog.engine != null) installed.AddRange(Library.Discover(catalog.engine));
            ShowAvailable();
            status.Text = catalog.engine == null
                ? "Wallpaper Engine wasn't found. Open Sources and choose Find Wallpaper Engine."
                : installed.Count == 0 ? "Download a wallpaper in Wallpaper Engine, then refresh under Sources." : "";
            if (catalog.engine != null && selected.Any(Library.NeedsArtwork))
                status.Text = "Click Save to refresh previews and update older outlines.";
        } catch (Exception error) { status.Text = "Unable to read the library. " + error.Message; }
    }

    void ShowAvailable() {
        available.ItemsSource = installed.Where(w => !selected.Any(s => SameProject(s, w)))
            .Where(w => w.DisplayTitle.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(w => w.DisplayTitle, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    void ShowFavorites() {
        favorites.ItemsSource = selected.ToArray();
        count.Text = selected.Count == 1 ? "1 wallpaper in your picker" : selected.Count + " wallpapers in your picker";
    }
    void ShowPreview(Wallpaper item) {
        preview.Source = item == null ? null : Program.Preview(item, 720);
        previewHint.Text = item == null ? "Select a wallpaper to preview" : "No preview supplied";
        previewHint.Visibility = preview.Source == null ? Visibility.Visible : Visibility.Hidden;
    }

    internal static bool SameProject(Wallpaper first, Wallpaper second) {
        return string.Equals(Path.GetFullPath(first.project), Path.GetFullPath(second.project), StringComparison.OrdinalIgnoreCase);
    }

    void AddSelected() {
        var item = available.SelectedItem as Wallpaper;
        if (item != null) Add(item);
    }

    void AddCurrent() {
        try {
            var projects = Program.Current(catalog.engine).Values.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(folder => Path.Combine(folder, "project.json")).Where(File.Exists)
                .Select(Library.ReadProject).ToList();
            if (projects.Count == 0) {
                status.Text = "Apply a wallpaper in Wallpaper Engine first, then try again.";
                return;
            }
            foreach (var project in projects) Add(project);
        } catch (Exception error) { status.Text = "Unable to read the current wallpaper. " + error.Message; }
    }

    void Add(Wallpaper item) {
        if (selected.Any(w => SameProject(w, item))) return;
        selected.Add(item);
        ShowAvailable();
        ShowFavorites();
        favorites.SelectedItem = item;
        status.Text = "";
    }

    void RemoveSelected() {
        if (!selected.Remove(favorites.SelectedItem as Wallpaper)) return;
        ShowAvailable();
        ShowFavorites();
        if (selected.Count > 0) favorites.SelectedIndex = 0; else ShowPreview(null);
    }

    bool preparing;

    async void Save(bool open) {
        if (preparing) return;
        if (open && (selected.Count == 0 || !Library.IsEngine(catalog.engine))) {
            status.Text = "Choose Wallpaper Engine and add a wallpaper to open the picker.";
            return;
        }
        catalog.items = selected.ToArray();
        preparing = true;
        IsEnabled = false;
        try {
            foreach (var item in selected.Where(Library.NeedsArtwork)) {
                status.Text = "Preparing preview and outline for " + item.title + "…";
                await System.Threading.Tasks.Task.Run(() => Library.PrepareArtwork(catalog.engine,item));
            }
            bool changeShortcut = pendingShortcut != originalShortcut;
            if (changeShortcut) Shortcut(pendingShortcut);
            try { Library.Save(catalog); }
            catch { if (changeShortcut) Shortcut(originalShortcut); throw; }
        } catch (Exception error) {
            status.Text = error.Message;
            return;
        } finally {
            preparing = false;
            IsEnabled = true;
        }
        OpenPicker = open;
        Close();
    }
}
