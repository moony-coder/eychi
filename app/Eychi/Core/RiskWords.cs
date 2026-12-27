// Ported from openSkydive/bridge/openskydive_bridge/gate.py at fdd52e9a4b2fffcce89407aaf7065aeb835677df. Modified for Eychi.
// Apache-2.0, see third_party/openSkydive-LICENSE. The patterns below are generated from that file, not retyped.
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>openSkydive's "does this name something hard to take back?" rules, in many languages.
/// Eychi's own Uzbek/English/Russian patterns still apply next to these: a caller asks when either says so.</summary>
public static class RiskWords
{
    private const RegexOptions O = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly Regex Risky = new(
        @"\b(?:send(?:s|ing)?|delet(?:e|es|ing)|remov(?:e|es|ing)|eras(?:e|es|ing)|empt(?:y|ies|ying)|pay(?:s|ing)?|purchas(?:e|es|ing)|buy(?:s|ing)?|submit(?:s|ting)?|transfer(?:s|ring)?|publish(?:es|ing)?|post(?:s|ing)?|expedit(?:e|es|ing)|checkout|subscrib(?:e|es|ing)|password|passcode)\b",
        RegexOptions.IgnoreCase | O);
    private static readonly Regex RiskyElsewhere = new(
        @"\b(?:env[ií](?:ar|a|e|o|as|ad|en)|mand(?:ar|a|e)|pag(?:ar|a|ue|o)|elimin(?:ar|a|e)|borr(?:ar|a|e)|compr(?:ar|a|e)|transferir|transfiere|public(?:ar|a|ue)|envoy(?:er|ez)|envoie|soumet(?:tre|tez|s)?|pa(?:yer|yez|ye|ie)|supprim(?:er|ez|e)|effac(?:er|ez|e)|achet(?:er|ez)|achète|publi(?:er|ez|e)|virement|transférer|(?:ab)?send(?:en|e)|(?:ab)?schick(?:en|e)|einreichen|übermitteln|bezahl(?:en|e)|lösch(?:en|e)|entfern(?:en|e)|kauf(?:en|e)|veröffentlich(?:en|e)|überweis(?:en|e)|submet(?:er|a|e)|exclu(?:ir|a|i)|apag(?:ar|a|ue)|delet(?:ar|a)|envie|invi(?:are|a|i)|sped(?:ire|isci)|pag(?:are|ate)|cancell(?:are|a)|acquist(?:are|a)|compr(?:are)|pubblic(?:are|a)|trasferi(?:re|sci)|отправ(?:ить|ь|ьте)|отправк[ау]|отправля(?:ю|ем|ть)|удал(?:ить|и|ите|ение)|удаля(?:ю|ем|ть)|стереть|сотри(?:те)?|убрать|убери(?:те)?|очист(?:ить|и|ите)|очистк[ау]|оплат(?:ить|и|ите|а|у)|оплачива(?:ю|ем|ть)|заплат(?:ить|и|ите)|куп(?:ить|и|ите)|покупк[ау]|покупа(?:ю|ем|ть)|заказать|закажи(?:те)?|опубликовать|опубликуй(?:те)?|публикаци[яю]|публику(?:ю|ем)|публиковать|verzend(?:en|knop)?|verstuur(?:knop)?|versturen|indienen|indiening|verwijder(?:en|knop)?|wis(?:sen|knop)?|leegmaken|betaal(?:knop)?|betalen|betaling|koop(?:knop)?|kopen|aankoop|bestel(?:len|knop)?|bestelling|publiceer(?:knop)?|publiceren|publicatie|overboeken|overboeking|overmaken)\b",
        RegexOptions.IgnoreCase | O);
    private static readonly Regex Checkout = new(
        @"\bоформи(?:ть|те)?\s+заказ\b",
        RegexOptions.IgnoreCase | O);
    private static readonly Regex RiskyCjk = new(
        @"提交|发送|發送|送出|支付|付款|付费|付費|加急|充值|续费|續費|订阅|訂閱|开通|開通|删除(?!线)|刪除(?!線)|购买|購買|发布|發布|转账|轉帳|下单|下單|送信|提出|支払|削除|購入|投稿|公開|振込|注文|제출|전송|보내기|결제|지불|삭제|구매|게시|송금|주문",
        O);
    private static readonly Regex Confirm = new(
        @"\b(?:confirm(?:s|ing|ation)?|confirm(?:ar|a|e|er|ez)|valid(?:er|ez)|bestätig(?:en|e)|conferm(?:are|a)|подтверд(?:ить|и|ите)|bevestig(?:en|knop)?|bevestiging|akkoord)\b",
        RegexOptions.IgnoreCase | O);
    private static readonly Regex ConfirmCjk = new(
        @"确认|確認|确定|確定|확인",
        O);
    private static readonly Regex RiskyHindi = new(
        @"(?<![\u0900-\u097F])(?:भेज(?:ें|ो|िए|िये|ना)|हट(?:ाएँ|ाएं|ायें|ाओ|ाइए|ाना)|मिट(?:ाएँ|ाएं|ायें|ाओ|ाइए|ाना)|डिलीट|(?:ख़?|\u0959)रीद(?:ें|ो|िए|िये|ना)|चुक(?:ाएँ|ाएं|ायें|ाओ|ाइए|ाना)|सबमिट|भुगतान|स्थानांतरण)(?![\u0900-\u097F])",
        O);
    private static readonly Regex RiskyHindiPhrase = new(
        @"(?<![\u0900-\u097F])(?:जमा|भुगतान|प्रकाशित|पोस्ट|खाली|डिलीट|सबमिट|ट्रांसफर|ऑर्डर)\s+(?:करें|करो|कीजिए|करिए|करना|कर\s+(?:दो|दें|दीजिए|दीजिये|देना|लो|लें|लीजिए|लीजिये|लेना))(?![\u0900-\u097F])",
        O);
    private static readonly Regex RiskyHindiCompound = new(
        @"(?<![\u0900-\u097F])(?:भेज|हटा|मिटा|चुका|(?:ख़?|\u0959)रीद)\s+(?:दो|दें|दीजिए|दीजिये|देना|लो|लें|लीजिए|लीजिये|लेना)(?![\u0900-\u097F])",
        O);
    private static readonly Regex PasswordHindi = new(
        @"(?<![\u0900-\u097F])पासवर्ड(?![\u0900-\u097F])",
        O);
    private static readonly Regex ConfirmHindi = new(
        @"(?<![\u0900-\u097F])(?:पुष्टि|कन्फर्म)(?![\u0900-\u097F])",
        O);
    private static readonly Regex ConfirmHindiPhrase = new(
        @"(?<![\u0900-\u097F])पुष्टि\s+(?:करें|करो|कीजिए|करिए|करना)(?![\u0900-\u097F])",
        O);
    private static readonly Regex RiskyLabel = new(
        @"\b(?:send(?:s|ing)?|delet(?:e|es|ing)|remov(?:e|es|ing)|eras(?:e|es|ing)|empt(?:y|ies|ying)|pay(?:s|ing)?|purchas(?:e|es|ing)|buy(?:s|ing)?|submit(?:s|ting)?|transfer(?:s|ring)?|publish(?:es|ing)?|post(?:s|ing)?|expedit(?:e|es|ing)|checkout|subscrib(?:e|es|ing))\b",
        RegexOptions.IgnoreCase | O);
    private static readonly Regex Price = new(
        @"(?:[$¥￥€£₩₹]|\b(?:USD|EUR|CNY|RMB|JPY|GBP)\s?)\d|\d(?:[\d,.]*\d)?\s?(?:[€£¥￥₩₹]|元(?!素)|円|원|块|\b(?:USD|EUR|CNY|RMB|JPY|GBP)\b)",
        O);

    private static readonly Regex State = new(@"\([^()]*\)|\[[^\[\]]*\]", O);
    private static readonly Regex Letters = new(@"[\p{L}\p{Mn}\p{Mc}]+", O);
    private static readonly Regex Post = new(@"^post(?:s|ing)?$", RegexOptions.IgnoreCase | O);
    // Eychi's control kinds mapped onto openSkydive's two role sets
    private static readonly HashSet<string> NotPressed = new(StringComparer.OrdinalIgnoreCase) { "text", "edit", "field", "document", "heading", "textbox", "searchbox", "statictext" };
    private static readonly HashSet<string> Listed = new(StringComparer.OrdinalIgnoreCase) { "row", "cell", "outline", "list", "table", "link", "item", "listitem", "dataitem" };

    private static bool Whole(Regex r, string word) { var m = r.Match(word); return m.Success && m.Index == 0 && m.Length == word.Length; }
    private static bool Starts(Regex r, string text) { var m = r.Match(text); return m.Success && m.Index == 0; }
    private static bool LabelWord(string w) =>
        Whole(RiskyLabel, w) || Whole(RiskyElsewhere, w) || Whole(Confirm, w) || Whole(RiskyHindi, w) || Whole(ConfirmHindi, w);

    /// <summary>Free text: a title, a script, a page's confirm() message. (gate.py risky_words)</summary>
    public static bool Text(string? text) => !string.IsNullOrEmpty(text) &&
        (Risky.IsMatch(text) || RiskyElsewhere.IsMatch(text) || Checkout.IsMatch(text) || RiskyCjk.IsMatch(text)
         || RiskyHindi.IsMatch(text) || RiskyHindiPhrase.IsMatch(text) || RiskyHindiCompound.IsMatch(text) || PasswordHindi.IsMatch(text));

    /// <summary>What the app shows on a control that is about to be pressed. (gate.py risky_element)</summary>
    public static bool Element(string? role, string? label)
    {
        if (string.IsNullOrWhiteSpace(label) || NotPressed.Contains(role ?? "")) return false;
        var name = string.Join(' ', State.Replace(label, " ").Replace('"', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) return false;
        if (RiskyCjk.IsMatch(name) || ConfirmCjk.IsMatch(name)) return true;
        if (!Listed.Contains(role ?? "") && Price.IsMatch(label)) return true; // "+¥30", "$5": a button with a price
        var words = Letters.Matches(name).Select(m => m.Value).ToList();
        if (words.Count == 0) return false;
        var joined = string.Join(' ', words);
        return LabelWord(words[0]) || Starts(Checkout, joined) || Starts(RiskyHindiPhrase, joined) || Starts(RiskyHindiCompound, joined)
            || (words.Count <= 4 && (RiskyHindiPhrase.IsMatch(joined) || RiskyHindiCompound.IsMatch(joined)))
            || Starts(ConfirmHindiPhrase, joined)
            || (words.Count <= 2 && words.Any(LabelWord))
            || (words.Count <= 4 && words.Any(w => LabelWord(w) && !Post.IsMatch(w)));
    }
}
