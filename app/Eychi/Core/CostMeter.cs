using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>
/// What the AI really cost, from the token counts DeepSeek returns, and a daily limit in dollars.
/// Prices for deepseek-flash, US$ per million tokens (checked December 2026; change them here if DeepSeek changes them):
/// off-peak 0.003 cached input / 0.15 new input / 0.60 output; peak is double (weekdays 01-04 and 06-10 UTC).
/// Chinese public holidays are off-peak but are not known here, so on those days the meter reads high, never low.
/// </summary>
public static class CostMeter
{
    public const double DefaultDailyUsd = 0.25;
    private static readonly object Gate = new();

    public sealed record Spend(string Day, double Today, double Total);

    public static bool IsPeak(DateTime utc) =>
        utc.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && utc.Hour is (>= 1 and < 4) or (>= 6 and < 10);

    public static (int Hit, int Miss, int Out) Tokens(JsonObject? usage)
    {
        int N(string k) => usage?[k] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
        int hit = N("prompt_cache_hit_tokens"), miss = N("prompt_cache_miss_tokens");
        if (hit + miss == 0) miss = N("prompt_tokens"); // no split given: count everything as new input
        return (hit, miss, N("completion_tokens"));
    }

    public static double Price(int hit, int miss, int output, DateTime utc) =>
        (hit * 0.003 + miss * 0.15 + output * 0.60) / 1_000_000 * (IsPeak(utc) ? 2 : 1);

    private static string FilePath => Path.Combine(Paths.DataFolder, "spend.json");

    /// <summary>The limit: budget.txt in the data folder, else EYCHI_DAILY_USD, else 0.25. Zero or less = no limit.</summary>
    public static double DailyLimit
    {
        get
        {
            string? s = null;
            try { var f = Path.Combine(Paths.DataFolder, "budget.txt"); if (File.Exists(f)) s = File.ReadAllText(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("budget.txt not read, default limit used", e); }
            s ??= Environment.GetEnvironmentVariable("EYCHI_DAILY_USD");
            return double.TryParse(s?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : DefaultDailyUsd;
        }
    }

    public static Spend Load()
    {
        var day = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (Gate)
        {
            try
            {
                var j = JsonNode.Parse(File.ReadAllText(FilePath))!;
                var saved = j["day"]!.GetValue<string>();
                return new(day, saved == day ? j["today"]!.GetValue<double>() : 0, j["total"]!.GetValue<double>());
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(day, 0, 0); } // nothing spent yet
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("spend.json not read", e); return new(day, 0, 0); }
            catch (Exception e) when (e is JsonException or NullReferenceException or InvalidOperationException or FormatException) { Diagnostics.Damaged(FilePath, e); return new(day, 0, 0); }
        }
    }

    public static void Add(double usd)
    {
        lock (Gate)
        {
            var s = Load();
            try
            {
                AppSettings.WriteAtomic(FilePath, new JsonObject { ["day"] = s.Day, ["today"] = s.Today + usd, ["total"] = s.Total + usd }.ToJsonString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("spend not saved, the daily limit may be exceeded", e); }
        }
    }

    public static bool OverLimit => DailyLimit > 0 && Load().Today >= DailyLimit;
}
