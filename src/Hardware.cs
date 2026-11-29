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
    private void BuildHardware()
    {
        var pagePanel=Get<StackPanel>("TunePage");
        AddNvidiaVersion(pagePanel);
        AddChipset(pagePanel);
        AddHardwareTool(pagePanel,"GPU · MSI Afterburner","MSIAfterburner.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"MSI Afterburner\MSIAfterburner.exe"),
            "https://www.msi.com/Landing/afterburner/graphics-cards",true);
        AddHardwareTool(pagePanel,"CPU · AMD Ryzen Master","AMD Ryzen Master.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"AMD\RyzenMaster\bin\AMD Ryzen Master.exe"),
            "https://www.amd.com/en/products/software/ryzen-master.html",false);
        AddHardwareTool(pagePanel,"RAM · ZenTimings","ZenTimings.exe",
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ZenTimings.exe"),"https://zentimings.com/",false);
        AddHardwareTool(pagePanel,"GPU · Display Driver Uninstaller","Display Driver Uninstaller.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\WinGet\Links\DDU.exe"),
            "https://www.wagnardsoft.com/display-driver-uninstaller-ddu",false);
        AddHardwareTool(pagePanel,"GPU · NVCleanstall","NVCleanstall.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"NVCleanstall\NVCleanstall.exe"),
            "https://www.techpowerup.com/download/techpowerup-nvcleanstall/",false);
        var bios=new StackPanel();
        string vendor="", model="", version="",revision="";
        try{
            using(var k=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS")){
                vendor=Convert.ToString(k.GetValue("BaseBoardManufacturer"));
                model=Convert.ToString(k.GetValue("BaseBoardProduct"));
                version=Convert.ToString(k.GetValue("BIOSVersion"));
                revision=Convert.ToString(k.GetValue("BaseBoardVersion"));
            }
        }catch(Exception){}
        bios.Children.Add(Label("BIOS / UEFI · "+vendor+" "+model,17,Ink));
        bios.Children.Add(Label("BIOS: "+version,12,Subtle));
        AddFirmwareCheck(bios,vendor,model,revision,version);
        string menu=vendor.IndexOf("gigabyte",StringComparison.OrdinalIgnoreCase)>=0?"Tweaker / Settings":
            vendor.IndexOf("asustek",StringComparison.OrdinalIgnoreCase)>=0 || vendor.Equals("ASUS",StringComparison.OrdinalIgnoreCase)?"Ai Tweaker / Advanced":
            vendor.IndexOf("asrock",StringComparison.OrdinalIgnoreCase)>=0?"OC Tweaker / Advanced":
            vendor.IndexOf("MSI",StringComparison.OrdinalIgnoreCase)>=0||vendor.IndexOf("Micro-Star",StringComparison.OrdinalIgnoreCase)>=0?"OC / Settings":"Advanced / Overclocking";
        foreach(string line in new[]{
            "Typical menus: "+menu+". Check your board manual; menu locations vary by firmware.",
            "Global C-State Control · Use Auto for normal use. Test Disabled only for a reproducible latency issue; idle power may increase.",
            "Precision Boost Overdrive (PBO) · Use Auto as a baseline. Test separately on a supported Ryzen and monitor temperature and stability. PBO differs from standard boost.",
            "XMP / EXPO · Try the kit profile if the board and processor support it. Check timings in ZenTimings and run a memory test. Revert to Auto on errors.",
            "Curve Optimizer · On supported models, start at 0 and test each change, including light loads. FCLK / UCLK · Use Auto as a baseline.",
            "Core Performance Boost · Auto or Enabled. Keep adaptive CPU boost. Use BCLK Auto (100 MHz) before testing PBO.",
            "CPPC and CPPC Preferred Cores · Auto or Enabled. Let Windows use information about core performance.",
            "SMT / Downcore Control · Auto. Keep all cores and threads available for games and background work.",
            "Above 4G Decoding · Enabled. Re-Size BAR Support · Auto when supported by the GPU and firmware. Set CSM to Disabled only after confirming Windows boots in UEFI mode from a GPT disk.",
            "PCIe Slot Configuration · Auto. With a riser or link errors, test the riser's supported PCIe generation. Verify the primary slot and link speed under load.",
            "Dual-channel memory · Use the two slots recommended in the manual. If XMP produces errors, revert to Auto and test memory before further tuning.",
            "Smart Fan 5 · Use PWM for 4-pin fans or Voltage/DC for 3-pin fans. Test a more aggressive curve if the CPU drops clocks due to temperature.",
            "Power Supply Idle Control · Auto. Try Typical Current Idle only when diagnosing idle freezes. Compare game frame times after each change."
        }){
            var lineLabel=Label(line,13,Subtle);lineLabel.Margin=new Thickness(0,7,0,0);bios.Children.Add(lineLabel);
        }
        pagePanel.Children.Add(Card(bios));
    }
    private void AddNvidiaVersion(StackPanel target)
    {
        var body=new StackPanel();
        body.Children.Add(Label("Graphics drivers · NVIDIA and AMD",17,Ink));
        var current=Label("Reading version…",13,Subtle);
        body.Children.Add(current);target.Children.Add(Card(body));
        var latest=Label("",13,Mint);latest.Margin=new Thickness(0,6,0,0);body.Children.Add(latest);
        Action refresh=async delegate{
            try{
                string[] versions=await Task.Run(()=>{
                    var found=new List<string>();
                    using(var search=new System.Management.ManagementObjectSearcher("SELECT Name,PNPDeviceID,DriverVersion FROM Win32_VideoController"))
                    using(var rows=search.Get()){
                        foreach(System.Management.ManagementObject row in rows)using(row){
                            string device=Convert.ToString(row["PNPDeviceID"]);
                            bool nvidia=device.IndexOf("VEN_10DE",StringComparison.OrdinalIgnoreCase)>=0;
                            if(!nvidia&&device.IndexOf("VEN_1002",StringComparison.OrdinalIgnoreCase)<0)continue;
                            string raw=Convert.ToString(row["DriverVersion"]);
                            string digits=new string(raw.Where(Char.IsDigit).ToArray());
                            string release=!nvidia||digits.Length<5?raw:digits.Substring(digits.Length-5,3)+"."+digits.Substring(digits.Length-2);
                            found.Add(Convert.ToString(row["Name"])+" · Installed: "+release+(release==raw?"":" ("+raw+")"));
                        }
                    }
                    return found.Distinct().ToArray();
                });
                current.Text=versions.Length==0?"Windows reports no active NVIDIA or AMD GPU.":String.Join(Environment.NewLine,versions);
                var references=new List<string>();
                if(versions.Any(v=>System.Text.RegularExpressions.Regex.IsMatch(v,@"GeForce RTX [2345]\d{3}\b",System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                    references.Add("NVIDIA GeForce Game Ready 621.40 · release checked Nov 29, 2026");
                if(versions.Any(v=>System.Text.RegularExpressions.Regex.IsMatch(v,@"Radeon.*\bRX (?:9050|9060|9070|7650|7[6789]00|6[456789]00|5[3567]00)\b",System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                    references.Add("AMD Radeon Adrenalin 26.11.2 · release checked Nov 29, 2026");
                latest.Text=references.Count==0?"No verified vendor release is listed in this build for the detected GPU.":String.Join(Environment.NewLine,references);
            }catch(Exception){current.Text="Driver version unavailable.";}
        };
        var check=new Button{Content="Refresh reading",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0)};
        check.Click+=delegate{refresh();};body.Children.Add(check);
        AddWindowsDriverCheck(body,"Display","Check applicable graphics updates");
        window.Loaded+=delegate{refresh();};
    }
    private void AddWindowsDriverCheck(StackPanel body,string driverClass,string buttonText)
    {
        var status=Label("",13,Subtle);status.Margin=new Thickness(0,5,0,0);body.Children.Add(status);
        var button=new Button{Content=buttonText,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,6,0,4)};
        button.Click+=async delegate{
            button.IsEnabled=false;status.Text="Searching Windows Update for this PC…";
            try{
                string result=await Task.Run(()=>FindWindowsDriverUpdates(driverClass));
                status.Text=String.IsNullOrWhiteSpace(result)?"Windows Update offers no applicable "+driverClass.ToLowerInvariant()+" updates.":"Offered by Windows Update:"+Environment.NewLine+result;
            }catch(Exception error){status.Text="Windows Update check failed. "+error.Message;}
            finally{button.IsEnabled=true;}
        };
        body.Children.Add(button);
    }
    private static string FindWindowsDriverUpdates(string driverClass)
    {
        string command="$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; "+
            "try { $session=New-Object -ComObject Microsoft.Update.Session; $searcher=$session.CreateUpdateSearcher(); "+
            "$result=$searcher.Search(\"IsInstalled=0 and IsHidden=0 and Type='Driver'\"); "+
            "if($result.ResultCode -ne 2 -and $result.ResultCode -ne 3){throw 'Windows Update did not complete the search.'}; "+
            "foreach($update in $result.Updates){if($update.DriverClass -eq '"+driverClass+"'){Write-Output $update.Title}} "+
            "} catch {Write-Output $_.Exception.Message; exit 1}";
        string encoded=Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command));
        using(var process=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -EncodedCommand "+encoded){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=System.Text.Encoding.UTF8})){
            var output=process.StandardOutput.ReadToEndAsync();
            if(!process.WaitForExit(90000)){process.Kill();throw new TimeoutException("Windows Update did not respond within 90 seconds.");}
            string result=output.GetAwaiter().GetResult().Trim();
            if(process.ExitCode!=0)throw new IOException(result);
            return result;
        }
    }
    private void AddFirmwareCheck(StackPanel panel,string vendor,string model,string revision,string current)
    {
        panel.Children.Add(Label("Detected revision: "+revision,12,Subtle));
        bool gigabyte=vendor.IndexOf("Gigabyte",StringComparison.OrdinalIgnoreCase)>=0;
        string support=gigabyte?"https://www.gigabyte.com/Support":vendor.IndexOf("ASRock",StringComparison.OrdinalIgnoreCase)>=0?"https://www.asrock.com/support/":
            vendor.IndexOf("ASUS",StringComparison.OrdinalIgnoreCase)>=0?"https://www.asus.com/support/":
            vendor.IndexOf("MSI",StringComparison.OrdinalIgnoreCase)>=0||vendor.IndexOf("Micro-Star",StringComparison.OrdinalIgnoreCase)>=0?"https://www.msi.com/support":"";
        if(support.Length>0){
            var official=new Button{Content="Manufacturer support",HorizontalAlignment=HorizontalAlignment.Left};
            official.Click+=delegate{try{Process.Start(new ProcessStartInfo(support){UseShellExecute=true});}catch(Exception error){Status(error.Message);}};
            panel.Children.Add(official);
        }
        AddWindowsDriverCheck(panel,"Firmware","Check firmware updates for this PC");
    }
    private void AddChipset(StackPanel target)
    {
        string board="";
        try{board=Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS","BaseBoardProduct",""))??"";}catch(Exception){}
        string chipset=System.Text.RegularExpressions.Regex.Match(board,
            @"(?i)(?<![A-Z0-9])(?<chipset>X870E?|B850|B840|X670E?|B650E?|A620|X570|B550|A520|X470|B450|X370|B350|A320|X399|TRX40|TRX50|WRX80|WRX90)(?=[MIS]?(?![A-Z0-9])|[MIS]-)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant).Groups["chipset"].Value.ToUpperInvariant();
        var body=new StackPanel();
        body.Children.Add(Label("AMD chipset driver",17,Ink));
        body.Children.Add(Label(chipset.Length==0?"Supported AMD chipset not detected.":board+" · "+chipset,13,Subtle));
        string installed=ReadInstalledAmdChipset();
        if(chipset.Length>0)body.Children.Add(Label("Installed chipset package: "+installed,13,Subtle));
        var state=Label(chipset.Length==0?"":"Latest AMD package verified Nov 29, 2026: 8.09.28.1124 · released Oct 21, 2026",13,Mint);
        body.Children.Add(state);
        var button=new Button{Content="Check and install",IsEnabled=chipset.Length>0,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0)};
        button.Click+=async delegate{
            if(busy||serviceBusy)return;
            SetBusy(true);button.IsEnabled=false;
            try{
                state.Text="Checking AMD package…";
                string version=await Task.Run(()=>InstallAmdChipset());
                state.Text="AMD installer completed successfully: "+version;
            }catch(Exception error){state.Text=error.Message;}
            finally{button.IsEnabled=true;SetBusy(false);}
        };
        body.Children.Add(button);target.Children.Add(Card(body));
    }
    private static string ReadInstalledAmdChipset()
    {
        foreach(RegistryView view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
            try{
                using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
                using(var uninstall=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")){
                    if(uninstall==null)continue;
                    foreach(string name in uninstall.GetSubKeyNames())using(var entry=uninstall.OpenSubKey(name)){
                        string display=entry==null?null:entry.GetValue("DisplayName") as string;
                        if(!String.Equals(display,"AMD Chipset Software",StringComparison.OrdinalIgnoreCase))continue;
                        var version=entry.GetValue("DisplayVersion") as string;
                        if(!String.IsNullOrWhiteSpace(version))return version;
                    }
                }
            }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}
        }
        return "not reported by Windows";
    }
    private static string InstallAmdChipset()
    {
        const string page="https://www.amd.com/en/support/downloads/drivers.html/chipsets/am4/b550.html";
        string file=Path.Combine(Path.GetTempPath(),"Xopt-"+Guid.NewGuid().ToString("N")+".exe");
        try{
            string url,version;
            using(var client=new System.Net.WebClient()){
                client.Headers["User-Agent"]="Mozilla/5.0";
                string html=client.DownloadString(page);
                var candidates=System.Text.RegularExpressions.Regex.Matches(html,
                    @"(?i)https://drivers\.amd\.com/drivers/(?:amd_chipset_software|amd_software)_(\d+\.\d+\.\d+\.\d+)\.exe")
                    .Cast<System.Text.RegularExpressions.Match>().OrderByDescending(m=>new Version(m.Groups[1].Value)).ToArray();
                if(candidates.Length==0)throw new IOException("AMD did not return a verifiable chipset download link.");
                url=candidates[0].Value;version=candidates[0].Groups[1].Value;
                client.Headers["Referer"]=page;
                client.DownloadFile(url,file);
            }
            var signature=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -Command \"$s=Get-AuthenticodeSignature -LiteralPath $env:XOPT_AMD_INSTALLER; if($s.Status -eq 'Valid' -and $s.SignerCertificate.Subject -match 'Advanced Micro Devices'){exit 0}; exit 1\""){
                UseShellExecute=false,CreateNoWindow=true};
            signature.EnvironmentVariables["XOPT_AMD_INSTALLER"]=file;
            using(var verification=Process.Start(signature)){
                verification.WaitForExit();
                if(verification.ExitCode!=0)throw new IOException("AMD signature could not be validated.");
            }
            RunInstaller(file,"/S");
            return version;
        }finally{try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    private static void ApplyNvcPreset()
    {
        using(var key=Registry.CurrentUser.CreateSubKey(@"Software\techPowerUp\NVCleanstall"))
        using(var backup=Registry.CurrentUser.CreateSubKey(@"Software\Xopt\DriverPresets")){
            var original=key.GetValue("PreviousTweaks") as string;
            if(backup.GetValue("NVCleanstallOriginal")==null)backup.SetValue("NVCleanstallOriginal",original??"");
            key.SetValue("PreviousTweaks","{\"DisableInstallerTelemetry\":true,\"Unattended\":false,\"UnattendedReboot\":false,\"CleanInstall\":true,\"DisableNvContainer\":false}",RegistryValueKind.String);
        }
    }
    private static void ApplyDduPreset(string executable)
    {
        string roaming=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"DisplayDriverUninstaller\Settings.xml");
        string local=Path.Combine(Path.GetDirectoryName(executable),@"Settings\Settings.xml");
        string existing=File.Exists(roaming)?roaming:local;
        var document=new System.Xml.XmlDocument{XmlResolver=null};
        if(File.Exists(existing)){
            using(var reader=System.Xml.XmlReader.Create(existing,new System.Xml.XmlReaderSettings{DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null}))
                document.Load(reader);
        }else document.LoadXml("<DisplayDriverUninstaller><Settings /></DisplayDriverUninstaller>");
        var settings=document.SelectSingleNode("/DisplayDriverUninstaller/Settings");
        if(settings==null)throw new IOException("Unknown DDU settings format. Existing settings were preserved.");
        foreach(var option in new Dictionary<string,bool>{
            {"RemoveNvidiaDirs",true},{"RemoveGFE",true},{"RemoveNvidiaCache",true},{"RemovePhysX",false},
            {"RemoveAudioBus",false},{"RemoveNVCP",false},{"KeepNVCPopt",false},{"CreateRestorePoint",true},
            {"SaveLogs",true},{"EnableSafeModeDialog",false},{"UseRoamingConfig",true}
        }){
            var node=settings.SelectSingleNode(option.Key);
            if(node==null){node=document.CreateElement(option.Key);settings.AppendChild(node);}
            node.InnerText=option.Value.ToString();
        }
        Directory.CreateDirectory(Path.GetDirectoryName(roaming));
        if(File.Exists(existing)&&!File.Exists(roaming+".xopt-backup"))File.Copy(existing,roaming+".xopt-backup");
        string temp=roaming+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            document.Save(temp);
            if(File.Exists(roaming))File.Replace(temp,roaming,null);
            else File.Move(temp,roaming);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    private static string ResolveToolPath(string exe,string standard)
    {
        if(File.Exists(standard))return standard;
        foreach(RegistryView view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
            using(var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
            using(var key=hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"+exe)){
                string candidate=key==null?null:key.GetValue(null) as string;
                if(!String.IsNullOrEmpty(candidate)&&File.Exists(candidate))return candidate;
            }
        }
        return standard;
    }
    private void AddHardwareTool(StackPanel target,string title,string exe,string standard,string website,bool profiles)
    {
        var body=new StackPanel();body.Children.Add(Label(title,17,Ink));
        string setting=exe.Replace(".exe","");
        string path=standard;
        try{path=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Xopt\Tools",setting,standard) as string ?? standard;}catch(System.Security.SecurityException){}
        var state=Label("",12,Subtle);body.Children.Add(state);
        Action refresh=delegate{
            if(!File.Exists(path)){
                try{path=ResolveToolPath(exe,standard);}
                catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}
            }
            if(!File.Exists(path)){
                state.Text="Not installed";
                return;
            }
            var running=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
            foreach(var p in running)p.Dispose();
            state.Text=(running.Length>0?"Running":"Installed")+" · "+path;
        };
        utilityReaders.Add(refresh);refresh();
        var commands=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        Action<string,bool> launch=async delegate(string arguments,bool prepareOnly){
            if(busy||serviceBusy)return;
            SetBusy(true);commands.IsEnabled=false;
            try{
                if(!File.Exists(path)){
                    Status("Preparing utility…");
                    path=await Task.Run(()=>PrepareUtility(exe,standard,Metrics.Read().CpuName));
                    try{Registry.SetValue(@"HKEY_CURRENT_USER\Software\Xopt\Tools",setting,path);}
                    catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}
                    refresh();
                }
                bool autoPreset=exe=="NVCleanstall.exe"||exe=="Display Driver Uninstaller.exe";
                if(autoPreset){
                    var current=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
                    foreach(var p in current)p.Dispose();
                    if(current.Length>0)throw new IOException("Close the utility before importing the preset.");
                    if(exe=="NVCleanstall.exe")ApplyNvcPreset();
                    else ApplyDduPreset(path);
                }
                if(prepareOnly){Status(autoPreset?"Installed. Clean preset imported.":"Utility installed and detected by Xopt.");return;}
                using(var process=Process.Start(new ProcessStartInfo(path,arguments){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path)})){
                    if(exe=="NVCleanstall.exe"&&process!=null)WatchNvcComponents(process.Id);
                }
                Status(arguments.Length==0?"Utility launched.":"Request sent to Afterburner. Verify the active profile in the utility.");
            }catch(Exception error){Status(error.Message);}
            finally{commands.IsEnabled=true;SetBusy(false);}
        };
        bool amdInstaller=exe=="AMD Ryzen Master.exe";
        var install=new Button{Content=amdInstaller?"AMD installer":"Install silently",Margin=new Thickness(0,0,6,4)};
        install.Click+=delegate{launch("",true);};commands.Children.Add(install);
        var open=new Button{Content="Start",Margin=new Thickness(0,0,6,4)};
        open.Click+=delegate{
            if(!File.Exists(path)&&amdInstaller){Status("Use AMD installer. AMD requires license acceptance.");return;}
            launch("",false);
        };commands.Children.Add(open);
        var site=new Button{Content="Official site",Margin=new Thickness(0,0,6,4)};
        site.Click+=delegate{try{Process.Start(new ProcessStartInfo(website){UseShellExecute=true});}catch(Exception e){Status(e.Message);}};
        commands.Children.Add(site);
        body.Children.Add(commands);target.Children.Add(Card(body));
        if(profiles){
            body.Children.Add(Label("OC Scanner measures this GPU and builds an overclock curve. Close games before starting. Afterburner shows scan progress and the resulting curve.",12,Subtle));
            var scanner=new Button{Content="Run GPU OC Scanner",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0)};
            scanner.Click+=async delegate{
                if(!File.Exists(path)){Status("Install MSI Afterburner from this card first.");return;}
                scanner.IsEnabled=false;
                try{
                    Status("Looking for MSI Afterburner OC Scanner…");
                    string result=await Task.Run(()=>StartAfterburnerScanner(path));
                    Status(result);
                }catch(Exception error){Status(error.Message);}
                finally{scanner.IsEnabled=true;}
            };
            body.Children.Add(scanner);
        }
        if(exe=="NVCleanstall.exe")body.Children.Add(Label("Preset: Graphics Driver + PhysX. Clean installation, installer telemetry off. HDMI / DisplayPort Audio is separate. Signature settings retain their defaults.",12,Subtle));
    }
    private static string StartAfterburnerScanner(string executable)
    {
        using(var process=Process.Start(new ProcessStartInfo(executable){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(executable)})){}
        bool opened=false;
        for(int attempt=0;attempt<30;attempt++){
            try{
                var roots=System.Windows.Automation.AutomationElement.RootElement;
                var windows=roots.FindAll(System.Windows.Automation.TreeScope.Children,
                    new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty,System.Windows.Automation.ControlType.Window));
                foreach(System.Windows.Automation.AutomationElement win in windows){
                    using(var p=Process.GetProcessById(win.Current.ProcessId)){
                        if(!p.ProcessName.Equals("MSIAfterburner",StringComparison.OrdinalIgnoreCase)&&
                            !p.ProcessName.Equals("MSIOCScanner",StringComparison.OrdinalIgnoreCase))continue;
                    }
                    if(win.Current.Name.IndexOf("OC Scanner",StringComparison.OrdinalIgnoreCase)>=0){
                        if(InvokeAfterburnerButton(win,"Scan"))return "GPU scan requested. Check Afterburner for progress and the resulting curve.";
                    }else if(!opened&&InvokeAfterburnerButton(win,"OC Scanner"))opened=true;
                }
            }catch(System.Windows.Automation.ElementNotAvailableException){}
            catch(ArgumentException){}
            Thread.Sleep(500);
        }
        return "Afterburner opened, but Xopt could not access its OC Scanner controls. Open OC Scanner in Afterburner to continue.";
    }
    private static bool InvokeAfterburnerButton(System.Windows.Automation.AutomationElement window,string name)
    {
        var button=window.FindFirst(System.Windows.Automation.TreeScope.Descendants,
            new System.Windows.Automation.AndCondition(
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty,name),
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty,System.Windows.Automation.ControlType.Button)));
        object action;
        if(button==null||!button.Current.IsEnabled||!button.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern,out action))return false;
        ((System.Windows.Automation.InvokePattern)action).Invoke();
        return true;
    }
    private async void WatchNvcComponents(int processId)
    {
        try{
            bool done=await Task.Run(()=>{
                for(int attempt=0;attempt<90;attempt++){
                    try{
                        using(var process=Process.GetProcessById(processId)){
                            if(process.HasExited)return false;
                            var handle=process.MainWindowHandle;
                            if(handle!=IntPtr.Zero&&TryNvcComponents(handle))return true;
                        }
                    }catch(ArgumentException){return false;}
                    catch(System.Windows.Automation.ElementNotAvailableException){}
                    Thread.Sleep(1000);
                }
                return false;
            });
            string message=done?"NVCleanstall: Graphics Driver and PhysX are selected.":
                "NVCleanstall: the component selection could not be confirmed.";
            Status(message);AddReport("NVCleanstall",new[]{message});
        }catch(Exception e){Status(e.Message);}
    }
    private static bool TryNvcComponents(IntPtr handle)
    {
        var parent=System.Windows.Automation.AutomationElement.FromHandle(handle);
        var condition=new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.IsTogglePatternAvailableProperty,true);
        var controls=parent.FindAll(System.Windows.Automation.TreeScope.Descendants,condition)
            .Cast<System.Windows.Automation.AutomationElement>().ToArray();
        Func<string,bool> driver=s=>s.IndexOf("Display Driver",StringComparison.OrdinalIgnoreCase)>=0||s.IndexOf("Graphics Driver",StringComparison.OrdinalIgnoreCase)>=0;
        Func<string,bool> physx=s=>s.StartsWith("PhysX",StringComparison.OrdinalIgnoreCase);
        var core=controls.FirstOrDefault(el=>driver(el.Current.Name));
        var physics=controls.FirstOrDefault(el=>physx(el.Current.Name));
        if(core==null||physics==null)return false;
        var walker=System.Windows.Automation.TreeWalker.ControlViewWalker;
        var list=walker.GetParent(core);
        for(int i=0;i<4&&list!=null;i++,list=walker.GetParent(list)){
            var items=list.FindAll(System.Windows.Automation.TreeScope.Descendants,condition)
                .Cast<System.Windows.Automation.AutomationElement>().ToArray();
            if(!items.Any(el=>physx(el.Current.Name))||items.Length<2)continue;
            if(items.Any(el=>el.Current.Name.IndexOf("Telemetry & Advertising",StringComparison.OrdinalIgnoreCase)>=0))return false;
            bool confirmed=true;
            foreach(var item in items){
                string name=item.Current.Name;
                if(String.IsNullOrWhiteSpace(name))continue;
                var pattern=(System.Windows.Automation.TogglePattern)item.GetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern);
                var desired=driver(name)||physx(name)?System.Windows.Automation.ToggleState.On:System.Windows.Automation.ToggleState.Off;
                if(pattern.Current.ToggleState!=desired&&item.Current.IsEnabled)pattern.Toggle();
                confirmed&=pattern.Current.ToggleState==desired;
            }
            return confirmed;
        }
        return false;
    }
    private static string PrepareUtility(string exe,string standard,string cpuName)
    {
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string tools=Path.Combine(local,@"Xopt\Tools");
        Directory.CreateDirectory(tools);
        string package=exe=="MSIAfterburner.exe"?"Guru3D.Afterburner":exe=="Display Driver Uninstaller.exe"?
            "Wagnardsoft.DisplayDriverUninstaller":exe=="NVCleanstall.exe"?"TechPowerUp.NVCleanstall":null;
        if(package!=null){
            var winget=Path.Combine(local,@"Microsoft\WindowsApps\winget.exe");
            string args="install --id "+package+" --exact --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity";
            try{RunInstaller(winget,args);}
            catch(System.ComponentModel.Win32Exception error){
                if(error.NativeErrorCode!=2&&error.NativeErrorCode!=3&&error.NativeErrorCode!=5&&error.NativeErrorCode!=1920)throw;
                RunInstaller(FindInstalledWinGet(),args);
            }
            string resolved=ResolveToolPath(exe,standard);
            if(File.Exists(resolved))return resolved;
            if(exe=="NVCleanstall.exe"){
                string alternate=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"NVCleanstall\NVCleanstall.exe");
                if(File.Exists(alternate))return alternate;
            }
            foreach(string root in new[]{Path.Combine(local,@"Microsoft\WinGet\Packages"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"WinGet\Packages")}){
                if(!Directory.Exists(root))continue;
                foreach(string folder in Directory.EnumerateDirectories(root,package+"_*")){
                    string candidate=Directory.EnumerateFiles(folder,exe,SearchOption.AllDirectories).FirstOrDefault();
                    if(candidate!=null)return candidate;
                }
            }
        }else if(exe=="ZenTimings.exe"){
            string destination=Path.Combine(tools,"ZenTimings");
            if(Directory.Exists(destination)){
                string installed=Directory.EnumerateFiles(destination,exe,SearchOption.AllDirectories).FirstOrDefault();
                if(installed!=null)return installed;
            }
            using(var web=new System.Net.WebClient()){
                web.Headers["User-Agent"]="Xopt-Windows";
                var json=web.DownloadString("https://api.github.com/repos/irusanov/ZenTimings/releases?per_page=15");
                var matches=System.Text.RegularExpressions.Regex.Matches(json,
                    @"https://github\.com/irusanov/ZenTimings/releases/download/[A-Za-z0-9._%+-]+/[A-Za-z0-9._%+-]+\.zip");
                if(matches.Count==0)throw new IOException("ZenTimings release ZIP unavailable.");
                string folder=Path.Combine(destination,Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string zip=Path.Combine(folder,"release.zip");
                web.DownloadFile(matches[0].Value,zip);
                System.IO.Compression.ZipFile.ExtractToDirectory(zip,Path.Combine(folder,"app"));
                File.Delete(zip);
                string found=Directory.EnumerateFiles(folder,exe,SearchOption.AllDirectories).FirstOrDefault();
                if(found==null)throw new IOException("ZenTimings.exe missing from the release archive.");
                return found;
            }
        }else{
            var cpu=System.Text.RegularExpressions.Regex.Match(cpuName,@"Ryzen\s+[3579]\s+([1-9])\d{3}",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if(!cpu.Success)throw new InvalidOperationException("Ryzen Master: CPU family could not be identified for automatic installation.");
            int generation=Int32.Parse(cpu.Groups[1].Value,CultureInfo.InvariantCulture);
            string url=generation>=5?"https://drivers.amd.com/drivers/amd_ryzen_master_3.1.2.5621.exe":
                generation>=3?"https://drivers.amd.com/drivers/amd_ryzen_master_2.14.3.5040.exe":
                "https://download.amd.com/Desktop/amd-ryzen-master-2-13-1-3097.exe";
            string installer=Path.Combine(tools,Guid.NewGuid().ToString("N")+".exe");
            using(var web=new System.Net.WebClient()){
                web.Headers["Referer"]="https://www.amd.com/";
                web.DownloadFile(url,installer);
            }
            try{RunInstaller(installer,"");}finally{try{File.Delete(installer);}catch(IOException){}}
        }
        if(File.Exists(standard))return standard;
        string amd=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"AMD");
        if(exe=="AMD Ryzen Master.exe"&&Directory.Exists(amd)){
            string found=Directory.EnumerateFiles(amd,exe,SearchOption.AllDirectories).FirstOrDefault();
            if(found!=null)return found;
        }
        throw new FileNotFoundException("Installation finished, but the application was not found at its expected path.");
    }
    private static string FindInstalledWinGet()
    {
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps");
        try{
            string path=Directory.EnumerateDirectories(root,"Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe")
                .Select(folder=>new{Path=Path.Combine(folder,"winget.exe"),Version=ParseAppInstallerVersion(Path.GetFileName(folder))})
                .Where(item=>item.Version!=null&&File.Exists(item.Path))
                .OrderByDescending(item=>item.Version).Select(item=>item.Path).FirstOrDefault();
            if(path!=null)return path;
        }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(DirectoryNotFoundException){}
        throw new FileNotFoundException("WinGet is unavailable for the current account. Check that Microsoft App Installer is installed.");
    }
    private static Version ParseAppInstallerVersion(string folder)
    {
        string[] parts=folder.Split('_');
        Version version;
        return parts.Length>1&&Version.TryParse(parts[1],out version)?version:null;
    }
    private static void RunInstaller(string path,string args)
    {
        bool console=Path.GetFileName(path).Equals("winget.exe",StringComparison.OrdinalIgnoreCase);
        using(var process=Process.Start(new ProcessStartInfo(path,args){UseShellExecute=!console,CreateNoWindow=console,WindowStyle=ProcessWindowStyle.Hidden})){
            process.WaitForExit();
            if(process.ExitCode!=0 && process.ExitCode!=3010)
                throw new IOException("Installer exit: 0x"+process.ExitCode.ToString("X8"));
        }
    }
}
