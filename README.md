# Eychi — Stage 35

Eychi: o‘zbekcha Windows AI operatori. Ustoz yoki talaba oddiy tilda yozadi, Eychi kompyuterda ishni bajaradi:
Word / Excel / PowerPoint fayllar, sertifikatlar, fayllarni o‘qish va tartiblash, internetdan ma’lumot, PowerShell, ekranni boshqarish.
Har xavfli amal oldin so‘raladi. Hisob (akkaunt) yo‘q.

## Ishga tushirish (Windows 10/11)

1. .NET 8 SDK: PowerShell’da `winget install Microsoft.DotNet.SDK.8`, so‘ng PowerShell’ni yoping va qayta oching.
2. Papkani oching (masalan `C:\Eychi`) va `run.bat` ni ikki marta bosing.
3. Birinchi marta DeepSeek API kalitini (platform.deepseek.com) kiriting (u `%LOCALAPPDATA%\Eychi\deepseek.key` ga saqlanadi va ilova uni birinchi o‘qishda Windows DPAPI bilan shifrlaydi).
4. Kutib olish oynasidagi 4 sahifani o‘qing, maxfiylik kelishuviga rozilik bering.
5. Ctrl + Alt: suhbat boshlanadi, har bir gap buyruq. Esc: tugatadi.

AI: faqat DeepSeek (`deepseek-flash`), ilova to‘g‘ridan-to‘g‘ri ulanadi (server yo‘q, zaxira model yo‘q). Ovoz: to‘liq kompyuterda (TinyASR, o‘zbekcha), `docs/STAGE32.md`.
Kunlik xarajat limiti: $0.25 (`%LOCALAPPDATA%\Eychi\budget.txt` yoki `EYCHI_DAILY_USD`). Sarf Sozlamalarda va `activity.log` dagi `cost` qatorlarida.

## Nimalarni sinab ko‘rish kerak (haqiqiy Windows’da)

- Pill ko‘rinishi, tray belgisi, Ctrl+Alt, Sozlamalar, Narxlar oynalari.
- “3-sinf uchun 10 ta savolli test hujjati yarat”, “Excel’da baholar jadvali”, “8 slaydli taqdimot”, “25 ta sertifikat”.
- “Hujjatlarim papkasidagi fayllarni ko‘rib chiq”, “Chrome’ni och”, “PDF’ni o‘qib xulosa qil”.
- Mikrofon (asr papkasidagi `tinyasr.dll` bilan, internetsiz).
Xatoliklar: `%LOCALAPPDATA%\Eychi\crash.log`, faoliyat jurnali: `activity.log`.

## Papkalar

| Yo‘l | Vazifa |
|---|---|
| `app/Eychi/` | Windows ilova (WPF, .NET 8) |
| `app/Eychi/Core/` | Agent sikli, asboblar, Office yozuvchilar (platformaga bog‘liq emas) |
| `app/Eychi/Services/` | Interfeys xizmatlari, matnlar, UI Automation, mikrofon |
| `app/Eychi/asr/` | Ovoz tanish: tinyasr.dll, uz.tzf, silero_vad.onnx |
| `EYCHI-PLAN.md` | 27-qismli ish rejasi va jurnal |
| `did.md` | Bajarilgan ishlar xulosasi (Claude ko‘rib chiqishi uchun) |
| `TEST-ON-PC.md` | Haqiqiy kompyuterda sinash ro‘yxati |
| `REVIEW/` | Har qism bo‘yicha qisqa hisobot va diff fayllar |
| `docs/SKILLS-ARCHITECTURE.md` | Skill arxitekturasi |
| `docs/STAGE32.md` | TinyASR o‘rnatish qo‘llanmasi |
| `docs/THIRD-PARTY.md` | Uchinchi tomon kutubxonalari va litsenziyalar |
| `stage0/` | Ovoz aniqligini sinash to‘plami |

Fayllar `Documents\Eychi` ga saqlanadi; hech qachon ustidan yozilmaydi. O‘chirish faqat Savatga.
