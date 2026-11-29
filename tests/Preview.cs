using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class Preview
{
    private static T Part<T>(Window window,string name) where T:class {return (T)window.FindName(name);}
    private static void WaitUntil(Func<bool> done)
    {
        var until=DateTime.UtcNow.AddSeconds(60);
        while(!done()){
            if(DateTime.UtcNow>until)throw new Exception("UI operation timed out");
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(15);
        }
    }
    [STAThread]
    public static int Main()
    {
        try
        {
            Metrics.AutoLaunch=false;
            new Application(); SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var ui=new Xopt();
            var type=typeof(Xopt);
            const BindingFlags access=BindingFlags.Instance|BindingFlags.NonPublic;
            Window shell=(Window)type.GetField("window",access).GetValue(ui);
            if(Part<UniformGrid>(shell,"Categories").Children.Count!=6)throw new Exception("Categories");
            if(!Part<Button>(shell,"Clean").IsEnabled||!Part<Button>(shell,"Scan").IsEnabled||!Part<StackPanel>(shell,"TunePage").IsEnabled)
                throw new Exception("Startup controls must be available");
            type.GetMethod("UpdateMetrics",access).Invoke(ui,null);
            Part<Button>(shell,"Scan").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WaitUntil(()=>Part<TextBlock>(shell,"FootStatus").Text.StartsWith("Scan complete"));
            if(!Part<Button>(shell,"Clean").IsEnabled)throw new Exception("Cleanup not ready");
            var visual=(FrameworkElement)shell.Content;
            visual.Measure(new Size(1100,758));visual.Arrange(new Rect(0,0,1100,758));visual.UpdateLayout();
            var image=new RenderTargetBitmap(1100,758,96,96,PixelFormats.Pbgra32);image.Render(visual);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using(var f=File.Create("dashboard.png"))png.Save(f);
            Part<Button>(shell,"ServiceNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WaitUntil(()=>Part<StackPanel>(shell,"ServiceList").Children.Count>0);
            Part<Button>(shell,"ReportNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if(Part<StackPanel>(shell,"RestoreControls").Children.Count==0||Part<StackPanel>(shell,"ReportPage").Visibility!=Visibility.Visible)throw new Exception("Restore controls missing");
            var en=new Xopt();
            Window englishShell=(Window)type.GetField("window",access).GetValue(en);
            Part<Button>(englishShell,"TuneNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if(Part<TextBlock>(englishShell,"PageTitle").Text!="Optimization"||Part<StackPanel>(englishShell,"TunePage").Children.Count<5)throw new Exception("English optimization view missing");
            Part<Button>(englishShell,"ServiceNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WaitUntil(()=>Part<StackPanel>(englishShell,"ServiceList").Children.Count>0);
            var translated=ServiceTools.Read();
            if(translated.Length==0||Array.Exists(translated,x=>x.Description.IndexOf("Oprirea",StringComparison.Ordinal)>=0))throw new Exception("English service labels missing");
            File.WriteAllText("preview-result.txt","PASS. Scan, Restore Point page, English optimization and "+translated.Length+" localized Windows services.");
            return 0;
        }catch(Exception ex){File.WriteAllText("preview-result.txt",ex.ToString());return 1;}
    }
}
