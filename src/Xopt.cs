using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;
using ShapePath = System.Windows.Shapes.Path;

internal sealed partial class Xopt
{
    private readonly Window window;
    private readonly bool admin;
    private readonly Dictionary<string,CheckBox> picks = new Dictionary<string,CheckBox>();
    private readonly Dictionary<string,TextBlock> amounts = new Dictionary<string,TextBlock>();
    private readonly Dictionary<string,Result> inventory = new Dictionary<string,Result>();
    private readonly List<TextBlock> values = new List<TextBlock>();
    private readonly DispatcherTimer timer = new DispatcherTimer();
    private bool busy, serviceBusy;
    private string page = "home";
    private readonly List<Action> statusReaders=new List<Action>();
    private readonly List<Action> utilityReaders=new List<Action>();
    private static readonly string[] Names = {"User temp", "Windows temp", "NVIDIA and DirectX", "Browser cache", "Recycle Bin", "Disk Cleanup"};
    private static readonly string[] Details = {"Older temporary files", "System temporary files", "Graphics and shader caches", "Rebuildable local resources", "Permanently empty", "Built-in Windows categories"};
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly string[] Symbols = {"M2,5 L8,5 10,7 22,7 22,20 2,20 Z", "M3,4 L11,3 11,11 3,11 Z M14,3 L22,2 22,11 14,11 Z M3,14 L11,14 11,21 3,20 Z M14,14 L22,14 22,22 14,21 Z", "M5,5 H19 V19 H5 Z M9,9 H15 V15 H9 Z M8,2 V5 M15,2 V5 M8,19 V22 M15,19 V22 M2,8 H5 M2,15 H5 M19,8 H22 M19,15 H22", "M3,5 H21 V20 H3 Z M3,10 H21 M6,7.5 H7 M9,7.5 H10", "M3,6 H21 M8,6 V3 H16 V6 M6,8 L7,21 H17 L18,8 M10,10 V17 M14,10 V17", "M4,5 H20 L22,17 V20 H2 V17 Z M3,16 H21 M16,18 H19"};
    private static Brush ColorOf(string color)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(color);
        b.Freeze();
        return b;
    }
    private static readonly Brush Ink = ColorOf("#EDF2EA"), Subtle = ColorOf("#AAB6AE"), Mint = ColorOf("#ED247C");
    private T Get<T>(string name) where T: FrameworkElement { return (T)window.FindName(name); }
    private static TextBlock Label(string text, double size, Brush color)
    {
        return new TextBlock {Text=text, FontSize=size, Foreground=color, VerticalAlignment=VerticalAlignment.Center};
    }
    private static ShapePath Icon(string data, Brush brush, double size)
    {
        return new ShapePath {Data=Geometry.Parse(data), Stroke=brush, StrokeThickness=1.35, StrokeLineJoin=PenLineJoin.Round,
            Width=size, Height=size, Stretch=Stretch.Uniform, VerticalAlignment=VerticalAlignment.Center};
    }
    private static StackPanel IconLabel(string data,string word,Brush color)
    {
        var p = new StackPanel {Orientation=Orientation.Horizontal};
        p.Children.Add(Icon(data,color,16));
        var label=Label(word,14,color);
        label.Margin=new Thickness(10,0,0,0); p.Children.Add(label);
        return p;
    }
    private static string Size(long bytes)
    {
        if(bytes < 1024) return bytes.ToString(English)+" B";
        double value=bytes; string[] units={"B","KiB","MiB","GiB","TiB"}; int i=0;
        while(value>=1024 && i<units.Length-1){value/=1024; i++;}
        return value.ToString("0.#",English)+" "+units[i];
    }
    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture=English;
        CultureInfo.DefaultThreadCurrentUICulture=English;
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
        try
        {
            if(Engine.HandleDiskHelper(args))return;
            var app=new Application();
            var shell=new Xopt();
            app.Run(shell.window);
        }
        catch(Exception error){MessageBox.Show(error.GetBaseException().Message,"Xopt",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
    internal Xopt()
    {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml"))
            window=(Window)XamlReader.Load(stream);
        window.Activated+=delegate{foreach(var read in statusReaders)read();};
        window.Width=Math.Min(window.Width,SystemParameters.WorkArea.Width);
        window.Height=Math.Min(window.Height,SystemParameters.WorkArea.Height);
        using(var identity=WindowsIdentity.GetCurrent())
            admin=new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        DrawArt();
        BuildMetrics();
        BuildTuning();
        BuildRestoreControls();
        Get<Button>("TuneNav").Click+=delegate{Navigate("tune");};
        BuildCategories();
        Get<CheckBox>("Recent").Click+=delegate{
            Engine.IncludeRecentTemp=Get<CheckBox>("Recent").IsChecked==true;
            RunJob(false);
        };
        Get<Button>("Clean").Content=IconLabel("M13,1 L3,13 H10 L8,23 21,9 H14 Z","Clean now",ColorOf("#160610"));
        Get<Button>("Clean").Click+=delegate{RunJob(true);};
        Get<Button>("Scan").Click+=delegate{RunJob(false);};
        Get<Button>("HomeNav").Click+=delegate{Navigate("home");};
        Get<Button>("ServiceNav").Click+=delegate{Navigate("services");};
        Get<Button>("ReportNav").Click+=delegate{Navigate("report");};
        Get<Button>("Elevate").Visibility=admin?Visibility.Collapsed:Visibility.Visible;
        Get<Button>("Elevate").Click+=delegate{Relaunch();};
        window.Closing+=(s,e)=>{if(busy || serviceBusy){e.Cancel=true;Status("Wait for the current operation to finish.");}};
        window.Closed+=delegate{timer.Stop();};
        timer.Interval=TimeSpan.FromSeconds(2);
        timer.Tick+=delegate{
            if(window.WindowState==WindowState.Minimized)return;
            if(page=="home")UpdateMetrics();
            if(page=="tune")foreach(var update in utilityReaders)update();
        };
        Navigate("home");
        UpdateTotal();
        RefreshDisk();
        window.Loaded+=async delegate{
            UpdateMetrics();timer.Start();
            if(admin)await CreateRestorePoint();
        };
        Get<Button>("ReconnectSensors").Click+=async delegate{
            var button=Get<Button>("ReconnectSensors");
            button.IsEnabled=false;
            try{
                string status=await Task.Run(()=>Metrics.Reconnect());
                Get<TextBlock>("SensorInfo").Text=SensorText(status);
                UpdateMetrics();
            }finally{button.IsEnabled=true;}
        };
    }
    private void DrawArt()
    {
        Canvas c=Get<Canvas>("HeroArt");
        for(int x=0;x<210;x+=12)for(int y=2;y<148;y+=12){
            var dot=new Ellipse{Width=1.3,Height=1.3,Fill=ColorOf("#77344F")};
            Canvas.SetLeft(dot,x);Canvas.SetTop(dot,y);c.Children.Add(dot);
        }
        string[] top={"#4D152F","#792045","#AD2965","#F24391"};
        for(int n=0;n<4;n++){
            int y=59-13*n;
            var layer=new Canvas();
            Canvas.SetTop(layer,y);
            foreach(string[] face in new[]{new[]{"M23,40 L104,0 187,39 105,81 Z",top[n]},new[]{"M23,40 L105,81 105,88 23,48 Z",n==3?"#B92164":"#47182D"},new[]{"M105,81 L187,39 187,47 105,88 Z", n==3?"#97214C":"#351222"}}){
                layer.Children.Add(new ShapePath{Data=Geometry.Parse(face[0]),Fill=ColorOf(face[1]),Stroke=ColorOf("#230D17"),StrokeThickness=1.3});
            }
            if(n==3){
                layer.Children.Add(new ShapePath{Data=Geometry.Parse("M47,40 L104,12 161,39 105,68 Z M66,40 L104,21 142,39 105,59 Z M84,40 L104,30 124,39 105,50 Z"),Stroke=ColorOf("#9B2155"),StrokeThickness=1.1});
            }
            c.Children.Add(layer);
        }
    }
    private void BuildMetrics()
    {
        foreach(string name in new[]{"Usage","Frequency","Temperature","CPU voltage"}){
            var box=new StackPanel{Margin=new Thickness(14,0,2,0)};
            box.Children.Add(Label(name,12,Subtle)); var v=Label("—",23,Ink);
            v.FontFamily=new FontFamily("Bahnschrift, Segoe UI");v.Margin=new Thickness(0,3,0,0);
            values.Add(v);box.Children.Add(v);Get<UniformGrid>("Gauges").Children.Add(box);
        }
    }
    private void UpdateMetrics()
    {
        var sample=Metrics.Read();
        Get<TextBlock>("ProcessorName").Text=sample.CpuName;
        string sensorNote=SensorText(sample.SensorNote);
        Get<TextBlock>("SensorInfo").Text=sensorNote;
        Get<TextBlock>("SensorInfo").Visibility=Get<TextBlock>("SensorInfo").Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("ReconnectSensors").Visibility=sample.Temperature=="—"||sample.Voltage=="—"?Visibility.Visible:Visibility.Collapsed;
        string[] data={sample.Load,sample.Frequency,sample.Temperature,sample.Voltage};
        for(int i=0;i<data.Length;i++){
            values[i].Text=data[i];
            values[i].ToolTip=i>=2?sensorNote:i==1?"Average clock reported by Windows.":"CPU usage over the sampling interval.";
            if(i>=2)((StackPanel)values[i].Parent).ToolTip=sensorNote;
        }
    }
    private static string SensorText(string text)
    {
        switch(text){
            case "HWiNFO: stale":return "HWiNFO · Sensor readings are stale.";
            case "HWiNFO: starting":return "HWiNFO · Starting sensors.";
            case "HWiNFO: format":return "HWiNFO · Shared memory format was not recognized.";
            case "HWiNFO: no sensors":return "HWiNFO · Sharing is active. No compatible CPU sensors were published.";
            case "HWiNFO: access denied":return "HWiNFO · Sensor access was denied.";
            case "HWiNFO: not found":return "HWiNFO · Installation not found in Program Files.";
            case "HWiNFO: sharing unavailable":return "HWiNFO is running, but Shared Memory Support is off or has expired. Enable it in HWiNFO Settings.";
            default:return text.StartsWith("HWiNFO",StringComparison.Ordinal)?text:"HWiNFO · Looking for sensors.";
        }
    }
    private void BuildCategories()
    {
        for(int i=0;i<Engine.Keys.Length;i++){
            string key=Engine.Keys[i];
            var row=new DockPanel{LastChildFill=true,Margin=new Thickness(10,8,10,8)};
            var pic=Icon(Symbols[i],ColorOf("#B7C9BC"),18);pic.Margin=new Thickness(0,0,10,0);row.Children.Add(pic);
            var check=new CheckBox{VerticalAlignment=VerticalAlignment.Center,IsChecked=true,Cursor=System.Windows.Input.Cursors.Hand};
            System.Windows.Automation.AutomationProperties.SetName(check,Names[i]);
            DockPanel.SetDock(check,Dock.Right);
            row.Children.Add(check);picks.Add(key,check);
            try{check.IsChecked=!Object.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Xopt\Selection",key,1),0);}catch(System.Security.SecurityException){}
            var title=Label(Names[i],14,Ink);title.FontWeight=FontWeights.SemiBold;
            var box=new StackPanel();box.Children.Add(title);
            var amount=Label(Details[i],11,Subtle);box.Children.Add(amount); amounts[key]=amount;
            row.Children.Add(box);
            row.ToolTip=Details[i];
            int idx=i;
            row.MouseLeftButtonUp+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){
                if(!e.Handled && !busy && !check.IsMouseOver)check.IsChecked=check.IsChecked!=true;
            };
            check.Click+=delegate{SavePick(key,check);};
            check.Checked+=delegate{UpdateTotal();};check.Unchecked+=delegate{UpdateTotal();};
            row.MouseLeftButtonUp+=delegate{if(!check.IsMouseOver)SavePick(Engine.Keys[idx],check);};
            Get<UniformGrid>("Categories").Children.Add(row);
        }
    }
    private static void SavePick(string key,CheckBox check)
    {
        try{Registry.SetValue(@"HKEY_CURRENT_USER\Software\Xopt\Selection",key,check.IsChecked==true?1:0,RegistryValueKind.DWord);}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
    }
    private string[] Selected(){return Engine.Keys.Where(k=>picks.ContainsKey(k)&&picks[k].IsChecked==true).ToArray();}
    private void UpdateTotal()
    {
        var selected=Selected();
        Get<TextBlock>("SelectionCount").Text=selected.Length+" of "+Engine.Keys.Length+" selected";
        long bytes=selected.Where(k=>inventory.ContainsKey(k)).Sum(k=>inventory[k].Bytes);
        Get<TextBlock>("HeroValue").Text=inventory.Count==0?"—":Size(bytes);
        var notes=new List<string>();
        if(selected.Contains("disk"))notes.Add("Disk Cleanup is calculated separately.");
        if(selected.Contains("bin"))notes.Add("The Recycle Bin is emptied permanently.");
        if(notes.Count==0)notes.Add("Estimate for selected categories.");
        Get<TextBlock>("HeroNote").Text=String.Join(" ",notes);
        Get<Button>("Clean").IsEnabled=!busy && selected.Length>0;
    }
    private void RefreshDisk()
    {
        try{
            var d=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            Get<TextBlock>("DiskLabel").Text="System drive  "+d.Name.TrimEnd('\\');
            Get<TextBlock>("DiskFree").Text=Size(d.AvailableFreeSpace)+" available";
            Get<ProgressBar>("DiskBar").Value=100*(1-(double)d.TotalFreeSpace/d.TotalSize);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    private void SetBusy(bool on)
    {
        busy=on;
        foreach(string name in new[]{"Categories","Scan","Recent","Elevate","ServiceList"})Get<FrameworkElement>(name).IsEnabled=!on;
        UpdateTotal();
    }
    private void Status(string s){Get<TextBlock>("FootStatus").Text=s;}
    private void Navigate(string dest)
    {
        page=dest;
        bool tuning=dest=="tune";
        Get<StackPanel>("TunePage").Visibility=tuning?Visibility.Visible:Visibility.Collapsed;
        Get<Button>("TuneNav").Background=tuning?ColorOf("#341020"):Brushes.Transparent;
        Get<Button>("TuneNav").Content=IconLabel("M2,17 L8,11 12,15 22,4 M15,4 H22 V11","Optimization",tuning?Mint:Subtle);
        if(tuning){Get<TextBlock>("PageTitle").Text="Optimization";foreach(var read in statusReaders)read();}
        string[] pages={"home","services","report"}, navs={"HomeNav","ServiceNav","ReportNav"}, areas={"HomePage","ServicesPage","ReportPage"}, names={"Maintenance","Services","Restore Point"};
        string[] marks={"M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z","M2,6 H10 M15,6 H22 M11,3 H15 V9 H11 Z M2,17 H5 M10,17 H22 M6,14 H10 V20 H6 Z","M5,2 H19 V22 H5 Z M8,7 H16 M8,11 H16 M8,15 H13"};
        for(int i=0;i<pages.Length;i++){
            bool here=dest==pages[i];Button b=Get<Button>(navs[i]);b.Background=here?ColorOf("#341020"):Brushes.Transparent;
            b.Content=IconLabel(marks[i],names[i],here?Mint:Subtle);
            Get<StackPanel>(areas[i]).Visibility=here?Visibility.Visible:Visibility.Collapsed;
            if(here)Get<TextBlock>("PageTitle").Text=names[i];
        }
        Get<TextBlock>("PageMeta").Text=admin?"Administrator mode":"Local session";
        Get<ScrollViewer>("Scroll").ScrollToTop();
        if(dest=="services" && !serviceBusy&&!busy)LoadServices();
    }
    private static Result Perform(string key,bool clean)
    {
        try{return Engine.Run(key,clean);}
        catch(Exception e){return new Result{Skipped=1,Note=e.GetBaseException().Message};}
    }
    private async void RunJob(bool clean)
    {
        if(busy || serviceBusy)return;
        string[] keys=clean?Selected():Engine.Keys;
        if(keys.Length==0)return;
        if(clean&&keys.Contains("disk")&&MessageBox.Show(window,
            "All Disk Cleanup categories are selected. Depending on Windows, this can remove Recycle Bin content, previous Windows installations and rollback files. Continue?",
            "Xopt · Disk Cleanup",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        SetBusy(true);
        try{
            var rows=new List<string>(); long bytes=0,skipped=0;
            foreach(string key in keys){
                int i=Array.IndexOf(Engine.Keys,key);
                Status((clean?"Cleaning":"Scanning")+" · "+Names[i]);
                Result r=await Task.Run(()=>Perform(key,clean));
                bytes+=r.Bytes;skipped+=r.Skipped;
                if(!clean)DisplayAmount(key,i,r);
                rows.Add(Names[i]+"   ·   "+(key=="disk"?"Windows":Size(r.Bytes))+
                    (r.Skipped>0?"   ·   skipped: "+r.Skipped:"")+(String.IsNullOrWhiteSpace(r.Note)?"":"   ·   "+r.Note));
            }
            AddReport(clean?"Cleanup":"Scan",rows);
            if(skipped>0)Get<Expander>("Activity").IsExpanded=true;
            if(clean){
                Status("Checking remaining space…");
                foreach(string key in keys){Result r=await Task.Run(()=>Perform(key,false));DisplayAmount(key,Array.IndexOf(Engine.Keys,key),r);}
            }
            RefreshDisk();
            Status((clean?"Cleanup complete":"Scan complete")+" · "+Size(bytes)+(clean?" processed":" found")+
                (skipped>0?" · "+skipped+" skipped":""));
        }catch(Exception e){Status(e.GetBaseException().Message);}
        finally{SetBusy(false);}
    }
    private void DisplayAmount(string key,int i,Result r)
    {
        inventory[key]=r;
        string detail=(key=="temp"||key=="windows") && Engine.IncludeRecentTemp?"Temporary files":Details[i];
        if(key=="disk")detail="All Windows categories";
        amounts[key].Text=detail+"  ·  "+(key=="disk"?"Windows":Size(r.Bytes));
        amounts[key].ToolTip=r.Note;
    }
    private void AddReport(string title,IEnumerable<string> rows)
    {
        var list=Get<StackPanel>("Reports");
        var body=new StackPanel();var heading=Label(title+"  ·  "+DateTime.Now.ToString("HH:mm:ss"),16,Ink);
        heading.FontWeight=FontWeights.SemiBold;body.Children.Add(heading);
        foreach(string line in rows){var t=Label(line,13,Subtle);t.Margin=new Thickness(0,7,0,0);body.Children.Add(t);}
        list.Children.Insert(0,Card(body));
        if(list.Children.Count>35)list.Children.RemoveAt(list.Children.Count-1);
    }
    private Border Card(UIElement body)
    {
        return new Border{Child=body,Style=(Style)window.Resources["Card"],Padding=new Thickness(16),Margin=new Thickness(0,0,0,8)};
    }
    private void Relaunch()
    {
        if(busy||serviceBusy)return;
        try{
            Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location){UseShellExecute=true,Verb="runas"});
            window.Close();
        }catch(System.ComponentModel.Win32Exception e){Status(e.NativeErrorCode==1223?"Restart canceled.":e.Message);}
    }
    private async void LoadServices()
    {
        if(serviceBusy)return;
        serviceBusy=true;
        try{
            ServiceItem[] items=await Task.Run(()=>ServiceTools.Read());
            var list=Get<StackPanel>("ServiceList");list.Children.Clear();
            foreach(var item in items){
                var row=new DockPanel();var button=new Button{Content=item.CanStop?"Stop":"Start",IsEnabled=item.CanStop||item.CanStart,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,0,0)};
                DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
                var current=item;button.Click+=delegate{ChangeService(current);};
                var info=new StackPanel();var title=Label(item.Name,16,Ink);
                title.FontWeight=FontWeights.SemiBold;info.Children.Add(title);
                var desc=Label(item.Description,13,Subtle);desc.Margin=new Thickness(0,4,0,0);info.Children.Add(desc);
                var badges=new WrapPanel{Margin=new Thickness(0,7,0,0)};
                string startup=item.Startup=="Disabled"?"Disabled":item.Startup=="Manual"?"Manual":
                    item.Startup=="Delayed"?"Automatic, delayed":item.Startup=="Automatic"?"Automatic":"Unknown";
                foreach(string value in new[]{"Startup: "+startup,"Now: "+item.Status}){
                    var badge=new Border{Background=ColorOf("#282328"),CornerRadius=new CornerRadius(5),Padding=new Thickness(8,4,8,4),Margin=new Thickness(0,0,7,0),Child=Label(value,12,Ink)};
                    badges.Children.Add(badge);
                }
                info.Children.Add(badges);
                row.Children.Add(info);list.Children.Add(Card(row));
            }
            if(items.Length==0)list.Children.Add(Label("Windows reported no optional services from this list.",14,Subtle));
        }catch(Exception e){Status(e.GetBaseException().Message);}
        finally{serviceBusy=false;}
    }
    private async void ChangeService(ServiceItem item)
    {
        if(busy||serviceBusy)return;
        serviceBusy=true;SetBusy(true);Status("Updating service "+item.Name+"…");
        try{
            string result=await Task.Run(()=>ServiceTools.SetRunning(item.Key,item.CanStart));
            Status(result);AddReport(item.Name,new[]{result});
        }catch(Exception e){Status(e.GetBaseException().Message);}
        finally{serviceBusy=false;SetBusy(false);LoadServices();}
    }
}
