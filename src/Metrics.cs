using System;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

public sealed class Sample
{
    public string CpuName, Load, Frequency, Temperature, Voltage, SensorNote;
    public double LoadPercent;
}

public static class Metrics
{
    private const string Missing = "—";
    private static readonly CultureInfo Format = CultureInfo.GetCultureInfo("en-US");
    private static readonly object Gate = new object();
    private static readonly string CpuName = GetCpuName();
    private static ulong lastIdle, lastTotal;
    private static bool hasBaseline, refreshing;
    private static DateTime nextProbe, readAt;
    private static SensorValues sensors = new SensorValues();

    private sealed class SensorValues
    {
        public double? Temperature, Voltage;
        public int TempRank, VoltRank;
        public string TempName, VoltName;
        public string Note = "Looking for CPU sensors…";
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessorPower
    {
        public uint Number, MaxMhz, CurrentMhz, Limit, MaxIdle, CurrentIdle;
    }

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int level, IntPtr input, int inputSize,
        [Out] ProcessorPower[] output, int outputSize);

    private static string GetCpuName()
    {
        try
        {
            string name = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                "ProcessorNameString", null) as string;
            if (!String.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        catch (System.Security.SecurityException) {}
        catch (UnauthorizedAccessException) {}
        return "Procesor";
    }

    private static double CpuLoad()
    {
        ulong idle, kernel, user;
        if (!GetSystemTimes(out idle, out kernel, out user)) return -1;
        ulong total = kernel + user;
        double value = -1;
        if (hasBaseline && total > lastTotal && idle >= lastIdle)
            value = Math.Max(0, Math.Min(100, 100.0 * (1.0 - (double)(idle - lastIdle) / (total - lastTotal))));
        lastIdle = idle;
        lastTotal = total;
        hasBaseline = true;
        return value;
    }

    private static double? WindowsClock()
    {
        ProcessorPower[] entries = new ProcessorPower[Environment.ProcessorCount];
        int size = entries.Length * Marshal.SizeOf(typeof(ProcessorPower));
        if (CallNtPowerInformation(11, IntPtr.Zero, 0, entries, size) != 0) return null;
        long sum = 0;
        int count = 0;
        foreach (ProcessorPower entry in entries)
        {
            if (entry.CurrentMhz == 0) continue;
            sum += entry.CurrentMhz;
            count++;
        }
        return count == 0 ? (double?)null : (double)sum / count;
    }

    // Keep the native load and clock readings responsive even when a WMI provider stalls.
    public static Sample Read()
    {
        lock (Gate)
        {
            DateTime now = DateTime.UtcNow;
            if (!refreshing && now >= nextProbe)
            {
                refreshing = true;
                ThreadPool.QueueUserWorkItem(delegate { RefreshSensors(); });
            }
            bool stale = readAt != default(DateTime) && now - readAt > TimeSpan.FromSeconds(15);
            double load = CpuLoad();
            double? clock = WindowsClock();
            return new Sample
            {
                CpuName = CpuName, LoadPercent = load,
                Load = load < 0 ? Missing : load.ToString("0", Format) + " %",
                Frequency = clock.HasValue ? (clock.Value / 1000).ToString("0.00", Format) + " GHz" : Missing,
                Temperature = !stale && sensors.Temperature.HasValue ? sensors.Temperature.Value.ToString("0.#", Format) + " °C" : Missing,
                Voltage = !stale && sensors.Voltage.HasValue ? sensors.Voltage.Value.ToString("0.000", Format) + " V" : Missing,
                SensorNote = stale && (sensors.Temperature.HasValue || sensors.Voltage.HasValue)
                    ? "HWiNFO: stale" : sensors.Note
            };
        }
    }

    private static DateTime launchAfter;
    internal static bool AutoLaunch=true;
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    private static extern bool WritePrivateProfileString(string section,string key,string value,string file);

    private static string StartHwInfo()
    {
        if(!AutoLaunch)return "HWiNFO: sharing unavailable";
        int session;
        using(var self=Process.GetCurrentProcess())session=self.SessionId;
        bool runningHere=false;
        foreach(var p in Process.GetProcessesByName("HWiNFO64"))
            using(p){try{runningHere|=p.SessionId==session;}catch(InvalidOperationException){}}
        if(runningHere)return "HWiNFO: sharing unavailable";
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"HWiNFO64\HWiNFO64.exe");
        if(!File.Exists(path))return "HWiNFO: not found";
        if(DateTime.UtcNow<launchAfter)return "HWiNFO: starting";
        launchAfter=DateTime.UtcNow.AddSeconds(45);
        string ini=Path.ChangeExtension(path,".INI");
        var flags=new System.Collections.Generic.Dictionary<string,int>{
            {"SensorsOnly",1},{"SensorsSM",1},{"OpenSensors",1},{"MinimalizeMainWnd",1},
            {"MinimalizeSensors",1},{"ShowWelcomeAndProgress",0},{"OpenSystemSummary",0}
        };
        try{
            using(var settings=Registry.CurrentUser.CreateSubKey(@"Software\HWiNFO64")){
                foreach(var flag in flags)
                    settings.SetValue(flag.Key,flag.Value,RegistryValueKind.DWord);
            }
        }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}
        foreach(var flag in flags)
            WritePrivateProfileString("Settings",flag.Key,flag.Value.ToString(CultureInfo.InvariantCulture),ini);
        using(var process=Process.Start(new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path)})){}
        return "HWiNFO: starting";
    }

    private static string ReadName(MemoryMappedViewAccessor map,long offset)
    {
        byte[] bytes=new byte[128];
        map.ReadArray(offset,bytes,0,bytes.Length);
        int end=Array.IndexOf(bytes,(byte)0);
        return Encoding.UTF8.GetString(bytes,0,end<0?bytes.Length:end);
    }

    private static MemoryMappedFile OpenHwInfoMap()
    {
        try{return MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read);}
        catch(FileNotFoundException){return MemoryMappedFile.OpenExisting(@"Local\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read);}
    }
    private static void ReadHwInfo(SensorValues found)
    {
        using(var shared=OpenHwInfoMap())
        using(var map=shared.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
            if(map.Capacity<44||map.ReadUInt32(0)!=0x48576953){found.Note="HWiNFO: format";return;}
            int header=12;
            long stamp=map.ReadInt64(header);
            if(map.Capacity>=48 && (stamp<946684800||stamp>4102444800L)){header=16;stamp=map.ReadInt64(header);}
            long age=(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds-stamp;
            if(age>30||age< -5){found.Note="HWiNFO: stale";return;}
            long so=map.ReadUInt32(header+8), ss=map.ReadUInt32(header+12), sc=map.ReadUInt32(header+16);
            long ro=map.ReadUInt32(header+20), rs=map.ReadUInt32(header+24), rc=map.ReadUInt32(header+28);
            if(so<44||ro<44||ss<136||rs<316||sc>4096||rc>65536||so+ss*sc>map.Capacity||ro+rs*rc>map.Capacity){found.Note="HWiNFO: format";return;}
            for(long i=0;i<rc;i++){
                long pos=ro+rs*i;
                uint kind=map.ReadUInt32(pos), index=map.ReadUInt32(pos+4);
                if(index>=sc||(kind!=1&&kind!=2))continue;
                string group=ReadName(map,so+ss*index+8);
                bool cpu=group.StartsWith("CPU [#",StringComparison.OrdinalIgnoreCase)||group.StartsWith("CPU:",StringComparison.OrdinalIgnoreCase);
                string name=ReadName(map,pos+12);
                double value=map.ReadDouble(pos+284);
                if(Double.IsNaN(value)||Double.IsInfinity(value))continue;
                if(cpu&&kind==1&&value>0&&value<150){
                    int rank=name=="CPU (Tctl/Tdie)"||name=="CPU Package"?3:name=="CPU Die (average)"?2:name=="Core Max"?1:0;
                    if(rank>found.TempRank){found.TempRank=rank;found.Temperature=value;found.TempName=name;}
                }else if(kind==2&&value>0&&value<3){
                    int rank=cpu&&name.StartsWith("CPU Core Voltage (SVI",StringComparison.OrdinalIgnoreCase)?3:
                        !group.StartsWith("GPU",StringComparison.OrdinalIgnoreCase)&&
                        (name.Equals("Vcore",StringComparison.OrdinalIgnoreCase)||name.Equals("CPU VCORE",StringComparison.OrdinalIgnoreCase))?1:0;
                    if(rank>found.VoltRank){found.VoltRank=rank;found.Voltage=value;found.VoltName=name;}
                }
            }
            found.Note=found.TempName==null&&found.VoltName==null?"HWiNFO: no sensors":"HWiNFO · "+(found.TempName??"—")+" / "+(found.VoltName??"—");
        }
    }

    private static void RefreshSensors()
    {
        var found=new SensorValues();
        found.Note="HWiNFO: sharing unavailable";
        try{
            try{ReadHwInfo(found);}
            catch(FileNotFoundException){found.Note=StartHwInfo();}
        }catch(System.ComponentModel.Win32Exception e){found.Note="HWiNFO: error "+e.NativeErrorCode;}
        catch(UnauthorizedAccessException){found.Note="HWiNFO: access denied";}
        catch(System.Security.SecurityException){found.Note="HWiNFO: access denied";}
        catch(Exception e){found.Note="HWiNFO: error "+e.GetType().Name;}
        finally{
            lock(Gate){
                sensors=found;
                readAt=DateTime.UtcNow;
                nextProbe=readAt.AddSeconds(2);
                refreshing=false;
            }
        }
    }
    internal static string Reconnect()
    {
        lock(Gate){
            launchAfter=DateTime.MinValue;
            nextProbe=DateTime.MinValue;
            if(refreshing)return "HWiNFO: starting";
            refreshing=true;
        }
        RefreshSensors();
        lock(Gate)return sensors.Note;
    }
}

