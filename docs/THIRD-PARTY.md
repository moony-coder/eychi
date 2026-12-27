# Third-party ideas and licences

## browser-use (MIT)
https://github.com/browser-use/browser-use — Copyright (c) 2024 Gregor Zunic. MIT licence.

Stage 29's browser tool (`Core/AxSnapshot.cs`, `Core/BrowserSession.cs`, `Core/BrowserJs.cs`) takes its **design ideas** from browser-use's
accessibility-tree module (`browser_use/ax.py`): listing a page from Chrome's accessibility tree with Chrome's own node ids, checking a click
target before clicking (detached / disabled / hidden / covered), typing into native selects and date fields, sending the last typed character as a
key press for autocompletes, waiting for the page to be quiet instead of sleeping, and reporting "navigated / page changed / no change".

The code is written from scratch in C# for Eychi; no Python source is included. The small in-page JavaScript helpers follow the same logic as
browser-use's, so the MIT notice is kept here anyway:

> Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"),
> to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense,
> and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:
> The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND.

Eychi stays closed source: MIT allows this as long as the notice above ships with the product (put this file, or its text, in the installer's "licences" page).
Not taken from browser-use: its agent loop, its cloud/BU gateway, telemetry, or anything Python. (Note: browser-use 1.0 no longer has the old DOM-tree engine; the accessibility-tree module is what it now uses for its fast mode.)

## Inter (UI font)

Bundled in `app/Eychi/Fonts/` (Inter Regular, Medium, SemiBold, Bold). Copyright The Inter Project Authors, SIL Open Font License 1.1: see `app/Eychi/Fonts/OFL-Inter.txt`.

## TinyASR (speech recognition): GPL-3.0-or-later  ⚠ READ BEFORE SELLING
https://github.com/dkaraush/tinyasr · models: https://huggingface.co/TelegramMessenger/TinyASR

Stage 32 recognises speech on the PC with Telegram's TinyASR engine and its Uzbek model (`asr/uz.tzf`, ~39 MB, int4). The engine (`asr/tinyasr.dll`,
built from the upstream source with the `c-api` feature) and the model files are published under the **GNU GPL v3 or later**. Upstream asks that apps
which distribute the library or models release their own source code under the GPL.

Eychi is planned as a paid, closed-source product (Pricing page). That does not fit the GPL if Eychi and TinyASR are one program. Before you sell or
hand out builds, decide ONE of these, ideally with a lawyer:
1. Ask the author / Telegram for a commercial licence or written permission.
2. Run TinyASR as a separate program (own .exe, talks to Eychi over a pipe or localhost) and ship its GPL text + a source offer for it. Whether that is
   "mere aggregation" is a legal question, not a technical one.
3. Release Eychi's source under the GPL too.
Until then, keep builds private (testing with friends is fine; selling is the risk).

Also required in any case: ship the GPL text, state that the speech engine is TinyASR, and keep the notices below.

- Silero VAD (`asr/silero_vad.onnx`): MIT, https://github.com/snakers4/silero-vad
- Training data named by upstream: YODAS v3 (CC BY 3.0).

## openSkydive (Apache-2.0)

https://github.com/ThinkFlowLab/openSkydive at commit fdd52e9a4b2fffcce89407aaf7065aeb835677df. Licence: `third_party/openSkydive-LICENSE`.
Ported to C# and modified: `gate.py` (Core/RiskWords.cs), `hands_off.py` (Core/HandsOff.cs), `runs_commands_windows.py` and
`runs_commands_fixed.py` (Core/TerminalGuard.cs, the simple checks only), `redact.py` (Core/Redact.cs). `ring.rs` (Services/EdgeRing.cs); the dry run idea (Core/DryRun.cs).

## DeskDive (MIT OR Apache-2.0, used under MIT)

https://github.com/lymvista/DeskDive at commit 0baa3fe. Licence and copyright line: `third_party/DeskDive-LICENSE-MIT`
(ship that text with the installer). Ported to C# and modified: `src/frame.rs` FrameSignature / unchanged-frame gate
(Core/ScreenFrame.cs), the early / retract decode in `src/models/speech/openai.rs` (Core/VoiceSegmenter.cs, Services/VoiceLoop.cs),
and the idea of leaving the HUD out of captures (Services/Island.cs).
