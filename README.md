# TinyVoice — Offline Voice Typing for Windows

A lightweight, modern, privacy-first Windows voice typing application built with **C#**, **.NET 10**, **WPF**, and **VS Code**, powered by Telegram's offline **[TinyASR](https://huggingface.co/TelegramMessenger/TinyASR)** engine.

Press a global shortcut inside any Windows app (VS Code, Notepad, Word, browsers, Discord, Slack, terminals, etc.) and dictate offline with punctuation, capitalization, real-time partial previews, optional smart paragraphs (`TinyPar`), and automatic spoken language identification (`TinyLID`).

## Highlights

- **100% Offline & Private**: Audio is processed locally in RAM via quantized INT4 Zipformer2/Zapformer models (`~30–38 MB` each) and Silero VAD. Nothing ever leaves your PC.
- **System-Wide Voice Typing**: Works in any focused Windows app with:
  - **Toggle mode** (`RegisterHotKey`, default `Ctrl+Alt+Space`)
  - **Push-to-Talk (Hold to Talk)** via a lightweight low-level keyboard hook (`RightAlt`, `RightCtrl`, `F9`, or custom combo)
  - **`Esc` to cancel** active dictation
  - **Smart text injection**: Hybrid mode (Unicode `SendInput` for short phrases + clipboard paste for long/multiline text with automatic clipboard restoration), pure Unicode `SendInput`, Clipboard Paste, or Clipboard-only mode.
  - Configurable newline handling (`Enter`, `Shift+Enter` for chat apps, or `Space`).
- **Full TinyASR Model Manager (75 Languages)**:
  - All **38 official language packs** plus **Silero VAD** (required, auto-installed with your first model), **TinyPar** (optional smart paragraphs), and **TinyLID** (optional 78-language spoken language ID).
  - Live refresh from the Hugging Face API (`TelegramMessenger/TinyASR`).
  - Streaming download progress with speed, cancellation, **SHA-256 checksum verification**, safe GZip extraction, verify & delete actions, and one-click model switching (including from the **System Tray**!).
- **Polished, Non-Intrusive UX**:
  - Sleek **non-activating floating overlay pill** (`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`) with live waveform, language badge, timer, and partial transcript preview that never steals focus from your app.
  - **Dark / Light / Follow Windows System** themes.
  - Right-to-left (RTL) script rendering support for Arabic, Persian, Hebrew, Urdu, and Kurdish.
  - Searchable local dictation history (clearable, optional).
  - Synthesized start/stop/error sound cues and single-instance system tray integration.

## Architecture

```
TinyVoice.sln
├── native/
│   ├── tinyasr/                    # Sparse checkout of dkaraush/tinyasr (Rust, zero deps, C ABI v9)
│   └── build-native.ps1            # Builds standalone tinyasr.dll (win-x64)
├── src/
│   ├── TinyVoice.Core/             # UI-agnostic models, catalog (41 entries), abstractions, formatter, ModelRepository, DictationCoordinator
│   ├── TinyVoice.Engine.TinyAsr/   # Unsafe P/Invoke bindings, SafeHandles (ref-counted models/sessions), JSON event parser, TinyLID detector
│   ├── TinyVoice.Windows/          # NAudio 16 kHz capture, RegisterHotKey + Push-to-Talk WH_KEYBOARD_LL hook, SendInput/Clipboard injector, startup registry
│   └── TinyVoice.App/              # WPF (.NET 10) MVVM desktop app, Fluent-style Light/Dark themes, OverlayWindow HUD, TrayIconService
├── tests/
│   └── TinyVoice.Tests/            # xUnit tests (formatter, parser, catalog, GZip/SHA-256, settings, hotkeys, Win32 ABI, native DLL smoke test)
└── .vscode/                        # Tasks, launch configs, settings, recommended extensions
```

### Extensibility

Adding another ASR engine is straightforward: implement `ISpeechEngine` (and optionally `ILanguageDetector`) from `TinyVoice.Core.Abstractions` and swap the DI registration in `src/TinyVoice.App/App.xaml.cs`.

## Prerequisites

- **Windows 10 / 11 (x64)**
- **.NET 10 SDK** (`dotnet --version`)
- **VS Code** with the recommended extensions (`.vscode/extensions.json`: C# Dev Kit / C#; optional `rust-analyzer` if rebuilding native Rust code)
- **Rust toolchain** (only needed if rebuilding `tinyasr.dll` from source via `native/build-native.ps1`)

## Build, Test, and Run

### Quick Start (CLI)

```powershell
# 1. (Already built in this workspace) Rebuild native tinyasr.dll if needed:
powershell -NoProfile -ExecutionPolicy Bypass -File native/build-native.ps1

# 2. Restore & build the full solution:
dotnet build TinyVoice.sln

# 3. Run unit & native smoke tests:
dotnet test TinyVoice.sln

# 4. Run the WPF app:
dotnet run --project src/TinyVoice.App
```

### VS Code Workflow

Open the folder in VS Code (`code .`):
- Press **`Ctrl+Shift+B`** to run the default `build` task.
- Press **`F5`** to launch `TinyVoice (Debug)` (or select `Launch TinyVoice (Release)`).
- Use **Terminal → Run Task…** for `build-native`, `test`, `publish-win-x64`, or `clean`.

## First-Run Guide

1. Launch **TinyVoice** and click **Browse Models** (or open **Models** in the sidebar).
2. Download a language pack (e.g., `English · Spanish · Italian · Portuguese`, `English · Russian · Ukrainian`, `English · Persian`, `French · German`, `Japanese`, etc.).
   - Required `Silero VAD` (`1.9 MB`) downloads automatically with your first pack.
   - Optionally install `TinyPar` (`0.7 MB`) for automatic paragraph breaks and `TinyLID` (`3.9 MB`) for spoken language pre-selection in multilingual packs.
3. Click into any Windows application and press **`Ctrl+Alt+Space`** (or your custom shortcut in **Settings**) to start/stop offline dictation!

## Default Data Locations

All user data stays local under `%LocalAppData%\TinyVoice\`:
- `settings.json` — Preferences & hotkey settings
- `history.json` — Local dictation history (optional; can be disabled or cleared)
- `models\` — Uncompressed `.tzf`, `.onnx`, `.tpar`, `.bin` model files + `installed_models.json`
- `logs\error.log` — Diagnostic crash log (if an unexpected error occurs)

## Licensing & Attribution

- **TinyASR** (runtime library and quantized models in `TelegramMessenger/TinyASR`) is licensed under **GPL-3.0-or-later**. See `LICENSE` and `THIRD_PARTY_NOTICES.md`.
- **Silero VAD** is licensed under the **MIT License**.
- **TinyVoice** integrates TinyASR and models in compliance with GPL-3.0-or-later; source distribution obligations apply if redistributing binaries bundled with TinyASR or its models.
