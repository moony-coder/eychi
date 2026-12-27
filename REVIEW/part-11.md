# Part 11: Read more kinds of files

## What changed and why
Added offline Windows OCR for photos (`.png`, `.jpg`, `.jpeg`, `.bmp`, `.tif`, `.tiff`, `.webp`) and scanned PDFs, automatic flagging of unclear OCR lines, card-number masking on OCR output, and clear messages for locked, permission-denied, password-protected, and unsupported file types.

Changes:
- `app/Eychi/Core/DocReader.cs`:
  - Added `ImageExt`, pluggable `OcrPdf` / `OcrImage` hooks, and `ReadAsync(...)` (async OCR fallback for scanned PDFs with < 20 readable text chars and photos).
  - Added `FlagUnclearLines`: marks lines containing `\uFFFD` or >= 35% non-standard symbols with `[? unclear]` and always adds an OCR verification note reminding users to double-check Uzbek diacritics (`o‘`, `g‘`, `sh`, `ch`) and numbers.
  - Masks card-like numbers via `ScreenText.Mask` before returning OCR text.
  - Added clear error messages for locked files (`ERROR_SHARING_VIOLATION`/`ERROR_LOCK_VIOLATION`), permission denied, damaged/password-protected archives, and unsupported formats (archives, audio, video, binaries, shortcuts, legacy `.doc`/`.xls`/`.ppt`).
- `app/Eychi/Services/FileOcr.cs` (new, Windows-only): on-device OCR using built-in Windows 10/11 APIs (`Windows.Data.Pdf.PdfDocument`, `BitmapDecoder`, `OcrEngine`), capped at 20 pages and 1800 px render width; no cloud upload and no new NuGet package.
- `app/Eychi/App.xaml.cs`: wired `DocReader.OcrImage = FileOcr.ReadImageAsync` and `DocReader.OcrPdf = FileOcr.ReadPdfAsync` in `OnStartup`.
- `app/Eychi/Core/FileTools.cs`: updated `read_file` to call `DocReader.ReadAsync(...)` and document photo/scanned-PDF support.
- `tests/Eychi.Tests/FileSkillTests.cs`: added 10 tests covering clean vs noisy/`\uFFFD` OCR line flagging, image OCR masking + flagging, scanned PDF fallback via mock OCR hook, locked file (`FileShare.None`) message, and `.zip`/`.mp4`/`.mp3`/`.doc`/`.xyz` errors.

## Files changed
- `app/Eychi/Core/DocReader.cs`
- `app/Eychi/Services/FileOcr.cs` (new)
- `app/Eychi/App.xaml.cs`
- `app/Eychi/Core/FileTools.cs`
- `tests/Eychi.Tests/FileSkillTests.cs`
- `TEST-ON-PC.md`
- `REVIEW/part-11.md`

## AgentEngine.cs changes
None.

## What is untested (needs real PC)
- Running `read_file` on a real scanned Uzbek PDF (printed page photo/scan) and a real phone photo of a document on Windows 10/11.
- Verifying `FileOcr.ReadPdfAsync` behavior on a password-protected PDF (distinct error message vs generic failure).
- Accuracy of Windows `en-US` OCR pack on Uzbek Latin apostrophes (`o‘`, `g‘`) and Russian Cyrillic pages.

## Uncertainties
- Windows has no dedicated Uzbek Latin OCR language pack; `FileOcr` tries `en-US` then user profile languages. If a scanned page is in Cyrillic Uzbek/Russian, an optional language selector (reusing `UiTools.Ocr.cs`'s `"ru"` logic) may help later.
- Scanned PDF OCR is capped at 20 pages per call to prevent long UI/task stalls.
