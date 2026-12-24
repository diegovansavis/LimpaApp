using System.Globalization;
using System.Text;

namespace LimpaApp.Services;

public static class TextUtil
{
    public static string StripDiacritics(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static string Norm(string? s) => StripDiacritics((s ?? "").ToLowerInvariant()).Trim();

    private static readonly HashSet<string> BaseStops = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "win", "win32", "win64", "update", "updater", "updates", "the", "for", "and", "with", "plus",
        "version", "portable", "x64", "x86", "x32", "amd64", "arm64", "bit", "bits", "32", "64", "pt", "br", "ptbr", "en", "us",
        "setup", "installer", "install", "uninstall", "uninstaller", "launcher", "service", "services", "driver", "drivers",
        "tool", "tools", "utility", "utilities", "suite", "app", "apps", "application", "program", "programs",
        "edition", "home", "student", "personal", "professional", "premium", "free", "full", "final", "official", "oficial",
        "inc", "llc", "ltd", "ltda", "corp", "corporation", "gmbh", "company", "limited", "technologies", "technology",
        "software", "systems", "system", "group", "brasil", "brazil", "do", "da", "de", "para", "com", "sem", "dos", "das", "e", "em",
        "new", "novo", "nova", "beta", "alpha", "rc", "preview", "desktop", "pc", "versao", "release", "stable", "online", "offline"
    };

    private static readonly HashSet<string> NameExtraStops = new(StringComparer.OrdinalIgnoreCase)
    {
        "player", "reader", "client", "manager", "center", "centre", "control", "panel", "studio", "media", "helper", "host",
        "runtime", "redistributable", "redist", "visual", "graphics", "audio", "network", "internet", "browser", "security",
        "antivirus", "cleaner", "booster", "monitor", "benchmark", "bench", "edition", "classic", "legacy", "modern", "pro"
    };

    public static List<string> NameTokens(string? name)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(name)) return result;
        // remove conteudo entre parenteses e sufixos de versao
        string s = System.Text.RegularExpressions.Regex.Replace(name, @"\([^)]*\)|\[[^\]]*\]", " ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\b(v|ver|versao|version)?\s*\d+(\.\d+)+[a-z0-9]*\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var raw in System.Text.RegularExpressions.Regex.Split(s, @"[^A-Za-z0-9]+"))
        {
            string t = raw.Trim();
            if (t.Length < 4) continue;
            if (t.All(char.IsDigit)) continue;
            string n = t.ToLowerInvariant();
            if (BaseStops.Contains(n) || NameExtraStops.Contains(n)) continue;
            if (!result.Contains(n)) result.Add(n);
        }
        // nomes colados tipo "StartAllBack" -> tambem tenta o proprio token (ja incluso)
        return result;
    }

    public static List<string> PublisherTokens(string? publisher)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(publisher)) return result;
        foreach (var raw in System.Text.RegularExpressions.Regex.Split(publisher, @"[^A-Za-z0-9]+"))
        {
            string t = raw.Trim();
            if (t.Length < 4 || t.All(char.IsDigit)) continue;
            string n = t.ToLowerInvariant();
            if (BaseStops.Contains(n)) continue;
            if (!result.Contains(n)) result.Add(n);
        }
        return result;
    }

    /// <summary>Tokens de pasta/chave: mais permissivos, sem os stops de categoria.</summary>
    public static List<string> FolderTokens(string? name)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(name)) return result;
        foreach (var raw in System.Text.RegularExpressions.Regex.Split(name, @"[^A-Za-z0-9]+"))
        {
            string t = raw.Trim();
            if (t.Length < 4 || t.All(char.IsDigit)) continue;
            string n = t.ToLowerInvariant();
            if (BaseStops.Contains(n)) continue;
            if (!result.Contains(n)) result.Add(n);
        }
        return result;
    }

    /// <summary>Verifica se um nome de pasta/arquivo contem algum dos tokens.</summary>
    public static bool MatchesAny(string candidateName, IEnumerable<string> tokens)
    {
        string n = Norm(candidateName);
        if (n.Length < 3) return false;
        foreach (var t in tokens)
        {
            if (t.Length < 4) continue;
            if (n.Contains(t)) return true;
        }
        return false;
    }
}
