using System;
using System.IO;
using System.Reflection;

class EngineCheck
{
    static Result Visit(string root, bool clean)
    {
        Result r = new Result();
        typeof(Engine).GetMethod("VisitKnown", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] {root, "Temp", true, clean, r});
        return r;
    }
    static void Main()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-" + Guid.NewGuid().ToString("N"));
        string temp = Directory.CreateDirectory(Path.Combine(root, "Temp")).FullName;
        string sub = Directory.CreateDirectory(Path.Combine(temp, "sub")).FullName;
        string keep = Path.Combine(sub, "current.txt"), old = Path.Combine(sub, "eligible.txt"), busy = Path.Combine(temp, "locked.txt");
        File.WriteAllText(old, "eligible"); File.WriteAllText(keep, "current"); File.WriteAllText(busy, "locked");
        foreach(string path in new[] {old, busy})
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-9));
            File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-9));
        }
        Result scan = Visit(root, false);
        if (scan.Files != 2 || scan.Bytes != 14 || !File.Exists(old)) throw new Exception("scan " + scan.Files + ", " + scan.Bytes + ", " + scan.Skipped);
        using(FileStream held = File.Open(busy, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Result r = Visit(root, true);
            if (r.Files != 1 || r.Bytes != 8 || r.Skipped != 1 || !File.Exists(keep) || File.Exists(old) || !File.Exists(busy))
                throw new Exception("cleanup " + r.Files + ", " + r.Bytes + ", " + r.Skipped);
        }
        Result retry = Visit(root, true);
        if (retry.Files != 1 || retry.Bytes != 6 || File.Exists(busy)) throw new Exception("retry");
        Result empty = Visit(root, true);
        if (empty.Files != 0 || empty.Skipped != 0 || !File.Exists(keep)) throw new Exception("idempotence");
        Console.WriteLine("PASS scan, eligibility, locked, retry, idempotence.");
        foreach(string key in Engine.Keys)
        {
            Result r = Engine.Run(key, false);
            Console.WriteLine(key + " read-only: " + r.Files + " files; " + r.Bytes + " bytes; " + r.Skipped + " skipped. " + r.Note);
        }
    }
}
