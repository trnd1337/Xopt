using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

public sealed class Result
{
    public long Bytes, Files, Skipped;
    public string Note = "";
}

public static class Engine
{
    public static readonly string[] Keys = { "temp", "windows", "gpu", "browser", "bin", "disk" };
    public static volatile bool IncludeRecentTemp;
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string AppDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');

    public static Result Run(string key, bool clean)
    {
        Result r = new Result();
        try
        {
            switch (key)
            {
                case "temp": VisitKnown(Local, "Temp", !IncludeRecentTemp, clean, r); break;
                case "windows": VisitKnown(Windows, "Temp", !IncludeRecentTemp, clean, r); break;
                case "gpu":
                    foreach (string p in new[] { @"NVIDIA\DXCache", @"NVIDIA\GLCache", @"NVIDIA\PerDriverVersion\DXCache",
                        @"NVIDIA\PerDriverVersion\GLCache", @"NVIDIA Corporation\NV_Cache", "D3DSCache", @"NVIDIA\OptixCache" })
                        VisitKnown(Local, p, false, clean, r);
                    VisitKnown(ProgramData, @"NVIDIA Corporation\NV_Cache", false, clean, r);
                    break;
                case "browser": Browsers(clean, r); break;
                case "bin": Recycle(clean, r); break;
                case "disk": Disk(clean, r); break;
                default: throw new ArgumentOutOfRangeException("key");
            }
        }
        catch (Exception ex)
        {
            r.Skipped++;
            r.Note = ex.Message;
        }
        return r;
    }

    private static void VisitKnown(string parent, string relative, bool aged, bool clean, Result r)
    {
        if (String.IsNullOrWhiteSpace(parent) || !Path.IsPathRooted(parent)) return;
        string dir = Path.GetFullPath(Path.Combine(parent, relative));
        if (!SafeDirectory(dir, r)) return;
        Walk(dir, aged ? DateTime.UtcNow.AddDays(-7) : DateTime.MaxValue, clean, r, 0);
    }

    private static bool SafeDirectory(string path, Result r)
    {
        try
        {
            DirectoryInfo info = new DirectoryInfo(path);
            for (; info != null; info = info.Parent)
            {
                FileAttributes flags = File.GetAttributes(info.FullName);
                if ((flags & FileAttributes.ReparsePoint) != 0) { r.Skipped++; return false; }
                if ((flags & FileAttributes.Directory) == 0) return false;
            }
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (UnauthorizedAccessException) { r.Skipped++; return false; }
        catch (IOException) { r.Skipped++; return false; }
    }

    private static void Walk(string dir, DateTime cutoff, bool clean, Result r, int depth)
    {
        if (depth >= 96 || String.Equals(dir, AppDir, StringComparison.OrdinalIgnoreCase))
        { r.Skipped++; return; }
        try
        {
            // Verify and pin every traversed directory. A junction switched into the
            // path between enumeration and opening cannot redirect a deletion.
            using (SafeFileHandle pin = Open(dir, ReadAttributes, ShareRead | ShareWrite))
            {
                HandleInfo directoryInfo;
                if (!Matches(pin, dir, true, out directoryInfo)) { r.Skipped++; return; }
                foreach (FileSystemInfo item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0) { r.Skipped++; continue; }
                    if ((item.Attributes & FileAttributes.Directory) != 0)
                    {
                        Walk(item.FullName, cutoff, clean, r, depth + 1);
                        // Keep structural cache folders. Temp directories can be
                        // removed only by the kernel's empty-directory disposition.
                        if (clean && cutoff != DateTime.MaxValue && item.LastWriteTimeUtc <= cutoff &&
                            !String.Equals(item.FullName, AppDir, StringComparison.OrdinalIgnoreCase))
                            InspectItem(item.FullName, true, cutoff, true, r);
                    }
                    else if (item.LastWriteTimeUtc <= cutoff && item.CreationTimeUtc <= cutoff)
                        InspectItem(item.FullName, false, cutoff, clean, r);
                }
            }
        }
        catch (UnauthorizedAccessException) { r.Skipped++; }
        catch (IOException) { r.Skipped++; }
    }

    private const uint ReadAttributes = 0x80, DeleteAccess = 0x10000, ShareRead = 1, ShareWrite = 2;
    [StructLayout(LayoutKind.Sequential)]
    private struct HandleInfo
    {
        public FileAttributes Attr;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr sa,
        uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder name, uint size, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int type, ref byte info, uint length);
    private static SafeFileHandle Open(string path, uint access, uint share)
    {
        return CreateFileW(path, access, share, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
    }
    private static bool Matches(SafeFileHandle h, string path, bool directory, out HandleInfo info)
    {
        info = new HandleInfo();
        if (h.IsInvalid || !GetFileInformationByHandle(h, out info)) return false;
        if ((info.Attr & FileAttributes.ReparsePoint) != 0 || ((info.Attr & FileAttributes.Directory) != 0) != directory) return false;
        StringBuilder sb = new StringBuilder(Math.Max(512, path.Length + 16));
        uint len = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
        if (len == 0 || len >= sb.Capacity) return false;
        return String.Equals(sb.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase);
    }
    private static long FileTime(System.Runtime.InteropServices.ComTypes.FILETIME time)
    {
        return ((long)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;
    }
    private static void InspectItem(string path, bool directory, DateTime cutoff, bool clean, Result r)
    {
        using (SafeFileHandle file = Open(path, ReadAttributes | (clean ? DeleteAccess : 0), clean ? 0 : 7U))
        {
            HandleInfo info;
            if (!Matches(file, path, directory, out info)) { r.Skipped++; return; }
            if (!directory && info.Links > 1) { r.Skipped++; return; }
            if (cutoff != DateTime.MaxValue && Math.Max(FileTime(info.Created), FileTime(info.Written)) > cutoff.ToFileTimeUtc()) return;
            if (clean)
            {
                byte dispose = 1;
                if (!SetFileInformationByHandle(file, 4, ref dispose, 1))
                {
                    if (!directory || Marshal.GetLastWin32Error() != 145) r.Skipped++;
                    return;
                }
            }
            if (!directory) { r.Files++; r.Bytes += ((long)info.SizeHigh << 32) | info.SizeLow; }
        }
    }

    private static void Browsers(bool clean, Result r)
    {
        string[][] browsers = {
            new[] { @"Google\Chrome\User Data", "chrome" }, new[] { @"Microsoft\Edge\User Data", "msedge" },
            new[] { @"BraveSoftware\Brave-Browser\User Data", "brave" }, new[] { @"Mozilla\Firefox\Profiles", "firefox" }
        };
        if (String.IsNullOrEmpty(Local)) return;
        List<string> active = new List<string>();
        foreach (string[] browser in browsers)
        {
            string dir = Path.Combine(Local, browser[0]);
            if (!SafeDirectory(dir, r)) continue;
            if (clean)
            {
                Process[] processes = Process.GetProcessesByName(browser[1]);
                foreach (Process p in processes) p.Dispose();
                if (processes.Length != 0) { r.Skipped++; active.Add(browser[1]); continue; }
            }
            try
            {
                foreach (string profile in Directory.EnumerateDirectories(dir))
                {
                    bool firefox = browser[1] == "firefox";
                    string name = Path.GetFileName(profile);
                    int index;
                    if (!firefox && name != "Default" && name != "Guest Profile" &&
                        !(name.StartsWith("Profile ", StringComparison.Ordinal) && Int32.TryParse(name.Substring(8), out index))) continue;
                    foreach (string sub in firefox ? new[] { "cache2" } : new[] { "Cache", "Code Cache", "GPUCache" })
                        VisitKnown(profile, sub, false, clean, r);
                }
            }
            catch (UnauthorizedAccessException) { r.Skipped++; }
            catch (IOException) { r.Skipped++; }
        }
        if (active.Count > 0) r.Note = "Close these applications to clear their cache (" + String.Join(", ", active) + ").";
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BinInfo { public int StructSize; public long Bytes, Items; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string path, ref BinInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string path, uint flags);
    private static void Recycle(bool clean, Result r)
    {
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
            BinInfo before = new BinInfo(); before.StructSize = Marshal.SizeOf(before);
            if (SHQueryRecycleBinW(d.Name, ref before) != 0) { r.Skipped++; continue; }
            if (before.Items <= 0) continue;
            if (clean)
            {
                if (SHEmptyRecycleBinW(IntPtr.Zero, d.Name, 7) != 0) { r.Skipped++; continue; }
                BinInfo after = new BinInfo(); after.StructSize = before.StructSize;
                if (SHQueryRecycleBinW(d.Name, ref after) != 0) { r.Skipped++; continue; }
                before.Bytes = Math.Max(0, before.Bytes - after.Bytes);
                before.Items = Math.Max(0, before.Items - after.Items);
            }
            r.Bytes += before.Bytes; r.Files += before.Items;
        }
    }

    private const string CacheRegistry = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches";
    private static RegistryKey Machine()
    {
        return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);
    }
    private static bool Elevated()
    {
        using (WindowsIdentity id = WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }
    public static bool HandleDiskHelper(string[] args)
    {
        if (args.Length != 1 || args[0] != "--native-disk") return false;
        try { Environment.ExitCode = Elevated() ? NativeProfile() : 5; }
        catch { Environment.ExitCode = 1; }
        return true;
    }
    private static int LaunchNative()
    {
        if (Elevated()) return NativeProfile();
        ProcessStartInfo psi = new ProcessStartInfo(Assembly.GetEntryAssembly().Location,
            "--native-disk");
        psi.UseShellExecute = true;
        psi.Verb = "runas";
        try { using (Process p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; } }
        catch (Win32Exception ex) { return ex.NativeErrorCode; }
    }
    private static string NativeError(int code)
    {
        if (code == 1223) return "The administrator prompt was canceled.";
        if (code == 2) return "Disk Cleanup is unavailable on this Windows installation.";
        if (code == 170) return "Disk Cleanup is already running in Xopt.";
        if (code == 1168) return "Windows found no applicable categories for Disk Cleanup.";
        return "Disk Cleanup did not complete successfully (code " + code + ").";
    }
    private static void Disk(bool clean, Result r)
    {
        if (!clean)
        {
            if (!File.Exists(CleanmgrPath())) { r.Skipped++; r.Note = NativeError(2); return; }
            r.Note = "Windows calculates Disk Cleanup space during cleanup.";
            return;
        }
        int code = LaunchNative();
        if (code != 0) { r.Skipped++; r.Note = NativeError(code); }
        else r.Note = "Disk Cleanup finished. Windows does not report bytes freed.";
    }
    private static string CleanmgrPath()
    {
        return Path.Combine(Windows, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32", "cleanmgr.exe");
    }
    private static string Flag(int id) { return "StateFlags" + id.ToString("D4", CultureInfo.InvariantCulture); }
    private static int FreeProfile(RegistryKey handlers)
    {
        HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in handlers.GetSubKeyNames())
            using (RegistryKey h = handlers.OpenSubKey(name))
                if (h != null) used.UnionWith(h.GetValueNames());
        int start = new Random().Next(9000);
        for (int n = 0; n < 9000; n++)
        {
            int id = 1000 + (start + n) % 9000;
            if (!used.Contains(Flag(id))) return id;
        }
        throw new IOException("No Disk Cleanup profile ID is available.");
    }
    private static int Cleanmgr(int id)
    {
        ProcessStartInfo psi = new ProcessStartInfo(CleanmgrPath(),
            "/sagerun:" + id.ToString(CultureInfo.InvariantCulture));
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WindowStyle = ProcessWindowStyle.Hidden;
        psi.WorkingDirectory = Path.GetDirectoryName(CleanmgrPath());
        using (Process p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
    }
    private static int NativeProfile()
    {
        if (!File.Exists(CleanmgrPath())) return 2;
        using (Mutex mutex = new Mutex(false, @"Global\Xopt.NativeDisk.Profile.v1"))
        {
            bool locked;
            try { locked = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { locked = true; }
            if (!locked) return 170;
            try
            {
                using (RegistryKey m = Machine())
                using (RegistryKey handlers = m.OpenSubKey(CacheRegistry))
                {
                    if (handlers == null) return 2;
                    int id = FreeProfile(handlers);
                    string flag = Flag(id);
                    List<string> changed = new List<string>();
                    try
                    {
                        foreach (string cat in handlers.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey h = m.OpenSubKey(CacheRegistry + "\\" + cat, true))
                                {
                                    if (h == null) continue;
                                    h.SetValue(flag, 2, RegistryValueKind.DWord);
                                    changed.Add(cat);
                                }
                            }
                            catch (UnauthorizedAccessException) { continue; }
                            catch (System.Security.SecurityException) { continue; }
                        }
                        return changed.Count == 0 ? 1168 : Cleanmgr(id);
                    }
                    finally
                    {
                        foreach (string cat in changed)
                            using (RegistryKey h = m.OpenSubKey(CacheRegistry + "\\" + cat, true))
                                if (h != null) h.DeleteValue(flag, false);
                    }
                }
            }
            finally { mutex.ReleaseMutex(); }
        }
    }
}
