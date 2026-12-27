namespace Eychi.Services;

/// <summary>The same button in three languages. An English app can be driven with Uzbek or Russian words, and the other way round.
/// Keep a group to words that mean the SAME action: "close" and "delete" must never meet.</summary>
public static class ControlLexicon
{
    private static readonly string[][] Groups =
    [
        ["search", "qidiruv", "qidirish", "qidir", "izlash", "izla", "поиск", "искать", "найти"],
        ["save", "saqlash", "saqla", "сохранить"],
        ["save as", "boshqacha saqlash", "сохранить как"],
        ["open", "ochish", "открыть"],
        ["close", "yopish", "закрыть"],
        ["cancel", "bekor qilish", "отмена", "отменить"],
        ["ok", "okay", "ок", "xop"],
        ["apply", "qollash", "применить"],
        ["yes", "ha", "да"],
        ["no", "yoq", "нет"],
        ["settings", "options", "preferences", "sozlamalar", "настройки", "параметры"],
        ["new", "yangi", "новый", "создать"],
        ["new folder", "yangi papka", "новая папка"],
        ["delete", "ochirish", "удалить"],
        ["send", "yuborish", "junatish", "отправить"],
        ["back", "orqaga", "ortga", "назад"],
        ["next", "keyingi", "keyingisi", "далее", "следующий"],
        ["previous", "oldingi", "предыдущий"],
        ["add", "qoshish", "добавить"],
        ["edit", "tahrirlash", "изменить", "редактировать", "правка"],
        ["copy", "nusxa olish", "nusxalash", "копировать"],
        ["paste", "joylashtirish", "qoyish", "вставить"],
        ["cut", "qirqish", "kesish", "вырезать"],
        ["print", "chop etish", "печать"],
        ["share", "ulashish", "поделиться"],
        ["download", "yuklab olish", "скачать", "загрузки"],
        ["upload", "yuklash", "загрузить"],
        ["file", "fayl", "файл"],
        ["view", "korinish", "вид"],
        ["insert", "qoshib qoyish", "вставка"],
        ["help", "yordam", "справка", "помощь"],
        ["home", "bosh sahifa", "главная"],
        ["refresh", "reload", "yangilash", "обновить"],
        ["sign in", "log in", "login", "kirish", "войти"],
        ["rename", "nomini ozgartirish", "переименовать"],
        ["export", "eksport", "экспорт"],
        ["import", "import qilish", "импорт"],
        ["more", "yana", "koproq", "еще", "подробнее"],
        ["like", "layk", "лайк"],
        ["play", "ijro", "воспроизвести"],
        ["pause", "pauza", "пауза"],
        ["undo", "bekor qaytarish", "отменить действие"],
        ["reply", "javob berish", "ответить"],
        ["attach", "biriktirish", "прикрепить"],
    ];

    private static readonly Dictionary<string, List<int>> Index = Build();
    private static Dictionary<string, List<int>> Build()
    {
        var d = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int g = 0; g < Groups.Length; g++)
            foreach (var w in Groups[g])
            {
                var key = ControlText.Normalize(w);
                if (!d.TryGetValue(key, out var list)) d[key] = list = new();
                list.Add(g);
            }
        return d;
    }

    public static bool Same(string a, string b) => Index.TryGetValue(a, out var x) && Index.TryGetValue(b, out var y) && x.Any(y.Contains);

    /// <summary>Every way to say this word, itself included.</summary>
    public static IEnumerable<string> Variants(string normalized) =>
        Index.TryGetValue(normalized, out var groups)
            ? groups.SelectMany(g => Groups[g]).Select(w => ControlText.Normalize(w)).Append(normalized).Distinct()
            : [normalized];
}
