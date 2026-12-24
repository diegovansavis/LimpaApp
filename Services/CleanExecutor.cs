using System.IO;
using System.Text;
using LimpaApp.Models;
using Microsoft.Win32;

namespace LimpaApp.Services;

public class CleanResult
{
    public int Total { get; set; }
    public int Removed { get; set; }
    public int Failed { get; set; }
    public long FreedBytes { get; set; }
    public string QuarantineDir { get; set; } = "";
    public List<string> Errors { get; set; } = new();
}

public static class CleanExecutor
{
    public static string Sanitize(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name)
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        string s = sb.ToString().Trim('_');
        if (s.Length > 40) s = s[..40];
        return s.Length == 0 ? "app" : s;
    }

    private static string HiveName(RegistryHive h) => h == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";

    private static string PhysicalRegPath(RegTarget t)
    {
        string sub = t.SubKeyPath.Trim('\\');
        if (t.View == RegistryView.Registry32 && sub.StartsWith("SOFTWARE\\", StringComparison.OrdinalIgnoreCase) &&
            !sub.StartsWith("SOFTWARE\\WOW6432Node", StringComparison.OrdinalIgnoreCase))
            sub = "SOFTWARE\\WOW6432Node" + sub["SOFTWARE".Length..];
        return HiveName(t.Hive) + "\\" + sub;
    }

    public static Task<CleanResult> ExecuteAsync(List<LeftoverItem> allItems, AppInfo app, IProgress<string>? progress)
        => Task.Run(() => Execute(allItems, app, progress));

    private static CleanResult Execute(List<LeftoverItem> allItems, AppInfo app, IProgress<string>? progress)
    {
        var res = new CleanResult();
        var selected = allItems.Where(i => i.Selected).ToList();
        res.Total = selected.Count;
        string qdir = Path.Combine(Logger.QuarantineDir, $"{DateTime.Now:yyyyMMdd-HHmmss}_{Sanitize(app.Name)}");
        try
        {
            Directory.CreateDirectory(qdir);
            Directory.CreateDirectory(Path.Combine(qdir, "files"));
            Directory.CreateDirectory(Path.Combine(qdir, "reg"));
            Directory.CreateDirectory(Path.Combine(qdir, "tasks"));
        }
        catch (Exception ex)
        {
            res.Errors.Add("Não foi possível criar a pasta de quarentena: " + ex.Message);
            res.Failed = selected.Count;
            return res;
        }
        res.QuarantineDir = qdir;
        Logger.StartSession("limpeza");
        Logger.Log($"=== Limpeza profunda: {app.Name} | {selected.Count} itens | quarentena: {qdir} ===");

        var manifest = new StringBuilder();
        manifest.AppendLine("LimpaApp - registro de limpeza (para restaurar, mova os itens de 'files' de volta ao caminho original e importe os .reg de 'reg')");
        manifest.AppendLine($"Programa: {app.Name} | Fabricante: {app.Publisher} | Versao: {app.Version}");
        manifest.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        manifest.AppendLine(new string('-', 70));

        int n = 0;
        foreach (var it in selected)
        {
            n++;
            progress?.Report($"[{n}/{selected.Count}] {Shorten(it.Display)}");
            bool ok = false; string err = "";
            try
            {
                switch (it.Kind)
                {
                    case LeftoverKind.Folder:
                    case LeftoverKind.File:
                    case LeftoverKind.Shortcut:
                        (ok, err) = MovePath(it, qdir, manifest);
                        break;
                    case LeftoverKind.RegistryKey:
                        (ok, err) = DeleteRegistryKey(it, qdir, manifest);
                        break;
                    case LeftoverKind.RegistryValue:
                        (ok, err) = DeleteRegistryValue(it, qdir, manifest);
                        break;
                    case LeftoverKind.Service:
                        (ok, err) = DeleteService(it, qdir, manifest);
                        break;
                    case LeftoverKind.ScheduledTask:
                        (ok, err) = DeleteTask(it, qdir, manifest);
                        break;
                }
            }
            catch (Exception ex) { err = ex.Message; ok = false; }

            if (ok)
            {
                res.Removed++;
                res.FreedBytes += Math.Max(0, it.SizeBytes);
                Logger.Log($"[OK] {it.Kind}: {it.Display}");
                manifest.AppendLine($"[OK]   {it.Kind,-14} {it.Display}");
            }
            else
            {
                res.Failed++;
                res.Errors.Add($"{it.Display}: {err}");
                Logger.Log($"[FALHA] {it.Kind}: {it.Display} -> {err}");
                manifest.AppendLine($"[FALHA] {it.Kind,-14} {it.Display} -> {err}");
            }
        }

        try
        {
            File.WriteAllText(Path.Combine(qdir, "manifest.txt"), manifest.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(qdir, "Como restaurar.txt"),
                "LimpaApp - Quarentena\r\n" +
                "=========================\r\n\r\n" +
                "Os arquivos e pastas removidos foram MOVIDOS para a subpasta 'files' deste diretorio,\r\n" +
                "mantendo a mesma estrutura de caminhos (ex.: files\\C\\Program Files\\Programa).\r\n" +
                "Para restaurar, mova ou copie o item de volta ao caminho original.\r\n\r\n" +
                "As chaves de registro removidas foram exportadas para a subpasta 'reg' (.reg).\r\n" +
                "Clique duas vezes no .reg para reimportar (ou use 'reg import arquivo.reg').\r\n\r\n" +
                "Tarefas agendadas removidas foram copiadas para 'tasks'.\r\n" +
                "O arquivo manifest.txt lista tudo o que foi feito.\r\n", new UTF8Encoding(false));
        }
        catch { }

        Logger.Log($"=== Limpeza concluida: removidos={res.Removed} falhas={res.Failed} liberado={Fmt.Bytes(res.FreedBytes)} ===");
        return res;
    }

    private static string Shorten(string s) => s.Length <= 70 ? s : "…" + s[^69..];

    private static (bool ok, string err) MovePath(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        string? path = it.Payload as string;
        if (string.IsNullOrWhiteSpace(path)) return (false, "caminho invalido");
        string full = Path.GetFullPath(path);
        if (!Directory.Exists(full) && !File.Exists(full)) return (false, "nao existe mais");
        // protecao: nunca mover raizes ou pastas críticas
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        if (string.Equals(full.TrimEnd('\\'), win, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(full.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(full.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(full.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(full.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(full.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(full.TrimEnd('\\'), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            full.Length <= 3)
            return (false, "caminho protegido");

        string root = Path.GetPathRoot(full) ?? "C:\\";
        string rest = full[root.Length..].TrimStart('\\');
        string dest = Path.Combine(qdir, "files", root.Replace(":", "").TrimEnd('\\'), rest);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (Directory.Exists(dest) || File.Exists(dest)) return (false, "ja existe na quarentena");
            if (Directory.Exists(full)) Directory.Move(full, dest);
            else File.Move(full, dest);
            manifest.AppendLine($"       origem: {full}");
            manifest.AppendLine($"       quarentena: {dest}");
            return (true, "");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool ok, string err) DeleteRegistryKey(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        if (it.Payload is not RegTarget t) return (false, "target invalido");
        string phys = PhysicalRegPath(t);
        string file = Path.Combine(qdir, "reg", $"key_{Guid.NewGuid():N}.reg".Replace("-", ""));
        var (ex, outp) = ShellUtil.Run(ShellUtil.SystemExe("reg.exe"), $"export \"{phys}\" \"{file}\" /y", 30000);
        if (ex != 0) Logger.Log($"reg export aviso ({phys}): exit={ex} {outp}");
        try
        {
            using var bk = RegistryKey.OpenBaseKey(t.Hive, t.View);
            bk.DeleteSubKeyTree(t.SubKeyPath.TrimEnd('\\'), false);
            manifest.AppendLine($"       chave: {phys}");
            if (File.Exists(file)) manifest.AppendLine($"       backup: {file}");
            return (true, "");
        }
        catch (Exception e) { return (false, e.Message); }
    }

    private static (bool ok, string err) DeleteRegistryValue(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        if (it.Payload is not RegTarget t || string.IsNullOrEmpty(t.ValueName)) return (false, "target invalido");
        string phys = PhysicalRegPath(t);
        string file = Path.Combine(qdir, "reg", $"value_{Guid.NewGuid():N}.reg".Replace("-", ""));
        var (ex, outp) = ShellUtil.Run(ShellUtil.SystemExe("reg.exe"), $"export \"{phys}\" \"{file}\" /y", 30000);
        if (ex != 0) Logger.Log($"reg export aviso ({phys}): exit={ex} {outp}");
        try
        {
            using var bk = RegistryKey.OpenBaseKey(t.Hive, t.View);
            using var k = bk.OpenSubKey(t.SubKeyPath, true);
            if (k == null) return (false, "chave nao encontrada");
            string? cur = k.GetValue(t.ValueName) as string;
            k.DeleteValue(t.ValueName, false);
            manifest.AppendLine($"       valor: {phys} -> {t.ValueName} (dado: {cur})");
            if (File.Exists(file)) manifest.AppendLine($"       backup: {file}");
            return (true, "");
        }
        catch (Exception e) { return (false, e.Message); }
    }

    private static (bool ok, string err) DeleteService(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        string? name = it.Payload as string;
        if (string.IsNullOrWhiteSpace(name)) return (false, "servico invalido");
        // backup do registro do servico
        string file = Path.Combine(qdir, "reg", $"service_{name}.reg");
        ShellUtil.Run(ShellUtil.SystemExe("reg.exe"), $"export \"HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet\\Services\\{name}\" \"{file}\" /y", 30000);

        string sc = ShellUtil.SystemExe("sc.exe");
        ShellUtil.Run(sc, $"stop \"{name}\"", 20000);
        Thread.Sleep(1500);
        var (ex, outp) = ShellUtil.Run(sc, $"delete \"{name}\"", 20000);
        manifest.AppendLine($"       servico: {name} (sc delete exit={ex})");
        if (File.Exists(file)) manifest.AppendLine($"       backup: {file}");
        // verifica se chave ainda existe
        using var bk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        bool still = bk.OpenSubKey($"SYSTEM\\CurrentControlSet\\Services\\{name}") != null;
        if (!still) return (true, "");
        // sc delete marca para remocao no proximo boot (exit 1072) -> considera ok
        if (ex == 1072 || outp.Contains("1072")) return (true, "");
        return (false, $"sc delete exit={ex}: {outp}");
    }

    private static (bool ok, string err) DeleteTask(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        string? name = it.Payload as string;
        if (string.IsNullOrWhiteSpace(name)) return (false, "tarefa invalida");
        string xmlSrc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks", name.TrimStart('\\'));
        try
        {
            if (File.Exists(xmlSrc))
            {
                string safe = name.TrimStart('\\').Replace('\\', '_');
                string dest = Path.Combine(qdir, "tasks", safe + ".xml");
                File.Copy(xmlSrc, dest, true);
            }
        }
        catch { }
        var (ex, outp) = ShellUtil.Run(ShellUtil.SystemExe("schtasks.exe"), $"/delete /tn \"{name}\" /f", 20000);
        manifest.AppendLine($"       tarefa: {name} (schtasks exit={ex})");
        if (ex == 0) return (true, "");
        return (false, $"schtasks exit={ex}: {outp}");
    }
}
