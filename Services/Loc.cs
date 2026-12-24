using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace LimpaApp.Services;

public static class Loc
{
    public static string Lang { get; } = Detect();

    public static bool IsPt => Lang == "pt";

    private static string Detect()
    {
        string? env = Environment.GetEnvironmentVariable("LIMPAAPP_LANG");
        if (!string.IsNullOrWhiteSpace(env))
        {
            string e = env.Trim().ToLowerInvariant();
            if (e.StartsWith("pt", StringComparison.Ordinal)) return "pt";
            if (e.StartsWith("es", StringComparison.Ordinal)) return "es";
            if (e.StartsWith("en", StringComparison.Ordinal)) return "en";
        }
        foreach (var c in new[] { CultureInfo.CurrentUICulture, CultureInfo.InstalledUICulture })
        {
            switch ((c.TwoLetterISOLanguageName ?? "").ToLowerInvariant())
            {
                case "pt": return "pt";
                case "es": return "es";
                case "en": return "en";
            }
        }
        return "en";
    }

    public static string T(string pt)
    {
        if (Lang == "pt") return pt;
        var dict = Lang == "es" ? LocStrings.Es : LocStrings.En;
        return dict.TryGetValue(NormKey(pt), out var v) ? v : pt;
    }

    public static string F(string pt, params object?[] args)
        => string.Format(CultureInfo.CurrentCulture, T(pt), args);

    internal static string NormKey(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    public static void ApplyTo(DependencyObject root)
    {
        if (Lang == "pt" || root == null) return;
        if (root is Window w && !string.IsNullOrEmpty(w.Title)) w.Title = T(w.Title);
        if (root is FrameworkElement fe && fe.ToolTip is string tt) fe.ToolTip = T(tt);
        switch (root)
        {
            case TextBlock tb when !string.IsNullOrEmpty(tb.Text): tb.Text = T(tb.Text); break;
            case ContentControl cc when cc.Content is string cs && cs.Length > 0: cc.Content = T(cs); break;
            case Run r when !string.IsNullOrEmpty(r.Text): r.Text = T(r.Text); break;
        }
        bool any = false;
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d) { any = true; ApplyTo(d); }
        }
        if (!any)
        {
            DependencyObject? single = root switch
            {
                ContentControl c2 => c2.Content as DependencyObject,
                Decorator dec => dec.Child,
                _ => null
            };
            if (single != null) ApplyTo(single);
        }
    }
}
