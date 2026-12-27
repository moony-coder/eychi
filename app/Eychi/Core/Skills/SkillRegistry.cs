using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>All skills, and the free (no AI) way from the user's words to a plan. Pure code.</summary>
public sealed class SkillRegistry
{
    public const int MaxCommand = 120;
    private const int MaxSteps = 4;
    private readonly List<Skill> _skills = new();
    private readonly List<(Regex Rx, Phrase Phrase, Skill Skill)> _phrases = new();

    public IReadOnlyList<Skill> All => _skills;
    public Skill? Find(string id) => _skills.FirstOrDefault(s => s.Id == id);

    public static SkillRegistry Standard()
    {
        var r = new SkillRegistry();
        foreach (var s in YouTubeSkills.All().Concat(BrowserSkills.All()).Concat(MediaSkills.All()).Concat(AppSkills.All()).Concat(SystemSkills.All()).Concat(OfficeSkills.All()).Concat(AnyAppSkills.Typed()).Concat(TelegramSkills.All()).Concat(FileSkills.All()).Concat(TextSkills.All()).Concat(AnyAppSkills.All())) r.Add(s); // AnyApp last: specific skills win
        return r;
    }

    public SkillRegistry Add(Skill s)
    {
        if (Find(s.Id) != null) throw new InvalidOperationException("Two skills are called " + s.Id);
        _skills.Add(s);
        foreach (var p in s.Phrases)
            _phrases.Add((new Regex("^(?:" + p.Pattern + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)), p, s));
        return this;
    }

    /// <summary>One apostrophe, single spaces, no wake word, politeness or end punctuation. The user's own words stay as they were.</summary>
    public static string Clean(string text)
    {
        var t = Regex.Replace(text ?? "", "['’ʻ`´]", "‘");
        t = Regex.Replace(t, @"\s+", " ").Trim().TrimEnd('.', '!', '?').Trim();
        t = Regex.Replace(t, @"^(?:(?:hey )?(?:eychi|eyçi)[,.]? )", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"^(?:please|pls|iltimos|пожалуйста)[,]? |[,]? (?:please|pls|iltimos|пожалуйста)$", "", RegexOptions.IgnoreCase);
        return t;
    }

    /// <summary>A free slot must not swallow a second command ("ronaldo and then like the video").</summary>
    private static readonly Regex SecondCommand = new(
        @"\b(and then|then|va keyin|keyin|so‘ng|потом|затем)\b|\b(and|va|и) (open|close|click|press|like|play|send|copy|save|turn|och|yop|bos|yubor|открой|закрой|нажми|включи|отправь)\b",
        RegexOptions.IgnoreCase);

    private (SkillCall Call, string Lang)? MatchOne(string text)
    {
        foreach (var (rx, phrase, skill) in _phrases)
        {
            Match m;
            try { m = rx.Match(text); } catch (RegexMatchTimeoutException) { continue; }
            if (!m.Success) continue;
            var args = new Dictionary<string, string>(phrase.Fixed ?? new Dictionary<string, string>());
            foreach (var name in skill.Args.Select(a => a.TrimEnd('?')))
                if (m.Groups[name] is { Success: true } g) args[name] = g.Value.Trim();
            if (args.TryGetValue("query", out var q) && (q.Length == 0 || SecondCommand.IsMatch(q))) continue;
            return (new SkillCall(skill, args), phrase.Lang);
        }
        return null;
    }

    /// <summary>True only when the whole phrase matches a single parameterless skill (no open-ended slots that could be cut off mid-sentence).</summary>
    public bool IsCompleteNoArgMatch(string request)
    {
        if (string.IsNullOrWhiteSpace(request) || request.Length > MaxCommand) return false;
        return MatchOne(Clean(request)) is { Call.Skill.Args.Length: 0 };
    }

    /// <summary>The whole command, or every part of "A and then B". One unknown part = no match (never half a command).</summary>
    public SkillPlan? Match(string request)
    {
        if (string.IsNullOrWhiteSpace(request) || request.Length > MaxCommand) return null;
        var text = Clean(request);
        if (MatchOne(text) is { } one) return new([one.Call], one.Lang);
        var parts = Regex.Split(text, @",? (?:and then|and|then|va keyin|va|keyin|а потом|потом|и) ", RegexOptions.IgnoreCase);
        if (parts.Length is < 2 or > MaxSteps) return null;
        var found = parts.Select(MatchOne).ToList();
        if (found.Any(f => f == null)) return null;
        return new(found.Select(f => f!.Value.Call).ToList(), found[0]!.Value.Lang);
    }

    /// <summary>Word-start match for keywords (Unicode-aware). Dot-TLD keywords like ".com" require letter/digit before and non-letter/digit after.</summary>
    public static bool KeywordMatches(string cleanedText, string keyword)
    {
        if (string.IsNullOrEmpty(keyword)) return false;
        var pattern = keyword[0] == '.'
            ? @"(?<=[\p{L}\p{N}])" + Regex.Escape(keyword) + @"(?![\p{L}\p{N}])"
            : (char.IsLetterOrDigit(keyword[0]) ? @"(?<![\p{L}\p{N}])" : "") + Regex.Escape(keyword);
        return Regex.IsMatch(cleanedText, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Skills whose keywords match at word start, plus skills with no keywords (such as app.open).</summary>
    public IReadOnlyList<Skill> MatchingSkills(string request)
    {
        var text = Clean(request);
        return _skills.Where(s => s.Keywords.Length == 0 || s.Keywords.Any(k => KeywordMatches(text, k))).ToList();
    }

    /// <summary>Is it worth one small AI call to pick a skill?</summary>
    public bool MightRoute(string request)
    {
        if (string.IsNullOrWhiteSpace(request) || request.Length > MaxCommand) return false;
        var text = Clean(request);
        return _skills.Any(s => s.Keywords.Any(k => KeywordMatches(text, k)));
    }
}
