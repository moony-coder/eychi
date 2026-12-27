namespace Eychi.Services;

/// <summary>
/// Text shown in the pill and in dialogs, in one place. Uzbek (Latin) is the main language.
/// The longer texts of the welcome, privacy and pricing windows live in their XAML files.
/// </summary>
public static class Strings
{
    public const string Placeholder      = "Eychiga nima qilish kerakligini ayting…";
    public const string ListeningHint    = "Eshityapman… gapiring";
    public const string ListeningWord    = "Eshityapman";
    public const string SayNameToAdd     = "Qo‘shish uchun «Eychi, …» deng";
    public const string TaskTooCostly    = "Bu vazifa juda ko‘p AI so‘rovi talab qildi, shuning uchun to‘xtatdim. Kichikroq qadamlarga bo‘lib ayting.";
    public const string HintShortcut     = "Ctrl + Alt";
    public const string HintSend         = "Enter - yuborish";

    public const string Thinking         = "O‘ylayapman";
    public const string Working          = "Ishlayapman";
    public const string Answering        = "Javob yozilmoqda";
    public const string Stop             = "To‘xtatish";
    public const string NewTask          = "Yangi vazifa";
    public const string Continue         = "Davom etish";
    public const string Copy             = "Nusxa";
    public const string Copied           = "Nusxalandi";
    public const string HistoryTitle     = "Oxirgi vazifalar";
    public const string HistoryEmpty     = "Hozircha vazifalar yo‘q";
    public const string Quit             = "Eychi’dan chiqish";
    public const string MenuShow         = "Eychi’ni ochish";
    public const string MenuSettings     = "Sozlamalar";
    public const string MenuPrivacy      = "Maxfiylik";
    public const string MenuPricing      = "Tariflar";
    public const string MenuWelcome      = "Tanishuv";
    public const string MenuFolder       = "Fayllar papkasi";

    public const string StepUnderstanding = "So‘rov tushunilmoqda";
    public const string StepChecking      = "Natija tekshirilmoqda";
    public const string StepFinishing     = "Yakunlanmoqda";

    public const string StoppedTitle     = "To‘xtatildi";
    public const string StoppedDetail    = "Vazifa foydalanuvchi tomonidan to‘xtatildi.";
    public const string ErrorTitle       = "Bajarib bo‘lmadi";
    public const string DoneTitle        = "Tayyor";
    public const string DoneAnswer       = "Javob";
    public const string EmptyAnswer      = "Vazifa yakunlandi.";
    public const string TooManySteps     = "Vazifa juda uzoq cho‘zildi va to‘xtatildi. Uni kichikroq qismlarga bo‘lib ko‘ring.";
    public const string ControlBannerText = "Eychi ishlayapti";
    public const string ControlBannerStop = "Esc: to‘xtatish";
    public const string BadReply         = "AI’dan tushunarsiz javob keldi. Qayta urinib ko‘ring.";
    public const string NoKey            = "DeepSeek API kaliti topilmadi. Sozlamalardan kalitni kiriting.";
    public const string NoNetwork        = "DeepSeek’ga ulanib bo‘lmadi. Internetni tekshiring.";
    public const string AiSlow           = "DeepSeek javobi juda sekin. Internetni tekshirib, qayta urinib ko‘ring.";
    public const string BudgetReached    = "Bugungi xarajat limiti tugadi. Limitni AppData\\Local\\Eychi\\budget.txt faylida o‘zgartirish mumkin.";

    public const string OutcomeDone      = "Bajarildi";
    public const string OutcomeStopped   = "To‘xtatildi";
    public const string OutcomeError     = "Xatolik";

    public const string OpenFile         = "Faylni ochish";
    public const string Undo             = "Bekor qilish";
    public const string UndoneTitle      = "Bekor qilindi";
    public const string UndoNothing      = "Qaytariladigan narsa topilmadi.";
    public const string UndoFailed       = "Bekor qilib bo‘lmadi. Fayllarni Savatdan o‘zingiz tiklashingiz mumkin.";
    public const string ClearHistory     = "Tarixni tozalash";
    public const string AskClear         = "Barcha vazifalar tarixi o‘chirilsinmi?";

    // permission card
    public const string Allow            = "Ruxsat berish";
    public const string Deny             = "Rad etish";
    public const string DangerNote       = "Bu amal xavfli bo‘lishi mumkin. Diqqat bilan o‘qing.";
    public const string UiGrantTitle     = "Eychi kompyuteringizni o‘zi boshqarmoqchi";
    public const string UiGrantDetail    = "Eychi ekraningizga qaraydi (ekran rasmi javob tayyorlash uchun AI xizmatiga yuboriladi, saqlanmaydi) va sichqoncha hamda klaviaturani o‘zi boshqaradi: oynalarni ochadi, tugmalarni bosadi, matn yozadi. Siz hammasini ekranda ko‘rasiz. To‘xtatish: Esc yoki sichqonchani qo‘lingizga oling. Ruxsat shu vazifa tugaguncha amal qiladi.";
    public const string ClipboardTitle   = "Eychi vaqtinchalik xotirani (clipboard) o‘qimoqchi";
    public const string ClipboardDetail  = "U yerda parol yoki shaxsiy ma’lumot bo‘lishi mumkin.";
    public const string NoWindow         = "Avval kerakli dasturni oching, keyin Ctrl + Alt bosing.";

    // microphone
    public const string MicOff           = "Ovoz modeli topilmadi. asr papkasiga tinyasr.dll, uz.tzf va silero_vad.onnx ni qo‘ying (docs/STAGE32.md).";
    public const string AsrMissing       = "Ovoz modeli topilmadi: asr papkasida tinyasr.dll, uz.tzf va silero_vad.onnx kerak.";
    public const string AsrLoadFail      = "Ovoz modelini yuklab bo‘lmadi.";
    public const string MicNothing       = "Hech narsa eshitilmadi. Qayta urinib ko‘ring.";
    public const string MicFail          = "Mikrofonni ishlatib bo‘lmadi.";
    public const string GeminiNoKey      = "Gemini API kaliti topilmadi. Sozlamalarda Gemini kalitini kiriting (aistudio.google.com).";
    public const string GeminiConnectFail = "Gemini Vision’ga ulanib bo‘lmadi. Internet va API kalitni tekshiring.";
}
