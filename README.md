<p align="center">
  <img src="Windows/Assets/PulseVox.png" width="112" alt="PulseVox Icon" />
</p>

<h1 align="center">PulseVox</h1>

<p align="center">
  <strong>System-wide push-to-talk powered by Gemini</strong>
</p>

<p align="center">
  Hold or tap to speak anywhere, and let Gemini clean up filler words, apply self-corrections, and insert crisp text straight at your cursor.
</p>

---

## Quick Start (Windows)

**[Download PulseVox.exe (Windows 64-bit)](https://github.com/mayeradler/PulseVox/releases/latest/download/PulseVox.exe)** · [All Releases](https://github.com/mayeradler/PulseVox/releases)

1. Download and double-click **`PulseVox.exe`** — it's a standalone single-file app with no installer or .NET runtime required. *(If Windows SmartScreen warns because the binary is unsigned, click **More info → Run anyway**.)*
2. Grab a free or paid API key from [Google AI Studio](https://aistudio.google.com/apikey) and paste it into the Settings window that opens automatically.
3. Pick your microphone and push-to-talk button, then start dictating in any app.

---

## Getting Started

1. Grab a free or paid API key from [Google AI Studio](https://aistudio.google.com/apikey).
2. Follow the setup guide for your platform:
   - [PulseVox for Windows](Windows/README.md)
   - [PulseVox for Android](Android/README.md)

Your API key is always stored locally and encrypted (Windows DPAPI / Android Keystore) — never hardcoded or committed to this repository.

---

## Platforms

### Windows — [`Windows/`](Windows/README.md)
Native **Windows (.NET 9 WPF)** system-tray dictation app:
- **Standard & Live Dictation Modes:** Choose between **`gemini-transcribe-1`** (fast batch REST transcription, paste on release) and **`gemini-transcribe-live-1`** (real-time WebSocket streaming that expands a live transcript right underneath the waveform as you speak, then pastes cleanly on release).
- **System-Wide Push-to-Talk:** Works in any Windows app via clipboard-paste while automatically restoring your previous clipboard.
- **Tap-vs-Hold (`200 ms` default):** Share **Mouse 4** between browser **Back** (quick click) and dictation (hold slightly longer).
- **Pre-Warmed Mic & Live Waveform Pill:** Instant start with a non-focus-stealing dark glass floating pill and 14-bar live waveform.
- **6 Built-In Chimes & Encrypted Key:** Adjustable volume/preview and local **Windows DPAPI** API key storage.

### Android — [`Android/`](Android/README.md)
Native **Android Voice Keyboard (`InputMethodService`)** for Android devices — **also works system-wide across every app** (Messages, WhatsApp, Gmail, Chrome, and more) right alongside your default keyboard:
- **Zero Floating Bubbles:** Tap the bottom-right keyboard switcher icon to open the dark glass voice panel in the keyboard area.
- **Standard & Live Dictation Modes:** Choose between **`gemini-transcribe-1`** (fast HTTPS transcription, insert on stop) and **`gemini-transcribe-live-1`** (real-time WebSocket streaming directly into the active text box as you speak, committing cleanly on stop via `InputConnection`).
- **Mobile-Friendly Controls:** Optional Auto-Listen on Switch, Auto-Return to Previous Keyboard, configurable max recording length (1–5 min auto-stop), haptic feedback, optional media-volume chimes, live 14-bar waveform, and one-tap Undo.
- **Encrypted Key Storage:** Saved locally with **Android Keystore** AES-256-GCM encryption in a masked, copy/cut-disabled input field.
