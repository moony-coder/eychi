namespace Eychi.Services;

/// <summary>What <see cref="EarlyIntent"/> thinks of the words heard so far.</summary>
/// <param name="Complete">The words already form a whole command that the fast path understands (the phrase can be ended sooner).</param>
/// <param name="Fire">It is safe and stable enough to start the action NOW, before the sentence has ended.</param>
public sealed record EarlyVerdict(bool Complete, bool Fire, FastPath.Plan? Plan)
{
    public static readonly EarlyVerdict None = new(false, false, null);
}

/// <summary>
/// "Act while I am still speaking." Looks at each partial transcript of ONE phrase and decides if the command is already clear.
/// It fires only when ALL of these hold:
///  - the words match a fast-path command exactly (so there is no guessing: the same code runs that runs after the sentence ends),
///  - that command is marked <see cref="FastPath.Plan.EarlySafe"/> (opening, scrolling, refreshing: never closing, pasting, deleting),
///  - it is STABLE: the same two decodes in a row, or the speaker has already been quiet for <see cref="SilenceFireMs"/>.
/// A command that is not early-safe still reports Complete, so the phrase ends sooner and the usual path is faster too.
/// Pure code, tested on any OS.
/// </summary>
public sealed class EarlyIntent
{
    /// <summary>Quiet this long after a complete command = the speaker is done; no second matching decode needed.</summary>
    public int SilenceFireMs { get; set; } = 220;

    private static readonly SkillRegistry Skills = SkillRegistry.Standard();
    private string? _prev;

    public void Reset() => _prev = null;

    /// <summary>True for complete, closed commands outside FastPath so the phrase ends at 260 ms instead of 850 ms (never fires early).</summary>
    private static bool IsCompleteNonEarly(string command) =>
        Instant.IsTimeOrDateQuestion(command)
        || VoiceBrain.IsEndSession(command, true)
        || LessonSession.IsStart(command)
        || TeacherKit.Match(command) != null
        || Skills.IsCompleteNoArgMatch(command);

    /// <param name="command">The words after the wake word (or the whole partial when the loop is already awake).</param>
    /// <param name="trailingSilenceMs">How long the audio that was decoded ended in silence.</param>
    public EarlyVerdict Feed(string command, int trailingSilenceMs)
    {
        if (string.IsNullOrWhiteSpace(command)) { _prev = null; return EarlyVerdict.None; }
        var plan = FastPath.TryMatch(command);
        if (plan == null)
        {
            _prev = null;
            return IsCompleteNonEarly(command) ? new EarlyVerdict(true, false, null) : EarlyVerdict.None;
        }
        var key = plan.Main.Tool + "|" + plan.Main.ArgsJson;
        bool stable = key == _prev;
        _prev = key;
        bool fire = plan.EarlySafe && (stable || trailingSilenceMs >= SilenceFireMs);
        return new EarlyVerdict(true, fire, plan);
    }
}
