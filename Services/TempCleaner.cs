using System.IO;
using System.Runtime.InteropServices;
using LimpaApp.Models;

namespace LimpaApp.Services;

public class TempEntry
{
    public string Path { get; set; } = "";
    public bool IsDir { get; set; }
    public long Size { get; set; }
}

public class TempScanResult
{
    public List<TempEntry> Entries { get; set; } = new();
    public long TotalBytes { get; set; }
    public long RecycleBinItems { get; set; }
    public long RecycleBinBytes { get; set; }
    public string Error { get; set; } = "";
}

public class TempCleanResult
{
    public int Deleted { get; set; }
    public int Skipped { get; set; }
    public long FreedBytes { get; set; }
    public bool RecycleBinEmptied { get; set; }
    public long RecycleBinItems { get; set; }
    public long RecycleBinBytes { get; set; }
}

public static class TempCleaner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    public static (long items, long bytes) QueryRecycleBin()
    {
        long items = 0, bytes = 0;
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
                    if (SHQueryRecycleBin(d.RootDirectory.FullName, ref info) == 0)
                    {
                        items += info.i64NumItems;
                        bytes += info.i64Size;
                    }
                }
                catch { }
            }
        }
        catch { }
        return (items, bytes);
    }

    public static bool EmptyRecycleBin()
    {
        try
        {
            // NOCONFIRMATION | NOPROGRESSUI | NOSOUND
            int hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
            if (hr == 0) return true;
            // E_UNEXPECTED costuma ocorrer quando a lixeira ja esta vazia
            return QueryRecycleBin().items == 0;
        }
        catch { return false; }
    }

    private static IEnumerable<string> TempDirs()
    {
        var list = new List<string>();
        try { list.Add(Path.GetTempPath().TrimEnd('\\')); } catch { }
        try
        {
            string wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
            if (!list.Contains(wt, StringComparer.OrdinalIgnoreCase)) list.Add(wt);
        }
        catch { }
        return list;
    }

    public static TempScanResult Scan()
    {
        var res = new TempScanResult();
        Logger.StartSession("temp-scan");
        foreach (string t in TempDirs())
        {
            if (!Directory.Exists(t)) continue;
            Logger.Log("temp scan: " + t);
            string[] dirs = Array.Empty<string>(), files = Array.Empty<string>();
            try { dirs = Directory.GetDirectories(t); } catch (Exception ex) { res.Error += ex.Message + " "; }
            try { files = Directory.GetFiles(t); } catch { }
            foreach (string d in dirs)
            {
                try
                {
                    long sz = ProgramScanner.ComputeFolderSize(d);
                    res.Entries.Add(new TempEntry { Path = d, IsDir = true, Size = sz });
                    res.TotalBytes += sz;
                }
                catch { }
            }
            foreach (string f in files)
            {
                try
                {
                    long sz = new FileInfo(f).Length;
                    res.Entries.Add(new TempEntry { Path = f, IsDir = false, Size = sz });
                    res.TotalBytes += sz;
                }
                catch { }
            }
        }
        res.Entries = res.Entries.OrderByDescending(e => e.Size).ToList();
        try
        {
            var (items, bytes) = QueryRecycleBin();
            res.RecycleBinItems = items;
            res.RecycleBinBytes = bytes;
        }
        catch { }
        Logger.Log($"temp scan: {res.Entries.Count} itens, {Fmt.Bytes(res.TotalBytes)} | lixeira: {res.RecycleBinItems} itens, {Fmt.Bytes(res.RecycleBinBytes)}");
        return res;
    }

    public static Task<TempCleanResult> CleanAsync(IEnumerable<TempEntry> entries, bool emptyRecycleBin, IProgress<string>? progress)
        => Task.Run(() => Clean(entries, emptyRecycleBin, progress));

    private static TempCleanResult Clean(IEnumerable<TempEntry> entries, bool emptyRecycleBin, IProgress<string>? progress)
    {
        Logger.StartSession("temp-clean");
        var res = new TempCleanResult();
        var list = entries.ToList();
        int n = 0;
        foreach (var e in list)
        {
            n++;
            if (n % 5 == 0 || n == list.Count) progress?.Report(Loc.F("Limpando {0} de {1}...", n, list.Count));
            try
            {
                if (e.IsDir)
                {
                    if (!Directory.Exists(e.Path)) continue;
                    ClearReadOnly(e.Path);
                    Directory.Delete(e.Path, true);
                    res.Deleted++;
                    res.FreedBytes += e.Size;
                    Logger.Log($"[temp OK] dir {e.Path} ({Fmt.Bytes(e.Size)})");
                }
                else
                {
                    if (!File.Exists(e.Path)) continue;
                    var fi = new FileInfo(e.Path);
                    if (fi.IsReadOnly) fi.IsReadOnly = false;
                    fi.Delete();
                    res.Deleted++;
                    res.FreedBytes += e.Size;
                    Logger.Log($"[temp OK] file {e.Path} ({Fmt.Bytes(e.Size)})");
                }
            }
            catch
            {
                res.Skipped++;
            }
        }
        if (emptyRecycleBin)
        {
            progress?.Report(Loc.T("Esvaziando a Lixeira..."));
            var (items, bytes) = QueryRecycleBin();
            res.RecycleBinItems = items;
            res.RecycleBinBytes = bytes;
            res.RecycleBinEmptied = EmptyRecycleBin();
            if (!res.RecycleBinEmptied && QueryRecycleBin().items == 0) res.RecycleBinEmptied = true;
            if (res.RecycleBinEmptied)
            {
                res.FreedBytes += bytes;
                Logger.Log($"[lixeira OK] {items} itens, {Fmt.Bytes(bytes)}");
            }
            else Logger.Log("[lixeira FALHA] nao foi possivel esvaziar a lixeira");
        }
        Logger.Log($"temp clean: removidos={res.Deleted} ignorados={res.Skipped} liberado={Fmt.Bytes(res.FreedBytes)} lixeira={(res.RecycleBinEmptied ? "esvaziada" : "nao")}");
        return res;
    }

    private static void ClearReadOnly(string dir)
    {
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { var fi = new FileInfo(f); if (fi.IsReadOnly) fi.IsReadOnly = false; } catch { }
            }
        }
        catch { }
    }
}
