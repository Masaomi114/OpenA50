using System.Globalization;

namespace OpenA50;

/// <summary>
/// Language switch for every user-facing string in the C# side (tray menu, notifications, diagnostic events,
/// error messages). Strings are written as pairs: <c>L.T("中文", "English")</c>.
/// The web UI has its own copy of the same idea (web/js/i18n.js) and gets the language from the state.
/// Diagnostic events are stored in the language that was active when they happened.
/// </summary>
public static class L
{
    /// <summary>"auto" (follow Windows), "zh" or "en".</summary>
    public static string Setting { get; private set; } = "auto";

    /// <summary>True when English is in use.</summary>
    public static bool En { get; private set; } = !IsChineseUi();

    /// <summary>"zh" or "en" — what is actually in use.</summary>
    public static string Code => En ? "en" : "zh";

    public static event Action? Changed;

    public static void Apply(string? setting)
    {
        Setting = setting is "zh" or "en" ? setting : "auto";
        bool en = Setting switch { "en" => true, "zh" => false, _ => !IsChineseUi() };
        if (en == En) return;
        En = en;
        Changed?.Invoke();
    }

    public static string T(string zh, string en) => En ? en : zh;

    private static bool IsChineseUi() => CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
}
