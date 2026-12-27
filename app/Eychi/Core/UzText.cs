namespace Eychi.Services;

/// <summary>The speech model writes ç ş ö ğ; documents and the AI should get today's Uzbek spelling.</summary>
public static class UzText
{
    public static string Modern(string s) => s
        .Replace("ç", "ch").Replace("Ç", "Ch").Replace("ş", "sh").Replace("Ş", "Sh")
        .Replace("ö", "o‘").Replace("Ö", "O‘").Replace("ğ", "g‘").Replace("Ğ", "G‘")
        .Replace("ü", "u").Replace("Ü", "U");
}
