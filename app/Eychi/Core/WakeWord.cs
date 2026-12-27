using System.Text;
namespace Eychi.Services;

/// <summary>
/// "Eychi, Chrome'ni och" -> wake word heard, command "Chrome'ni och". Works on the TEXT of what the speech recogniser heard, so it does not
/// care which recogniser it was (it is tuned to the local Uzbek TinyASR model) and tolerates their different spellings of the strange word "Eychi"
/// (Eichi, Aychi, Ейчи, Эйчи, "ey chi"...). The word must be at the START of the phrase (after "hey"/"salom"), so talking ABOUT Eychi does not trigger it.
/// Also recognises "stop" words, so a running task can be cancelled by voice. Pure code, tested on any OS.
/// </summary>
public static class WakeWord
{
    public sealed record Result(bool Heard, string Command);

    private static readonly string[] Targets = ["eychi", "aychi"];
    private static readonly HashSet<string> Explicit = new(StringComparer.Ordinal) { "eychi", "eichi", "aychi", "aichi", "eyshi", "ayshi", "eychy", "aychy", "eichy", "aichy", "eyji", "eychie", "echi", "eychu", "aychu", "eyche", "eytchi", "heychi", "eyci", "eti" };
    // Real Uzbek words one letter away from the name: they must never wake Eychi.
    private static readonly HashSet<string> Never = new(StringComparer.Ordinal) { "qaychi", "kaychi" };
    private static HashSet<string> _extra = new(StringComparer.Ordinal);

    /// <summary>Extra spellings the speech model produces for THIS user's voice (wake.txt in the data folder, one per line).</summary>
    public static void SetExtra(IEnumerable<string> words) => _extra = words.Select(Norm).Where(w => w.Length >= 3 && !Never.Contains(w)).ToHashSet(StringComparer.Ordinal);

    /// <summary>The first word of a phrase that did NOT wake Eychi but sounds close: worth logging, so it can be added to wake.txt.</summary>
    public static string? NearMiss(string transcript)
    {
        if (Detect(transcript).Heard) return null;
        var w = transcript.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Norm).FirstOrDefault(x => x.Length > 0);
        return w is { Length: >= 3 and <= 8 } && Targets.Any(t => Lev(w, t) <= 2) ? w : null;
    }
    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal) { "hey", "hay", "hi", "hei", "xey", "he", "oy", "salom", "privet", "ey", "ay", "ei", "ok", "okay" };
    private static readonly HashSet<string> JoinFirst = new(StringComparer.Ordinal) { "hey", "ey", "ay", "ei", "ai", "eyi", "e", "a" };
    private static readonly HashSet<string> JoinSecond = new(StringComparer.Ordinal) { "chi", "shi", "chy", "ji" };
    private static readonly HashSet<string> Stops = new(StringComparer.Ordinal) { "stop", "toxta", "toxtat", "toxtang", "toxtash", "bekor", "bekorqil", "bunibekorqil", "shunibekorqil", "cancel", "otmena", "xvatit", "stoop" };

    private static readonly HashSet<string> Enough = new(StringComparer.Ordinal) { "boldi", "yetar", "toxtab" };
    private static readonly HashSet<string> AroundStop = new(StringComparer.Ordinal) { "endi", "iltimos", "please", "chiqib", "ket", "qil", "tur" };

    public static Result Detect(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return new(false, "");
        // raw words keep their punctuation (so the command can be returned as spoken); norm words are for matching
        var raw = transcript.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var norm = raw.Select(Norm).ToArray();
        for (int i = 0; i < Math.Min(norm.Length, 3); i++)
        {
            // everything before the wake word must be a greeting ("hey Eychi")
            if (i > 0 && !Fillers.Contains(norm[i - 1])) break;
            if (i + 1 < norm.Length && JoinFirst.Contains(norm[i]) && JoinSecond.Contains(norm[i + 1]))
                return new(true, Rest(raw, i + 2));
            if (IsWake(norm[i])) return new(true, Rest(raw, i + 1));
        }
        return new(false, "");
    }

    /// <summary>The whole phrase is a stop word ("stop", "to‘xta", "bekor qil", "стоп"), optionally after "Eychi".</summary>
    public static bool IsStop(string transcript)
    {
        var d = Detect(transcript);
        var text = d.Heard ? d.Command : transcript;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Norm).Where(w => w.Length > 0).ToArray();
        if (words.Length is 0 or > 5) return false;
        // "Bo‘ldi, chiqib ket, stop": nothing but stop words and small words around them
        if (words.Any(w => Stops.Contains(w) || Enough.Contains(w)) && words.All(w => Stops.Contains(w) || Enough.Contains(w) || AroundStop.Contains(w))) return true;
        if (words.Length > 3) return false;
        if (Stops.Contains(string.Concat(words))) return true;
        // Real TinyASR often transcribes "Eychi stop" as "H stop".
        return words.Length == 2 && words[0] == "h" && Stops.Contains(words[1]);
    }

    private static bool IsWake(string w)
    {
        if (Never.Contains(w)) return false;
        if (Explicit.Contains(w) || _extra.Contains(w)) return true;
        if (w.Length < 5 || w.Length > 7) return false;
        return Targets.Any(t => Lev(w, t) <= 1);
    }

    private static string Rest(string[] raw, int from)
    {
        var s = string.Join(' ', raw.Skip(from));
        return s.Trim(' ', ',', '.', ':', ';', '-', '–', '—', '!', '?', '"', '«', '»', '“', '”');
    }

    /// <summary>Lower case, Latin only, no marks or punctuation.</summary>
    private static string Norm(string w)
    {
        // the local model may write the NEW Uzbek Latin alphabet (ç ş ğ ö ü ı): "Eyçi" must still be "eychi"
        var t = FastPath.Translit(w.ToLowerInvariant().Replace("ç", "ch").Replace("ş", "sh").Replace("ğ", "g").Replace("ö", "o").Replace("ü", "u").Replace("ı", "i"));
        var sb = new StringBuilder(t.Length);
        foreach (var ch in t) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        return sb.ToString();
    }

    private static int Lev(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
