using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;

public class Wallpaper {
    public override string ToString() { return title ?? id ?? ""; }
    public string effect;
    public string id, title, project, photo, poster, atlas, accent, motion, lockPhoto;
    [ScriptIgnore]
    public string DisplayTitle { get { return title; } }
    [ScriptIgnore]
    public BitmapSource Frame;
}
public class Catalog { public string engine, effect="Outline", speed="Standard", theme="Graphite", libraryAccent="Mint", layout="Studio"; public bool hover=true; public Wallpaper[] items; }

public class Reveal : ShaderEffect {
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(Reveal), 0);
    public static readonly DependencyProperty MapProperty = RegisterPixelShaderSamplerProperty("Map", typeof(Reveal), 1);
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register("Progress", typeof(double), typeof(Reveal),
        new UIPropertyMetadata(-.03, PixelShaderConstantCallback(0)));
    public Reveal(Brush map) {
        PixelShader = new PixelShader { UriSource = new Uri(Path.Combine(Program.Root,"reveal.ps")) };
        SetValue(MapProperty,map);
        UpdateShaderValue(InputProperty); UpdateShaderValue(MapProperty); UpdateShaderValue(ProgressProperty);
    }
}

public class Carousel : FrameworkElement {
    readonly Wallpaper[] items;
    readonly Action<int> click;
    readonly List<KeyValuePair<int,Geometry>> hit=new List<KeyValuePair<int,Geometry>>();
    HashSet<Wallpaper> visibleFrames=new HashSet<Wallpaper>();
    double position, start, target;
    readonly Stopwatch motion = Stopwatch.StartNew();
    MediaPlayer player;
    DrawingBrush videoBrush;
    readonly DispatcherTimer blendTimer=new DispatcherTimer();
    int previewIndex=-1;
    readonly DispatcherTimer hoverTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(110)};
    public int Selected {get;private set;}
    public Carousel(Wallpaper[] list, int initial, Action<int> action) {
        items=list; click=action; Selected=initial; position=start=target=initial;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
        hoverTimer.Tick+=delegate {hoverTimer.Stop(); OpenPreview();};
        blendTimer.Tick+=delegate {UpdateBlend();};
        Loaded+=delegate {StartPreview(Selected);};
        Unloaded+=delegate {StopPreview();};
        MouseMove+=delegate(object sender, MouseEventArgs e) {
            Point p=e.GetPosition(this);
            for(int i=hit.Count-1;i>=0;i--) if(hit[i].Value.FillContains(p)) {StartPreview(hit[i].Key);return;}
            StartPreview(Selected);
        };
        MouseLeave+=delegate {if(IsLoaded)StartPreview(Selected);};
        MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
            Point p=e.GetPosition(this);
            for(int i=hit.Count-1;i>=0;i--) if(hit[i].Value.FillContains(p)) {click(hit[i].Key); e.Handled=true; break;}
        };
    }
    void StopPreview() {
        hoverTimer.Stop();
        blendTimer.Stop();
        previewIndex=-1;
        if(videoBrush!=null)videoBrush.Opacity=0;
        videoBrush=null;
        var old=player; player=null;
        if(old!=null)old.Close();
    }
    void UpdateBlend() {
        blendTimer.Stop();
        if(player==null || videoBrush==null)return;
        double elapsed=player.Position.TotalMilliseconds;
        double remaining=player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan.TotalMilliseconds-elapsed : double.PositiveInfinity;
        // MediaOpened precedes the first presented frame. Keep the poster under the decoder during startup and loop seeks.
        double t=Math.Max(0,Math.Min(1,Math.Min((elapsed-130)/230,(remaining-90)/230)));
        videoBrush.Opacity=Math.Max(.001,t*t*(3-2*t));
        double wait=t==1 && !double.IsInfinity(remaining) ? Math.Max(16,remaining-320) : 16;
        blendTimer.Interval=TimeSpan.FromMilliseconds(wait);
        blendTimer.Start();
    }
    void StartPreview(int index) {
        if(index==previewIndex)return;
        StopPreview();
        previewIndex=index;
        InvalidateVisual();
        if(!Program.HoverEnabled || !SystemParameters.ClientAreaAnimation || !File.Exists(items[index].motion))return;
        hoverTimer.Start();
    }
    void OpenPreview() {
        int index=previewIndex;
        if(index<0 || !IsLoaded)return;
        var next=new MediaPlayer {IsMuted=true,ScrubbingEnabled=true};
        player=next;
        next.MediaOpened+=delegate {
            if(player!=next)return;
            var drawing=new VideoDrawing {Player=next,Rect=new Rect(0,0,next.NaturalVideoWidth,next.NaturalVideoHeight)};
            videoBrush=new DrawingBrush(drawing){Stretch=Stretch.UniformToFill,Opacity=.001};
            InvalidateVisual();
            UpdateBlend();
        };
        next.MediaEnded+=delegate {if(player==next){if(videoBrush!=null)videoBrush.Opacity=.001;next.Position=TimeSpan.Zero;next.Play();UpdateBlend();}};
        next.MediaFailed+=delegate {if(player==next){StopPreview();previewIndex=index;InvalidateVisual();}};
        next.Open(new Uri(items[index].motion)); next.Play();
    }
    public void Select(int index) {
        if(index==Selected)return;
        int delta=(index-Selected+items.Length)%items.Length;
        if(delta>items.Length/2)delta-=items.Length;
        start=position; target+=delta; Selected=index; StartPreview(index); motion.Restart(); InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc) {
        double t=SystemParameters.ClientAreaAnimation ? Math.Min(1,motion.Elapsed.TotalMilliseconds/220) : 1;
        position=start+(target-start)*(1-Math.Pow(1-t,3));
        double w=ActualWidth,h=ActualHeight;
        int center=(int)Math.Round(position);
        hit.Clear();
        var slots=Enumerable.Range(center-2,5)
            .GroupBy(n=>(n%items.Length+items.Length)%items.Length)
            .Select(group=>group.OrderBy(n=>Math.Abs(n-position)).First());
        var drawn=new HashSet<Wallpaper>();
        foreach(int slot in slots.OrderByDescending(n=>Math.Abs(n-position))) {
            double offset=slot-position, dist=Math.Abs(offset);
            if(dist>=1.75)continue;
            int i=(slot%items.Length+items.Length)%items.Length;
            double a=Math.Max(0,1-dist), width=w*(.205+.16*a),height=h*(.19+.17*a);
            double x=w*(.5+.245*offset)-width/2, top=(h-height)/2, slant=.15*height;
            var poly=new StreamGeometry();
            using(var path=poly.Open()) {
                path.BeginFigure(new Point(x+slant,top),true,true);
                path.PolyLineTo(new[]{new Point(x+width+slant,top),new Point(x+width-slant,top+height),new Point(x-slant,top+height)},true,false);
            }
            poly.Freeze(); hit.Add(new KeyValuePair<int,Geometry>(i,poly));
            dc.PushOpacity(Math.Max(0,1-dist*.32)*Math.Min(1,(1.75-dist)*2));
            dc.PushClip(poly);
            var bounds=new Rect(x-slant,top,width+slant*2,height);
            var item=items[i];
            drawn.Add(item);
            if(item.Frame==null) {
                var source=PresentationSource.FromVisual(this);
                double scale=source==null ? 1 : source.CompositionTarget.TransformToDevice.M11;
                int pixels=Math.Min(1920,Math.Max(1024,(int)(w*.5*scale)));
                item.Frame=Program.Preview(item,pixels);
            }
            Brush poster=item.Frame!=null ? (Brush)new ImageBrush(item.Frame){Stretch=Stretch.UniformToFill}
                : new SolidColorBrush(Color.FromRgb(55,42,61));
            dc.DrawRectangle(poster,null,bounds);
            if(i==previewIndex && videoBrush!=null)dc.DrawRectangle(videoBrush,null,bounds);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(88*(1-a)),10,9,16)),null,bounds);
            dc.Pop();
            dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb((byte)(85+150*a),255,250,252)),1+a),poly);
            dc.Pop();
        }
        foreach(var item in visibleFrames)
            if(!drawn.Contains(item))item.Frame=null;
        visibleFrames=drawn;
        if(t<1) { CompositionTarget.Rendering-=NextFrame; CompositionTarget.Rendering+=NextFrame; }
    }
    void NextFrame(object sender,EventArgs e){CompositionTarget.Rendering-=NextFrame;InvalidateVisual();}
}

class Surface : Window {
    readonly Grid content=new Grid();
    public readonly Screen Display;
    public readonly int Monitor;
    public Surface(Screen screen,int monitor, Wallpaper previous,bool menu) {
        Display=screen; Monitor=monitor; Title="Wallpaper Engine Picker";
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize; ShowInTaskbar=false;
        AllowsTransparency=true; Background=Brushes.Transparent; Topmost=true; ShowActivated=menu;
        if(previous!=null) content.Background=new ImageBrush(previous.Frame){Stretch=Stretch.UniformToFill};
        Content=content;
        SourceInitialized+=delegate {
            var b=screen.Bounds;
            Program.SetWindowPos(new WindowInteropHelper(this).Handle,new IntPtr(-1),b.Left,b.Top,b.Width,b.Height,menu?0x40u:0x50u);
        };
    }
    public void ShowMenu(Carousel cards, TextBlock caption, Action manage) {
        content.Children.Add(new Border {Background=new SolidColorBrush(Color.FromArgb(48,12,10,17))});
        content.Children.Add(cards);
        var shortcuts=new StackPanel { Orientation=Orientation.Horizontal };
        LibraryWindow.ApplyTheme(this);
        caption.TextTrimming=TextTrimming.CharacterEllipsis;
        caption.VerticalAlignment=VerticalAlignment.Center;
        shortcuts.Children.Add(caption);
        var library=new Button { Content="Manage library (F2)", Margin=new Thickness(12,0,0,0), Padding=new Thickness(8,2,8,2) };
        library.Click+=delegate {manage();};
        shortcuts.Children.Add(library);
        var label=new Border { Background=new SolidColorBrush(Color.FromArgb(196,23,21,28)),
            CornerRadius=new CornerRadius(12),Padding=new Thickness(16,7,16,8),HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Top, Child=shortcuts };
        content.Children.Add(label);
        SizeChanged+=delegate {caption.MaxWidth=Math.Max(48,ActualWidth*.85-185);label.Margin=new Thickness(0,ActualHeight*.70,0,0);};
    }
    static Viewbox TransitionView(Image art) {
        // Match the centered ImageBrush crop. WPF otherwise anchors an oversized Viewbox at the top left.
        return new Viewbox {Stretch=Stretch.UniformToFill,Child=art,ClipToBounds=true,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    }
    public void Animate(Wallpaper next,BitmapSource map,double duration,string effect) {
        content.Children.Clear();
        if(next.Frame==null) {
            content.Background=null;
            return;
        }
        var fx=map==null ? null : new Reveal(new ImageBrush(map){Stretch=Stretch.Fill});
        // Apply the shader in the frame's own pixel coordinates before cropping for the display.
        var art=new Image {Source=next.Frame,Width=next.Frame.PixelWidth,Height=next.Frame.PixelHeight,Stretch=Stretch.Fill,Effect=fx};
        content.ClipToBounds=true; content.Children.Add(TransitionView(art));
        if (effect=="Crossfade") {
            art.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(duration)));
            return;
        }
        if (effect=="Wipe") {
            var rectangle=new RectangleGeometry();
            art.Clip=rectangle;
            rectangle.BeginAnimation(RectangleGeometry.RectProperty,new RectAnimation(new Rect(0,0,0,art.Height),new Rect(0,0,art.Width,art.Height),TimeSpan.FromMilliseconds(duration)) {EasingFunction=new CubicEase {EasingMode=EasingMode.EaseInOut}});
            return;
        }
        fx.BeginAnimation(Reveal.ProgressProperty,new DoubleAnimation(-.035,1.04,TimeSpan.FromMilliseconds(duration)));
    }
}

class Program {
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    internal static readonly JavaScriptSerializer Json=new JavaScriptSerializer { MaxJsonLength=32*1024*1024 };
    static Catalog catalog;
    internal static bool HoverEnabled {get {return catalog.hover;}}
    static bool applying;
    static readonly List<Surface> surfaces=new List<Surface>();
    static readonly List<Process> requests=new List<Process>();
    static readonly string[] widgets={"sakura-dock","sakura-komorebi/main/dist"};
    internal static BitmapSource Load(string path,int width=0) {
        var bitmap=new BitmapImage();
        bitmap.BeginInit(); bitmap.CacheOption=BitmapCacheOption.OnLoad; bitmap.DecodePixelWidth=width;
        bitmap.UriSource=new Uri(path); bitmap.EndInit(); bitmap.Freeze(); return bitmap;
    }
    internal static BitmapSource Preview(Wallpaper item,int width,bool preferArtwork=false) {
        var paths=preferArtwork?new[]{item.photo,item.poster}:new[]{item.poster,item.photo};
        foreach(var path in paths.Distinct()) {
            if(!File.Exists(path))continue;
            try { return Load(path,width); }
            catch(IOException) {} catch(NotSupportedException) {} catch(System.IO.FileFormatException) {}
        }
        return null;
    }
    static BitmapSource TransitionMap(Wallpaper item,string effect) {
        if(effect=="Crossfade" || effect=="Wipe" || item.Frame==null)return null;
        if(effect!="Pixel spread" && File.Exists(item.atlas)) {
            var map=Preview(new Wallpaper {poster=item.atlas},0);
            // A missing or corrupt poster can leave us with a differently cropped fallback image.
            // Skip the trace instead of stretching a silhouette across unrelated pixels.
            if(map!=null && Math.Abs((double)map.PixelHeight*item.Frame.PixelWidth/map.PixelWidth-item.Frame.PixelHeight)<=1)
                return map;
        }
        return DefaultMap();
    }
    static BitmapSource DefaultMap() {
        // Small pixel cells spread out from random seeds, just like the prepared landscape maps.
        const int width=192,height=108;
        var random=new Random(793);
        var x=Enumerable.Range(0,45).Select(i=>random.Next(width)).ToArray();
        var y=Enumerable.Range(0,45).Select(i=>random.Next(height)).ToArray();
        var distances=new double[width*height];
        for(int row=0;row<height;row++)for(int col=0;col<width;col++) {
            int closest=int.MaxValue;
            for(int seed=0;seed<x.Length;seed++) {
                int dx=col-x[seed],dy=row-y[seed];
                closest=Math.Min(closest,dx*dx+dy*dy);
            }
            distances[row*width+col]=Math.Sqrt(closest)+random.NextDouble()*2;
        }
        double max=distances.Max();
        var pixels=new byte[width*height*3];
        for(int i=0;i<distances.Length;i++)pixels[i*3]=(byte)(6+243*distances[i]/max);
        return BitmapSource.Create(width,height,96,96,PixelFormats.Rgb24,null,pixels,width*3);
    }
    static IDictionary<string,object> Dict(object o) {return (IDictionary<string,object>)o;}
    internal static Dictionary<int,string> Current(string engine) {
        var result=new Dictionary<int,string>();
        if(!Library.IsEngine(engine))return result;
        var path=Path.Combine(Path.GetDirectoryName(engine),"config.json");
        if(!File.Exists(path))return result;
        var doc=Dict(Json.DeserializeObject(File.ReadAllText(path)));
        foreach(var profile in doc.OrderByDescending(p=>string.Equals(p.Key,Environment.UserName,StringComparison.OrdinalIgnoreCase))
            .Select(p=>p.Value).OfType<IDictionary<string,object>>()) {
            if(!profile.ContainsKey("general"))continue;
            var general=Dict(profile["general"]); if(!general.ContainsKey("wallpaperconfig"))continue;
            var cfg=Dict(general["wallpaperconfig"]); if(!cfg.ContainsKey("selectedwallpapers"))continue;
            foreach(var pair in Dict(cfg["selectedwallpapers"])) {
                int n; if(!pair.Key.StartsWith("Monitor") || !int.TryParse(pair.Key.Substring(7),out n))continue;
                var selection=pair.Value as IDictionary<string,object>;
                object file;
                if(selection!=null && selection.TryGetValue("file",out file) && !string.IsNullOrWhiteSpace(file as string))
                    result[n]=Path.GetDirectoryName(Path.GetFullPath((string)file));
            }
            if(result.Count>0)break;
        }
        return result;
    }
    static bool Matches(string directory,Wallpaper item) {
        return string.Equals(directory,Path.GetDirectoryName(Path.GetFullPath(item.project)),StringComparison.OrdinalIgnoreCase);
    }
    static void After(int ms,Action action) {
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=delegate {timer.Stop(); action();}; timer.Start();
    }
    static void Palette(Wallpaper item) {
        string accent=item.accent;
        if(string.IsNullOrEmpty(accent)) {
            var image=item.Frame??Preview(item,64);
            if(image==null)return;
            var small=new TransformedBitmap(image,new ScaleTransform(16.0/image.PixelWidth,16.0/image.PixelHeight));
            var colors=new FormatConvertedBitmap(small,PixelFormats.Bgr32,null,0);
            var pixels=new byte[colors.PixelHeight*colors.PixelWidth*4];
            colors.CopyPixels(pixels,colors.PixelWidth*4,0);
            int r=0,g=0,b=0;
            for(int i=0;i<pixels.Length;i+=4){b+=pixels[i];g+=pixels[i+1];r+=pixels[i+2];}
            int count=pixels.Length/4;
            accent=string.Format("#{0:X2}{1:X2}{2:X2}",(r/count+255)/2,(g/count+255)/2,(b/count+255)/2);
        }
        foreach(string pack in widgets) foreach(string host in new[]{".glzr/zebar",".glzr/komorebi-trial/widgets"}) {
            string asset=pack=="sakura-dock" ? "native/wallpaper-accent.json" : "wallpaper-accent.json";
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),host,pack,asset);
            if(!Directory.Exists(Path.GetDirectoryName(path)))continue;
            string tmp=path+".new";
            File.WriteAllText(tmp,Json.Serialize(accent));
            if(File.Exists(path))File.Replace(tmp,path,null); else File.Move(tmp,path);
        }
    }
    static void Choose(int index) {
        if(applying)return;
        var item=catalog.items[index];
        if(!File.Exists(item.project))throw new FileNotFoundException("This Workshop wallpaper is no longer installed.",item.project);
        if(!Library.EngineRunning())
            throw new InvalidOperationException("Start Wallpaper Engine, then reopen the picker.");
        var effect = item.effect ?? catalog.effect;
        item.Frame=Preview(item,1920,true);
        var map=TransitionMap(item,effect);
        applying=true;
        double duration=SystemParameters.ClientAreaAnimation ? (catalog.speed=="Quick" ? 800 : catalog.speed=="Slow" ? 2000 : 1350) : 100;
        foreach(var view in surfaces) {
            if(!view.IsVisible)view.Show();
            view.Animate(item,map,duration,effect);
            requests.Add(Process.Start(new ProcessStartInfo(catalog.engine,"-control openWallpaper -file \""+item.project+"\" -monitor "+view.Monitor)
                {UseShellExecute=false,CreateNoWindow=true}));
        }
        var clock=Stopwatch.StartNew();
        Action check=null;
        check=delegate {
            if(requests.Any(p=>p.HasExited && p.ExitCode!=0))throw new IOException("Wallpaper Engine could not switch displays.");
            bool replaced=false;
            if(requests.All(p=>p.HasExited)) {
                try {
                    var active=Current(catalog.engine);
                    replaced=surfaces.All(v=>active.ContainsKey(v.Monitor) && Matches(active[v.Monitor],item));
                } catch(IOException) {} catch(ArgumentException) {}
            }
            if(!replaced) {
                if(clock.ElapsedMilliseconds>10000)throw new IOException("Wallpaper Engine did not confirm the selected wallpaper on every connected display.");
                After(200,check);return;
            }
            foreach(var request in requests)request.Dispose();
            requests.Clear();
            Palette(item);
            int remaining=Math.Max(1,(int)duration+180-(int)clock.ElapsedMilliseconds);
            After(remaining,delegate {
                foreach(var view in surfaces)view.BeginAnimation(Window.OpacityProperty,new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(210)));
                After(230,()=>Application.Current.Shutdown());
            });
        };
        After(120,check);
    }

    [STAThread] static void Main(string[] args) {
        bool owner;
        bool libraryRequested=false;
        using(var mutex=new Mutex(true,"Local\\SakuraWallpaperPicker"+Root.ToUpperInvariant().GetHashCode(),out owner)) {
            if(!owner)return;
            try {
                SetProcessDpiAwarenessContext(new IntPtr(-4));
                if(args.Length==2 && args[0]=="--shortcut") {
                    try { LibraryWindow.Shortcut(args[1]); }
                    catch { Environment.ExitCode=1; }
                    return;
                }
                catalog=Library.Load();
                if(args.Contains("--sync")) {string directory; if(Current(catalog.engine).TryGetValue(0,out directory)) {
                    var item=catalog.items.FirstOrDefault(i=>Matches(directory,i));if(item!=null)Palette(item);
                }return;}
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException+=delegate(object sender,DispatcherUnhandledExceptionEventArgs e) {
                    e.Handled=true; foreach(var view in surfaces)view.Hide(); Report(e.Exception);app.Shutdown(1);
                };
                if(args.Contains("--library") || catalog.items.Length==0 || !Library.IsEngine(catalog.engine)) {
                    var library=new LibraryWindow(catalog);
                    library.ShowDialog();
                    if(!library.OpenPicker)return;
                }
                var current=Current(catalog.engine);
                var screens=Screen.AllScreens.OrderByDescending(s=>s.Primary).ThenBy(s=>s.DeviceName).ToArray();
                var active=Screen.FromPoint(System.Windows.Forms.Cursor.Position);
                Surface menu=null;int selected=0;
                for(int i=0;i<screens.Length;i++) {
                    string id;current.TryGetValue(i,out id);
                    var old=catalog.items.FirstOrDefault(item=>Matches(id,item));
                    if(old!=null && old.Frame==null)old.Frame=Preview(old,1920);
                    bool show=screens[i].DeviceName==active.DeviceName;
                    var view=new Surface(screens[i],i,old,show);surfaces.Add(view);
                    if(show){menu=view;selected=Math.Max(0,Array.IndexOf(catalog.items,old));}
                }
                var caption=new TextBlock {Foreground=Brushes.White, FontFamily=new FontFamily("Segoe UI"),FontSize=15};
                Carousel cards=null;
                Action<int> select=i=>{cards.Select((i+catalog.items.Length)%catalog.items.Length);
                    caption.Text=catalog.items[cards.Selected].title+"    ·    ← →    Enter    Esc";};
                cards=new Carousel(catalog.items,selected,i=>{if(i==cards.Selected)Choose(i);else select(i);});
                Action manage=()=>{if(!applying){libraryRequested=true;app.Shutdown();}};
                select(selected); menu.ShowMenu(cards,caption,manage);
                menu.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                    if(applying)return;
                    switch(e.Key){
                        case Key.Escape:app.Shutdown();break;
                        case Key.F2:manage();break;
                        case Key.Left:select(cards.Selected-1);break;
                        case Key.Right:select(cards.Selected+1);break;
                        case Key.Enter:case Key.Space:if (Keyboard.FocusedElement is Button) return;Choose(cards.Selected);break;
                        default:return;
                    } e.Handled=true;
                };
                menu.MouseWheel+=delegate(object s,MouseWheelEventArgs e){if(!applying)select(cards.Selected+(e.Delta<0?1:-1));};
                menu.Deactivated+=delegate{if(!applying)app.Shutdown();};
                menu.Show();menu.Activate();SetForegroundWindow(new WindowInteropHelper(menu).Handle);menu.Focus();
                app.Run();
            } catch(Exception error){Report(error);}
        }
        if(libraryRequested)Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location,"--library");
    }
    static void Report(Exception error) {
        File.WriteAllText(Path.Combine(Root,"last-error.txt"),DateTime.Now+" "+error);
        MessageBox.Show(error.Message,"Wallpaper Engine Picker",MessageBoxButton.OK,MessageBoxImage.Warning);
    }
}
