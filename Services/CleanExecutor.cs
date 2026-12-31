using System.Diagnostics;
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

        var manifest = new StringBuilder();
        manifest.AppendLine("LimpaApp - registro de limpeza (para restaurar, mova os itens de 'files' de volta ao caminho original e importe os .reg de 'reg')");
        manifest.AppendLine($"Programa: {app.Name} | Fabricante: {app.Publisher} | Versao: {app.Version}");
        manifest.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        manifest.AppendLine(new string('-', 70));

        // 1) encerra os processos do programa (e do updater) para liberar
        //    os arquivos em uso antes de tentar remover qualquer pasta.
        progress?.Report(Loc.T("Encerrando processos relacionados..."));
        KillAppProcesses(selected, app, manifest);

        // 2) servicos/tarefas/inicializacao primeiro (podem relancar o
        //    programa), arquivos depois, chaves de registro por ultimo.
        static int Priority(LeftoverItem i) => i.Kind switch
        {
            LeftoverKind.Service => 0,
            LeftoverKind.ScheduledTask => 1,
            LeftoverKind.RegistryValue => 2,
            LeftoverKind.Folder or LeftoverKind.File or LeftoverKind.Shortcut => 3,
            _ => 4
        };
        var ordered = selected.OrderBy(Priority).ToList();

        int n = 0;
        foreach (var it in ordered)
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
                        (ok, err) = MovePath(it, qdir, manifest, selected, app);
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

        if (res.Failed > 0) Logger.Log($"limpeza com falhas: {res.Failed} de {res.Total} itens nao removidos");
        return res;
    }

    private static string Shorten(string s) => s.Length <= 70 ? s : "…" + s[^69..];

    // ============ PROCESSOS ============
    private static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
        "svchost", "dwm", "explorer", "fontdrvhost", "conhost", "audiodg", "spoolsv", "searchindexer",
        "limpaapp", "msmpeng", "securityhealthservice", "sihost", "taskhostw", "ctfmon", "runtimebroker"
    };

    /// <summary>
    /// Encerra processos cujo executavel esta dentro das pastas que serao
    /// removidas (ou da pasta de instalacao). Sem isso, um updater aberto
    /// trava a pasta inteira e a limpeza falha.
    /// </summary>
    private static int KillAppProcesses(List<LeftoverItem> selected, AppInfo app, StringBuilder manifest)
    {
        var dirs = new List<string>();
        string installLoc = ProgramScanner.CleanPath(app.InstallLocation);
        if (installLoc.Length > 3) dirs.Add(installLoc.TrimEnd('\\'));
        foreach (var it in selected)
            if (it.Kind is LeftoverKind.Folder or LeftoverKind.File && it.Payload is string path && path.Length > 3)
                dirs.Add(Path.GetFullPath(path).TrimEnd('\\'));
        dirs = dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (dirs.Count == 0) return 0;

        var nameTokens = TextUtil.NameTokens(app.Name);
        int killed = 0;
        int selfPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == selfPid) continue;
                string pname = proc.ProcessName;
                if (ProtectedProcesses.Contains(pname)) continue;
                string? exe = null;
                try { exe = proc.MainModule?.FileName; } catch { }
                bool hit = false;
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    string fullExe = Path.GetFullPath(exe);
                    hit = dirs.Any(d => fullExe.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(fullExe, d, StringComparison.OrdinalIgnoreCase));
                }
                if (!hit && string.IsNullOrWhiteSpace(exe))
                {
                    // sem acesso ao caminho (processo elevado): so encerra se o
                    // nome do processo for o nome do programa, sem chute.
                    string np = TextUtil.Norm(pname);
                    hit = nameTokens.Any(t => np == t || np.StartsWith(t + "-") || np.StartsWith(t + "_"));
                }
                if (!hit) continue;
                manifest.AppendLine($"[processo encerrado] {pname} (pid {proc.Id})");
                try { proc.Kill(entireProcessTree: true); } catch { try { proc.Kill(); } catch { } }
                try { proc.WaitForExit(5000); } catch { }
                killed++;
            }
            catch { }
            finally { try { proc.Dispose(); } catch { } }
        }
        if (killed > 0) Thread.Sleep(800); // tempo para o Windows liberar os arquivos
        return killed;
    }

    private static void ClearReadOnly(string full)
    {
        try
        {
            if (File.Exists(full))
            {
                var a = File.GetAttributes(full);
                if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(full, a & ~FileAttributes.ReadOnly);
                return;
            }
            if (!Directory.Exists(full)) return;
            foreach (string f in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                }
                catch { }
            }
            foreach (string d in Directory.EnumerateDirectories(full, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var a = File.GetAttributes(d);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(d, a & ~FileAttributes.ReadOnly);
                }
                catch { }
            }
            try
            {
                var a = File.GetAttributes(full);
                if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(full, a & ~FileAttributes.ReadOnly);
            }
            catch { }
        }
        catch { }
    }

    /// <summary>Apaga a arvore tentando de novo; true se a pasta sumiu.</summary>
    private static bool DeleteTreeRobust(string full)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!Directory.Exists(full) && !File.Exists(full)) return true;
            ClearReadOnly(full);
            try
            {
                if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
                else if (File.Exists(full)) File.Delete(full);
            }
            catch { }
            if (!Directory.Exists(full) && !File.Exists(full)) return true;
            Thread.Sleep(700);
        }
        return !Directory.Exists(full) && !File.Exists(full);
    }

    /// <summary>
    /// Move a pasta para a quarentena. Se o Move falhar (outro disco, arquivo
    /// em uso, destino parcial de uma tentativa anterior), copia o que falta
    /// e apaga a origem. So devolve sucesso se a origem sumiu de verdade.
    /// </summary>
    private static bool MoveDirectoryRobust(string full, string dest, out string err)
    {
        err = "";
        if (!Directory.Exists(dest))
        {
            try { Directory.Move(full, dest); }
            catch (Exception ex) { err = ex.Message; }
            if (!Directory.Exists(full)) return true;
        }
        // copia o que ainda nao esta na quarentena e apaga a origem
        try
        {
            Directory.CreateDirectory(dest);
            foreach (string d in Directory.EnumerateDirectories(full, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(full, d)));
            foreach (string f in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(dest, Path.GetRelativePath(full, f));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target) && new FileInfo(target).Length == new FileInfo(f).Length) continue;
                ClearReadOnly(target);
                File.Copy(f, target, overwrite: true);
            }
        }
        catch (Exception ex) { err = ex.Message; }
        if (DeleteTreeRobust(full)) return true;
        if (err.Length == 0) err = "arquivos em uso ou sem permissão";
        return false;
    }

    private static (bool ok, string err) MovePath(LeftoverItem it, string qdir, StringBuilder manifest, List<LeftoverItem> selected, AppInfo app)
    {
        string? path = it.Payload as string;
        if (string.IsNullOrWhiteSpace(path)) return (false, "caminho invalido");
        string full = Path.GetFullPath(path);
        if (!Directory.Exists(full) && !File.Exists(full)) return (true, ""); // ja sumiu: objetivo alcancado
        // protecao: nunca mover quarentena do LimpaApp, Downloads,
        // Documentos, pastas pessoais, raizes ou pastas criticas do Windows
        if (!LeftoverScanner.IsSafeToMove(full, it.Kind))
            return (false, "caminho protegido");

        string root = Path.GetPathRoot(full) ?? "C:\\";
        string rest = full[root.Length..].TrimStart('\\');
        string dest = Path.Combine(qdir, "files", root.Replace(":", "").TrimEnd('\\'), rest);
        string err = "";
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                ClearReadOnly(full);
                bool ok;
                if (Directory.Exists(full))
                {
                    ok = MoveDirectoryRobust(full, dest, out err);
                }
                else
                {
                    ClearReadOnly(dest);
                    File.Move(full, dest, overwrite: true);
                    ok = !File.Exists(full);
                    if (!ok) err = "arquivo em uso ou sem permissão";
                }
                if (ok)
                {
                    manifest.AppendLine($"       origem: {full}");
                    manifest.AppendLine($"       quarentena: {dest}");
                    return (true, "");
                }
            }
            catch (Exception ex) { err = ex.Message; }
            if (attempt < 3)
            {
                // algo relancou o programa ou segurou o arquivo: encerra de
                // novo e tenta outra vez, em vez de desistir na primeira.
                KillAppProcesses(selected, app, manifest);
                Thread.Sleep(700);
            }
        }
        return (false, err.Length > 0 ? err : "não foi possível remover");
    }

    private static bool IsProtectedRegistryTarget(RegTarget t)
    {
        string sub = t.SubKeyPath.Trim('\\');
        if (sub.Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase)) return true;
        if (sub.StartsWith("SOFTWARE\\LimpaApp", StringComparison.OrdinalIgnoreCase)) return true;
        if (sub.Equals("SOFTWARE\\Microsoft", StringComparison.OrdinalIgnoreCase)) return true;
        if (sub.StartsWith("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall", StringComparison.OrdinalIgnoreCase)) return false;
        if (sub.StartsWith("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths", StringComparison.OrdinalIgnoreCase)) return false;
        if (sub.StartsWith("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", StringComparison.OrdinalIgnoreCase)) return false;
        if (sub.StartsWith("SOFTWARE\\Microsoft\\", StringComparison.OrdinalIgnoreCase))
        {
            // SOFTWARE\Microsoft\<Programa> pode sair; as chaves do
            // proprio Windows dentro dela, nunca.
            string first = sub["SOFTWARE\\Microsoft\\".Length..].Split('\\')[0];
            return first.Equals("Windows", StringComparison.OrdinalIgnoreCase) ||
                   first.Equals("Windows NT", StringComparison.OrdinalIgnoreCase) ||
                   first.Equals("Policies", StringComparison.OrdinalIgnoreCase) ||
                   first.Equals("Cryptography", StringComparison.OrdinalIgnoreCase) ||
                   first.Equals("SystemCertificates", StringComparison.OrdinalIgnoreCase);
        }
        if (sub.StartsWith("SYSTEM\\", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static (bool ok, string err) DeleteRegistryKey(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        if (it.Payload is not RegTarget t) return (false, "target invalido");
        if (IsProtectedRegistryTarget(t)) return (false, "chave protegida");
        string phys = PhysicalRegPath(t);
        string file = Path.Combine(qdir, "reg", $"key_{Guid.NewGuid():N}.reg".Replace("-", ""));
        var (ex, outp) = ShellUtil.Run(ShellUtil.SystemExe("reg.exe"), $"export \"{phys}\" \"{file}\" /y", 30000);
        if (ex != 0) Logger.Log($"reg export aviso ({phys}): exit={ex} {outp}");
        try
        {
            using var bk = RegistryKey.OpenBaseKey(t.Hive, t.View);
            bk.DeleteSubKeyTree(t.SubKeyPath.TrimEnd('\\'), false);
            using (var check = bk.OpenSubKey(t.SubKeyPath.TrimEnd('\\')))
                if (check != null) return (false, "chave continua no registro (sem permissão?)");
            manifest.AppendLine($"       chave: {phys}");
            if (File.Exists(file)) manifest.AppendLine($"       backup: {file}");
            return (true, "");
        }
        catch (Exception e) { return (false, e.Message); }
    }

    private static (bool ok, string err) DeleteRegistryValue(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        if (it.Payload is not RegTarget t || string.IsNullOrEmpty(t.ValueName)) return (false, "target invalido");
        if (IsProtectedRegistryTarget(t)) return (false, "chave protegida");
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
            if (k.GetValue(t.ValueName) != null) return (false, "valor continua no registro (sem permissão?)");
            manifest.AppendLine($"       valor: {phys} -> {t.ValueName} (dado: {cur})");
            if (File.Exists(file)) manifest.AppendLine($"       backup: {file}");
            return (true, "");
        }
        catch (Exception e) { return (false, e.Message); }
    }

    private static (bool ok, string err) DeleteService(LeftoverItem it, string qdir, StringBuilder manifest)
    {
        string? name = it.Payload as string;
        if (string.IsNullOrWhiteSpace(name) || name.Equals("LimpaApp", StringComparison.OrdinalIgnoreCase)) return (false, "servico invalido");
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
