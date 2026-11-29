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
    private void BuildTuning()
    {
        BuildRegistryTuning();
        BuildHardware();
        BuildLatencyChecklist();
        var network=new StackPanel();
        network.Children.Add(Label("Flush the DNS cache",17,Ink));
        network.Children.Add(Label("Clears cached DNS answers so Windows can resolve addresses again.",13,Subtle));
        var flush=new Button{Content="Flush now",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0)};
        flush.Click+=async delegate{
            if(busy||serviceBusy)return;
            SetBusy(true);flush.IsEnabled=false;
            string message;
            try{
                int exit=await Task.Run(()=>{
                    var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"ipconfig.exe"),"/flushdns"){
                        UseShellExecute=false,CreateNoWindow=true};
                    using(var process=Process.Start(info)){process.WaitForExit();return process.ExitCode;}
                });
                message=exit==0?"DNS cache cleared.":"Windows returned exit code "+exit+".";
            }catch(Exception ex){message=ex.Message;}
            finally{SetBusy(false);flush.IsEnabled=true;}
            Status(message);AddReport("Cache DNS",new[]{message});
        };
        network.Children.Add(flush);
        Get<StackPanel>("TunePage").Children.Add(Card(network));
    }
    private void BuildLatencyChecklist()
    {
        var panel=new StackPanel();
        panel.Children.Add(Label("Latency and FPS checks",17,Ink));
        foreach(string line in new[]{
            "Measure before and after in the same scene. Compare average FPS, 1% lows and frame times. Repeat after the shader cache has warmed up.",
            "GPU-bound: test NVIDIA Reflex or AMD Anti-Lag if supported, then compare capped and uncapped FPS.",
            "CPU-bound: check clocks, temperature, dual-channel memory and background CPU usage.",
            "After installing a driver or clearing graphics caches, initial runs may stutter while shaders rebuild."
        }){
            var item=Label(line,13,Subtle);item.Margin=new Thickness(0,6,0,0);panel.Children.Add(item);
        }
        Get<StackPanel>("TunePage").Children.Add(Card(panel));
    }
    private void BuildMmcss()
    {
        const string path=@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        const string name="SystemResponsiveness";
        var card=new StackPanel();
        card.Children.Add(Label(name+" · MMCSS",19,Ink));
        card.Children.Add(Label(@"HKLM\"+path,11,Subtle));
        var state=Label("",14,Mint);state.Margin=new Thickness(0,8,0,6);card.Children.Add(state);
        card.Children.Add(Label("20% is the usual baseline. Try 10% to test a smaller guarantee for low-priority work. Compare frame times after rebooting.",13,Subtle));
        Action refresh=delegate{
            try{
                using(var key=Registry.LocalMachine.OpenSubKey(path)){
                    object value=key==null?null:key.GetValue(name);
                    if(!(value is int)){state.Text=value==null?"Value absent":"Unexpected registry type";return;}
                    uint raw=unchecked((uint)(int)value);
                    uint effective=raw<10||raw>100?20:raw/10*10;
                    state.Text="Registry: "+raw+" · "+(effective==100?"MMCSS disabled":
                        "Guarantee under MMCSS rules: "+effective+"%");
                }
            }catch(Exception){state.Text="Registry read unavailable.";}
        };
        statusReaders.Add(refresh);refresh();
        var buttons=new WrapPanel{Margin=new Thickness(0,10,0,0)};
        if(!admin){
            var elevate=new Button{Content="Open Xopt as administrator"};
            elevate.Click+=delegate{Relaunch();};buttons.Children.Add(elevate);
        }else foreach(string choice in new[]{"10","20","restore"}){
            var button=new Button{Content=choice=="restore"?"Restore":"Apply "+choice+"%",Margin=new Thickness(0,0,6,0)};
            button.Click+=delegate{
                string result;
                try{result=ChangeRegistry(Registry.LocalMachine,new[]{"","",path,name,choice},choice=="restore");}
                catch(Exception error){result=error.Message;}
                refresh();Status(result);AddReport(name,new[]{result});
            };
            buttons.Children.Add(button);
        }
        card.Children.Add(buttons);Get<StackPanel>("TunePage").Children.Add(Card(card));
    }
    private void BuildRegistryTuning()
    {
        BuildMmcss();
        BuildForegroundScheduling();
        BuildPowerProfiles();
        BuildMachineToggle("HwSchMode",@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers","2",
            "Test Hardware-Accelerated GPU Scheduling on a supported GPU and driver. Restart and compare frame times in the same game.");
        BuildMachineToggle("PowerThrottlingOff",@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling","1",
            "Turns off system-wide Power Throttling. Test for latency-sensitive background work. Power use may increase.");
        BuildMachineToggle("Scheduling Category",@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games","High",
            "Tests High for threads explicitly registered with the MMCSS Games profile. May affect other work; it does not set whole-process priority.");
        string[][] tweaks={
            new[]{"Enable Game Mode","Enables Game Mode for the current user.",@"Software\Microsoft\GameBar","AutoGameModeEnabled","1"},
            new[]{"Disable Game Bar captures","This can stop recordings and screenshots through Game Bar.",@"Software\Microsoft\Windows\CurrentVersion\GameDVR","AppCaptureEnabled","0"},
        };
        var panel=Get<StackPanel>("TunePage");
        panel.Children.Add(Card(Label("Applies settings directly for your account. Some changes become visible after signing in again.",14,Subtle)));
        foreach(string[] tweak in tweaks){
            var box=new StackPanel();
            box.Children.Add(Label(tweak[0],17,Ink));
            box.Children.Add(Label(tweak[1],13,Subtle));
            var current=Label("",13,Mint);box.Children.Add(current);
            Action read=delegate{
                try{
                    using(var key=Registry.CurrentUser.OpenSubKey(tweak[2])){
                        object value=key==null?null:key.GetValue(tweak[3]);
                        bool applied=Convert.ToString(value,CultureInfo.InvariantCulture)==tweak[4];
                        string state=value==null?"Windows default":
                            ActualState(tweak[3],value);
                        current.Text=state+(value==null?"":" · "+value)+" · "+Advice(tweak[3],applied);
                    }
                }catch(Exception){current.Text="Status unavailable";}
            };
            statusReaders.Add(read);read();
            var path=Label(@"HKCU\"+tweak[2]+@"\"+tweak[3],11,Subtle);
            path.Margin=new Thickness(0,4,0,8);box.Children.Add(path);
            var buttons=new WrapPanel();
            foreach(bool restore in new[]{false,true}){
                bool undo=restore;
                var b=new Button{Content=restore?"Restore":"Apply",Margin=new Thickness(0,0,6,0)};
                b.Click+=delegate{
                    string message;
                    try{message=ChangeRegistry(Registry.CurrentUser,tweak,undo);}
                    catch(Exception ex){message="Could not update the setting. "+ex.Message;}
                    read();Status(message);AddReport(tweak[0],new[]{message});
                };
                buttons.Children.Add(b);
            }
            box.Children.Add(buttons);
            panel.Children.Add(Card(box));
        }
    }
    [System.Runtime.InteropServices.DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr root,out IntPtr scheme);
    [System.Runtime.InteropServices.DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr root,ref Guid scheme);
    [System.Runtime.InteropServices.DllImport("powrprof.dll")]
    private static extern uint PowerDuplicateScheme(IntPtr root,ref Guid source,ref IntPtr destination);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
    private static Guid ActiveScheme()
    {
        IntPtr data;
        uint error=PowerGetActiveScheme(IntPtr.Zero,out data);
        if(error!=0)throw new System.ComponentModel.Win32Exception((int)error);
        try{return (Guid)System.Runtime.InteropServices.Marshal.PtrToStructure(data,typeof(Guid));}
        finally{LocalFree(data);}
    }
    private void BuildPowerProfiles()
    {
        Guid balanced=new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        Guid performance=new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        Guid ultimateTemplate=new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");
        Guid ultimate=new Guid("ccee4ae4-3001-4bcf-9a5e-92139c4d4b22");
        var container=new StackPanel();
        container.Children.Add(Label("Power plan",17,Ink));
        container.Children.Add(Label("Balanced for everyday use. Use High performance for comparisons if that plan exists. It may increase power use.",13,Subtle));
        var state=Label("",13,Mint);container.Children.Add(state);
        Action refresh=delegate{
            try{
                Guid active=ActiveScheme();
                state.Text=active==balanced?"Active: Balanced":active==performance?
                    "Active: High performance":active==ultimate||active==ultimateTemplate?
                    "Active: Ultimate Performance":"Active plan: "+active;
            }catch(Exception error){state.Text=error.Message;}
        };
        statusReaders.Add(refresh);refresh();
        var buttons=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        foreach(Guid candidate in new[]{balanced,performance,ultimate,Guid.Empty}){
            Guid choice=candidate;
            var button=new Button{Content=choice==balanced?"Balanced":choice==performance?"High performance":choice==ultimate?"Ultimate Performance":"Restore",Margin=new Thickness(0,0,6,0)};
            button.Click+=delegate{
                try{
                    using(var backup=Registry.CurrentUser.CreateSubKey(@"Software\Xopt\PowerPlan")){
                        string saved=backup.GetValue("Previous") as string;
                        Guid plan=choice;
                        if(choice==Guid.Empty && !Guid.TryParse(saved,out plan)){Status("No saved power plan.");return;}
                        if(choice!=Guid.Empty && saved==null)backup.SetValue("Previous",ActiveScheme().ToString());
                        uint error=PowerSetActiveScheme(IntPtr.Zero,ref plan);
                        if(error!=0&&choice==ultimate){
                            plan=ultimateTemplate;
                            error=PowerSetActiveScheme(IntPtr.Zero,ref plan);
                            if(error!=0){
                                plan=ultimate;
                                IntPtr buffer=System.Runtime.InteropServices.Marshal.AllocHGlobal(16);
                                IntPtr requested=buffer;
                                try{
                                    System.Runtime.InteropServices.Marshal.StructureToPtr(plan,buffer,false);
                                    error=PowerDuplicateScheme(IntPtr.Zero,ref ultimateTemplate,ref requested);
                                    if(error==0)error=PowerSetActiveScheme(IntPtr.Zero,ref plan);
                                }finally{
                                    if(requested!=IntPtr.Zero&&requested!=buffer)LocalFree(requested);
                                    System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
                                }
                            }
                        }
                        if(error!=0)throw new System.ComponentModel.Win32Exception((int)error);
                        if(choice==Guid.Empty)backup.DeleteValue("Previous",false);
                        Status("Power plan updated.");
                    }
                }catch(Exception error){Status(error.Message);}
                refresh();
            };
            buttons.Children.Add(button);
        }
        container.Children.Add(buttons);Get<StackPanel>("TunePage").Children.Add(Card(container));
    }
    private void BuildMachineToggle(string name,string path,string desired,string description)
    {
        var body=new StackPanel();body.Children.Add(Label(name,17,Ink));
        body.Children.Add(Label(@"HKLM\"+path,11,Subtle));
        body.Children.Add(Label(description,13,Subtle));
        var state=Label("",13,Mint);body.Children.Add(state);
        Action refresh=delegate{
            try{
                using(var key=Registry.LocalMachine.OpenSubKey(path)){
                    object value=key==null?null:key.GetValue(name);
                    state.Text=value==null?"Value absent":"Configured value: "+value;
                }
            }catch(Exception){state.Text="Status unavailable";}
        };
        statusReaders.Add(refresh);refresh();
        var controls=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        if(!admin){
            var open=new Button{Content="Open Xopt as administrator"};
            open.Click+=delegate{Relaunch();};controls.Children.Add(open);
        }else foreach(bool restore in new[]{false,true}){
            bool undo=restore;
            var button=new Button{Content=undo?"Restore":"Apply "+desired,Margin=new Thickness(0,0,6,0)};
            button.Click+=delegate{
                string message;
                try{message=ChangeRegistry(Registry.LocalMachine,new[]{"","",path,name,desired},undo);}
                catch(Exception error){message=error.Message;}
                refresh();Status(message);AddReport(name,new[]{message});
            };
            controls.Children.Add(button);
        }
        body.Children.Add(controls);Get<StackPanel>("TunePage").Children.Add(Card(body));
    }
    private void BuildForegroundScheduling()
    {
        const string path=@"SYSTEM\CurrentControlSet\Control\PriorityControl";
        const string name="Win32PrioritySeparation";
        var body=new StackPanel();
        body.Children.Add(Label(name,19,Ink));
        body.Children.Add(Label(@"HKLM\"+path,11,Subtle));
        body.Children.Add(Label("Choose programs for interactive use or services when your main workload runs in the background. Compare results after restarting.",13,Subtle));
        var state=Label("",14,Mint);body.Children.Add(state);
        Action refresh=delegate{
            try{
                using(var key=Registry.LocalMachine.OpenSubKey(path)){
                    object value=key==null?null:key.GetValue(name);
                    if(!(value is int)){state.Text="Missing value or unexpected type";return;}
                    int raw=(int)value;
                    state.Text="0x"+raw.ToString("X2")+" · "+(raw==38?"Foreground programs":
                        raw==24?"Background services":"Default or custom profile");
                }
            }catch(Exception){state.Text="Status unavailable";}
        };
        statusReaders.Add(refresh);refresh();
        var buttons=new WrapPanel{Margin=new Thickness(0,10,0,0)};
        if(!admin){
            var open=new Button{Content="Open Xopt as administrator"};
            open.Click+=delegate{Relaunch();};buttons.Children.Add(open);
        }else{
            string[] labels={"Programs","Background services","Restore"};
            string[] choices={"38","24","restore"};
            for(int i=0;i<choices.Length;i++){
                string choice=choices[i];
                var button=new Button{Content=labels[i],Margin=new Thickness(0,0,6,0)};
                button.Click+=delegate{
                    string result;
                    try{result=ChangeRegistry(Registry.LocalMachine,new[]{"","",path,name,choice},choice=="restore");}
                    catch(Exception error){result=error.Message;}
                    refresh();Status(result);AddReport(name,new[]{result});
                };
                buttons.Children.Add(button);
            }
        }
        body.Children.Add(buttons);Get<StackPanel>("TunePage").Children.Add(Card(body));
    }
    private static string Advice(string name,bool applied)
    {
        switch(name){
            case "AutoGameModeEnabled":return applied?"Suitable for gaming.":"Optional for gaming.";
            case "AppCaptureEnabled":return applied?"Suitable if you do not capture with Game Bar.":"Keep this if you use Game Bar capture.";
            case "MenuShowDelay":return "Interface preference, with no effect on FPS.";
            default:return "Personal preference in File Explorer.";
        }
    }
    private static string ActualState(string name,object value)
    {
        string raw=Convert.ToString(value,CultureInfo.InvariantCulture);
        if(name=="MenuShowDelay")return "Configured delay in ms";
        if(name=="Hidden" && raw=="2")return "Hidden files: not shown";
        if(raw!="0" && raw!="1")return "Custom value";
        bool on=raw=="1";
        if(name=="HideFileExt")on=!on;
        return on?"Enabled":"Disabled";
    }
    internal static string ChangeRegistry(RegistryKey root,string[] tweak,bool restore)
    {
        string name=tweak[3];
        using(var saved=root.CreateSubKey(@"Software\Xopt\RegistryBackup\"+name))
        using(var target=root.CreateSubKey(tweak[2])){
            var state=saved.GetValue("State") as string;
            if(restore){
                if(state==null)return "No saved value for this setting.";
                if(state=="Absent")target.DeleteValue(name,false);
                else target.SetValue(name,saved.GetValue("Value",null,RegistryValueOptions.DoNotExpandEnvironmentNames),
                    (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind),state));
                saved.DeleteValue("State",false);
                return "Previous value restored.";
            }
            if(state==null){
                object previous=target.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if(previous!=null){
                    var kind=target.GetValueKind(name);
                    saved.SetValue("Value",previous,kind);
                    saved.SetValue("State",kind.ToString());
                }else saved.SetValue("State","Absent");
                saved.Flush();
            }
            if(name=="MenuShowDelay" || name=="Scheduling Category")target.SetValue(name,tweak[4],RegistryValueKind.String);
            else target.SetValue(name,Int32.Parse(tweak[4],CultureInfo.InvariantCulture),RegistryValueKind.DWord);
            return "Setting applied. Previous value saved.";
        }
    }
}
