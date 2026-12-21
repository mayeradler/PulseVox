<p align="center">
  <img src="Assets/PulseVox.png" width="112" alt="PulseVox Icon" />
</p>

# PulseVox for Windows

**System-wide push-to-talk powered by Gemini** — a lightweight, native **Windows (.NET 9 WPF)** system-tray AI dictation app.

Hold your trigger key or mouse button anywhere on Windows, speak naturally, and release—PulseVox transcribes, strips filler words, applies self-corrections, and inserts clean text directly at your cursor.

## Features

- **System-Wide Dictation:** Works in any Windows app via Win32 clipboard-paste (`SendInput` `Ctrl+V`) while automatically restoring your previous clipboard.
- **Tap-vs-Hold Delay (default `200 ms`):** Share a mouse button like **Mouse 4** between browser **Back** (quick click) and dictation (hold slightly longer). Quick clicks pass through cleanly via tagged `SendInput` replay.
- **Instant Start (Pre-Warmed Mic):** Keeps a lightweight `120 ms` PCM ring buffer warm so recording starts immediately after the hold threshold with zero hardware wake-up lag.
- **Floating Glass Waveform Pill:** Non-focus-stealing (`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`) dark pill with a live 14-bar audio waveform.
- **Gemini Multimodal & Smart Transcription:** Supports `gemini-flash-latest`, `gemini-3.8-flash`, and `gemini-transcribe-1` (with custom vocabulary, writing styles, and active-window app context).
- **6 Built-In Chime Sounds:** `Soft Glide`, `Bubble Pop`, `Glass Bell`, `Wood Tap`, `Two-Tone Chime`, and `Subtle Click`—44.1 kHz stereo with DAC wake-up padding and an adjustable volume slider + live preview.
- **Encrypted API Key Storage:** Saved locally in `%APPDATA%\PulseVox\settings.json` using **Windows DPAPI** (`CurrentUser`). Never stored in plaintext or in this repo.
- **Remapped Mouse Button Friendly:** Intentionally allows injected key events (`F13`–`F24`) so you can remap a Back or side button in your mouse software to avoid accidentally triggering its original action.

## Quick Download (No Setup Required)

**[Download PulseVox.exe (Windows 64-bit)](https://github.com/mayeradler/PulseVox/releases/latest/download/PulseVox.exe)** · [All Releases](https://github.com/mayeradler/PulseVox/releases)

1. Download and double-click **`PulseVox.exe`** — standalone single-file app (no installer or .NET runtime required).
   - *Windows SmartScreen note:* Because the `.exe` is unsigned, Windows may show a one-time warning. Click **More info → Run anyway**.
2. Grab a free or paid API key from [Google AI Studio](https://aistudio.google.com/apikey) and paste it into the Settings window that opens automatically.
3. Choose your microphone, trigger button, and chime, then start dictating in any app.

## Requirements

- Windows 10 / 11
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) (to build from source)
- A Google AI Studio API key (`https://aistudio.google.com/apikey`)

## Build & Run

```powershell
dotnet build PulseVox.csproj -c Release
dotnet test PulseVox.Tests\PulseVox.Tests.csproj -c Release
.\bin\Release\net9.0-windows\PulseVox.exe
```

On first launch, Settings opens automatically so you can paste your API key, pick a model, choose your microphone and trigger button, and customize your chime.

## Project Structure

- `Core/` — Global input hooks, `NAudio` 16 kHz recorder + ring buffer, `GeminiClient`, `ChimePlayer`, `SettingsStore` (DPAPI), `TextInjector`, `DictationOrchestrator`
- `UI/` — `FloatingPillWindow`, `SettingsWindow`, `TrayIconManager`
- `Assets/` — App icon (`PulseVox.png` and multi-res `PulseVox.ico`)
- `PulseVox.Tests/` — xUnit test suite
