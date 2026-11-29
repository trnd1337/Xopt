using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using Microsoft.Win32;

public sealed class ServiceItem
{
    public string Key, Name, Description, Status, Startup;
    public bool CanStop, CanStart;
}

public static class ServiceTools
{
    private sealed class Definition
    {
        internal readonly string Key, Name, Description;
        internal Definition(string key, string name, string description)
        {
            Key = key;
            Name = name;
            Description = description;
        }
    }

    private static readonly Definition[] Catalog = {
        new Definition("WSearch","Windows Search indexing","Stopping pauses indexing and can slow searches in File Explorer or Outlook."),
        new Definition("Spooler","Print Spooler","Stopping interrupts printing, including Microsoft Print to PDF."),
        new Definition("MapsBroker","Offline Maps","Stopping may block access to downloaded maps."),
        new Definition("XblGameSave","Xbox Game Save","Stopping may interrupt Xbox save synchronization."),
        new Definition("Fax","Windows Fax","Stopping suspends sending and receiving faxes."),
        new Definition("WMPNetworkSvc","Media Sharing","Stopping suspends Windows Media Player library sharing."),
        new Definition("XblAuthManager","Xbox Live Auth Manager","Stopping can affect sign-in to Xbox games and apps."),
        new Definition("XboxNetApiSvc","Xbox Live Networking","Stopping may affect Xbox Live and multiplayer connectivity."),
        new Definition("XboxGipSvc","Xbox Accessory Management","Stopping may affect Xbox controllers and accessories."),
        new Definition("bthserv","Bluetooth Support","Stopping may disconnect Bluetooth devices."),
        new Definition("lfsvc","Geolocation","Stopping may affect apps and features that use location."),
        new Definition("RetailDemo","Retail Demo","Stopping suspends retail demo features."),
        new Definition("PhoneSvc","Phone Service","Stopping may affect Windows telephony features."),
        new Definition("SCardSvr","Smart Card","Stopping interrupts features that rely on smart cards."),
        new Definition("TabletInputService","Touch Keyboard and Handwriting","Stopping may affect the touch keyboard and handwriting input."),
        new Definition("WbioSrvc","Windows Biometric Service","Stopping may interrupt fingerprint or face sign-in."),
        new Definition("stisvc","Windows Image Acquisition","Stopping may affect scanners and image import."),
        new Definition("WerSvc","Windows Error Reporting","Stopping interrupts error reporting and may limit diagnostics."),
        new Definition("SysMain","SysMain","Test when diagnosing excessive disk activity. Some apps may launch more slowly."),
        new Definition("WpcMonSvc","Parental Controls","Stopping may affect Microsoft Family Safety."),
        new Definition("SEMgrSvc","Payments and NFC","Stopping may affect payments and NFC secure elements."),
        new Definition("WalletService","Wallet Service","Stopping may affect apps that use Windows Wallet."),
        new Definition("wisvc","Windows Insider Service","Stopping may affect Windows Insider features."),
        new Definition("PushToInstall","Windows PushToInstall","Stopping may affect Microsoft Store installations initiated from another device."),
    };

    private static string StatusText(ServiceControllerStatus status)
    {
        switch (status)
        {
            case ServiceControllerStatus.Running: return "Running";
            case ServiceControllerStatus.Stopped: return "Stopped";
            case ServiceControllerStatus.StartPending: return "Starting";
            case ServiceControllerStatus.StopPending: return "Stopping";
            case ServiceControllerStatus.Paused: return "Paused";
            case ServiceControllerStatus.PausePending: return "Pausing";
            case ServiceControllerStatus.ContinuePending: return "Resuming";
            default: return "Unknown";
        }
    }

    private static bool HasActiveDependents(ServiceController service)
    {
        ServiceController[] dependents = service.DependentServices;
        try
        {
            foreach (ServiceController dependent in dependents)
                if (dependent.Status != ServiceControllerStatus.Stopped)
                    return true;
            return false;
        }
        finally
        {
            foreach (ServiceController dependent in dependents) dependent.Dispose();
        }
    }

    private static ServiceItem Inspect(Definition entry)
    {
        var item = new ServiceItem { Key = entry.Key, Name = entry.Name,
            Description = entry.Description, Status = "Status unavailable" };
        try
        {
            using (RegistryKey config = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + entry.Key))
            {
                if (config == null) return null;
                int start=config.GetValue("Start",-1) is int?(int)config.GetValue("Start",-1):-1;
                bool disabled=start==4;
                item.Startup=start==4?"Disabled":start==3?"Manual":start==2?(Object.Equals(config.GetValue("DelayedAutoStart"),1)?"Delayed":"Automatic"):"Unknown";
                using (var service = new ServiceController(entry.Key))
                {
                    ServiceControllerStatus status = service.Status;
                    item.Status = StatusText(status);
                    item.CanStart = status == ServiceControllerStatus.Stopped && !disabled;
                    if (status == ServiceControllerStatus.Running && service.CanStop)
                    {
                        if (HasActiveDependents(service))
                            item.Status = "Required by running services";
                        else
                            item.CanStop = true;
                    }
                }
            }
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        catch (IOException) { }
        return item;
    }

    public static ServiceItem[] Read()
    {
        var installed = new List<ServiceItem>();
        foreach (Definition entry in Catalog)
        {
            ServiceItem item = Inspect(entry);
            if (item == null) continue;
            installed.Add(item);
        }
        return installed.ToArray();
    }

    private static int SendControl(Definition entry, bool running, bool elevated)
    {
        // A single SCM stop request fails if any running service depends on this one.
        // ServiceController.Stop() can recursively stop dependents on .NET Framework.
        var info = new ProcessStartInfo {
            FileName = Path.Combine(Environment.SystemDirectory, "sc.exe"),
            Arguments = (running ? "start " : "stop ") + entry.Key,
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = elevated,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        if (elevated) info.Verb = "runas";
        using (Process process = Process.Start(info))
        {
            if (!process.WaitForExit(30000)) return 1460;
            return process.ExitCode;
        }
    }

    public static string SetRunning(string key, bool running)
    {
        Definition entry = Array.Find(Catalog, e => String.Equals(e.Key, key, StringComparison.Ordinal));
        if (entry == null) return "This service is unavailable in Xopt.";
        ServiceItem current = Inspect(entry);
        if (current == null) return "The service is not installed.";
        if (!(running ? current.CanStart : current.CanStop))
            return "Action unavailable. Current state: " + current.Status + ".";
        try
        {
            int code = SendControl(entry, running, false);
            if (code == 5) code = SendControl(entry, running, true);
            if (code == 1051) return "A running service depends on this one.";
            if (code == 1460) return "Windows is still processing the request. Refresh to see its current state.";
            if (code != 0 && !(running && code == 1056) && !(!running && code == 1062))
                return "Windows returned error " + code + ". " + new Win32Exception(code).Message;
            using (var service = new ServiceController(entry.Key))
                service.WaitForStatus(running ? ServiceControllerStatus.Running : ServiceControllerStatus.Stopped,
                    TimeSpan.FromSeconds(12));
            return entry.Name + (running ? " started." : " stopped.");
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            return "Request sent. Refresh to see its current state.";
        }
        catch (Win32Exception error)
        {
            return error.NativeErrorCode == 1223 ? "Action canceled." : "Windows error. " + error.Message;
        }
        catch (InvalidOperationException error) { return "Status unavailable. " + error.Message; }
        catch (UnauthorizedAccessException) { return "Windows denied access to the service."; }
    }
}
