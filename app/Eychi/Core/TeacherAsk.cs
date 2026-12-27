namespace Eychi.Services;

/// <summary>A teacher points at something and talks about it: "bu nima?", "bossam nima bo'ladi?", "tushunmadim".</summary>
public static class TeacherAsk
{
    public enum Kind { None, What, Press, Dislike, Confused, Where, Guide }

    public static string LastAnswer { get; set; } = "";
    public static bool Active { get; private set; }
    private static string? _pending;

    public static Kind Classify(string said)
    {
        var k = LessonSession.Key(said);
        bool Has(params string[] any) => any.Any(k.Contains);
        if (Has("tushunmadim", "tushunmayapman", "tushunarsiz", "dont understand", "not understanding", "ne ponimayu", "ne ponyal")) return Kind.Confused;
        if (Has("bosaymi", "bosishim kerak", "qaysini bosay", "qaysi birini bosay") || (Has("nima boladi", "what happens") && Has("bossam", "bosilsa", "bosam", "press", "click"))) return Kind.Press;
        if (Has("yoqmadi", "yoqmayapti", "dont like", "do not like")) return Kind.Dislike;
        if (Has("bu nima", "shu nima", "ana bu ne", "anavi nima", "manavi nima", "bu tugma", "shu tugma", "bu nimaga", "bu xabar", "what is this", "whats this", "what is that", "whats that", "what am i pointing", "chto eto")) return Kind.What;
        if (Has("qayerda", "qayerdan", "where is")) return Kind.Where;
        if (Has("qanday qilaman", "qanday qilib", "qanday sozlayman", "qanday yarataman", "qanday qoshaman", "qanday ochaman", "guide me", "how do i", "how to ", "walk me through", "kak sdelat")) return Kind.Guide;
        return Kind.None;
    }

    private static string? _picture;
    public static string? TakePicture() { var p = _picture; _picture = null; return p; }

    public static void Prepare(Kind kind, string pointed, string? picture = null)
    {
        Active = kind != Kind.None;
        _picture = Active ? picture : null;
        if (!Active) { _pending = null; return; }
        var task = kind switch
        {
            Kind.What => "Say what the pointed item is and what it is for.",
            Kind.Press => "Explain what happens if it is pressed and whether that can be undone. Do NOT press it.",
            Kind.Dislike => "Ask what they dislike, or offer two concrete alternatives. Change nothing until they say yes.",
            Kind.Confused => "Explain the previous answer (or the pointed item) again, more simply: one everyday example, then at most 3 numbered steps.",
            Kind.Guide => "Give clear step-by-step guidance (at most 3 short steps) and show where the first button is with guide_control. Do NOT click it yourself.",
            _ => "Show where it is with guide_control so the teacher clicks it themselves."
        };
        var text = $"\n\n[A teacher is asking. {task} Answer in their language, in short plain words, without technical terms. Do not operate the computer unless asked. If the item has no useful name (a picture, video or page area), call look_screen and zoom in around the mouse position.]";
        if (pointed.Length > 0) text += "\n" + FileTools.Untrusted("the item under the teacher's mouse pointer", pointed);
        if (kind == Kind.Confused && LastAnswer.Length > 0) text += "\n" + FileTools.Untrusted("the previous answer", Arg.Cut(LastAnswer, 1200));
        _pending = text;
    }

    /// <summary>Used once, by the next task.</summary>
    public static string? Take() { var p = _pending; _pending = null; return p; }
}
