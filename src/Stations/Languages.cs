namespace IsraelRailMcp.Stations;

public static class Languages
{
    /// <summary>Accepts "en", "he", "ru", "ar" or the full English name, case-insensitive. Anything else is English.</summary>
    public static Language Parse(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "he" or "hebrew" or "iw" or "עברית" => Language.Hebrew,
        "ru" or "russian" => Language.Russian,
        "ar" or "arabic" => Language.Arabic,
        _ => Language.English
    };

    /// <summary>The LanguageId value the rail API expects.</summary>
    public static string ApiName(Language language) => language.ToString();
}