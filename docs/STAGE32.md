# Stage 32 — local Uzbek speech, DeepSeek, light glass design

## 1. Speech: only TinyASR, on this PC
- No ElevenLabs, Groq or Azure anywhere. No `/stt` or `/tts` on the server, no speech keys in Settings, no "read answers aloud" (it was ElevenLabs).
- `Services/LocalAsr.cs` loads `asr/tinyasr.dll` + `asr/uz.tzf` + `asr/silero_vad.onnx` and transcribes each phrase (16 kHz mono). Used by the microphone
  button (`Microphone.cs`) and the "Eychi, …" wake word (`VoiceLoop.cs`). No internet, no key, no daily quota.
- If a file is missing the app says so (Settings → Ovoz) and everything else keeps working.

### The "4 Uzbek models" question
There is ONE official Uzbek file: `uz.tzf.gz` (34 MB; 39 MB unpacked). Inside it are four output modes (read from the file header):
| mode | meaning |
|---|---|
| `en` | English words inside Uzbek speech |
| `uz-Latn` | Uzbek, Latin script (**default**; best for the wake word "Eychi") |
| `uz-Latin-Russian` | mixed: Latin Uzbek with Russian words kept Russian |
| `uz-Cyrl` | Uzbek, Cyrillic script |
Change it with `VoiceScript` in `%LOCALAPPDATA%\Eychi\settings.json`.
The community repos (`inspirebek/tinyasr-uz-c99*`, `udev-21/uz-stt`) are re-packagings of the same Telegram model (a C port, and a quantised copy
`uz_q4g16.tzf`), not different recognisers. The two files you downloaded first (`en-fa`, `en-km`) are English+Persian and English+Khmer.

### Getting `tinyasr.dll` (Windows x64)
Upstream only builds a static library, so a one-line change adds a shared one (`crate-type = [..., "cdylib"]`). Two ways:
1. **GitHub Actions (easiest):** put this project in a GitHub repo → Actions → *Build tinyasr.dll* → Run → download the artifact → copy
   `tinyasr.dll` into `app/Eychi/asr/`.
2. **On your PC:** `tools\build-tinyasr.bat` (needs git, Rust, and Visual Studio Build Tools "Desktop development with C++").
`tools\get-uzbek-model.bat` re-downloads the model files if they are ever missing. `asr/` is copied next to `Eychi.exe` by the build.
Checked on Linux: the same source builds as a shared library, loads `uz.tzf` + the VAD file and reports languages `en, uz-Latn, uz-Latin-Russian, uz-Cyrl`.

## 2. AI: DeepSeek first (users never see it)
- Backend order: **DeepSeek `deepseek-flash`** (V4.1 Flash: tools + screenshots) → `deepseek-v4-pro` (text only) → Gemini only if a `gemini.key` exists.
- Key: `%LOCALAPPDATA%\Eychi\deepseek.key` or env `DEEPSEEK_API_KEY`. Model names can be overridden with `model.deepseek.txt` (names change; check
  https://api-docs.deepseek.com/quick_start/pricing/).
- Groq is gone. The provider/model/key cards in Settings are hidden; texts say "AI xizmati", not a vendor name.
- ⚠ A key stored on each user's PC can be copied by that user. For a real launch put the key on YOUR server and point the backend's URL at it.

## 3. Design: "Samarkand glass" (light)
- App.xaml: new tokens (ink `#14181F`, teal accent `#0B7A75`, frosted-white surfaces, ambient pale-teal/lilac/sand gradient behind the glass).
- Fixed from the screenshot review: oval pills (radius is now half the height: 20 / 15 / 17), Welcome page dots (real rounded rectangles), Pricing cards
  now scroll, Settings/Pricing/Welcome hosted in the home window no longer keep their own outer card and 24 px margin.
- Floating overlays (listening orb, "Eychi is controlling" banner) stay dark glass on purpose: they sit on top of other apps.
- **Not checked on a real screen** (no Windows here). Expect small spacing fixes after the first run; send new screenshots.

## Not verified here
No .NET SDK in the sandbox: the C# and XAML were not compiled and the test project was not run. Please run `check.bat`, then `run.bat`.
