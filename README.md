<p align="center">
  <img src="Windows/Assets/AirDictate.png" width="112" alt="PulseVox Icon" />
</p>

<h1 align="center">PulseVox</h1>

<p align="center">
  <strong>System-wide push-to-talk powered by Gemini</strong>
</p>

<p align="center">
  Hold or tap to speak anywhere, and let Gemini clean up filler words, apply self-corrections, and insert crisp text straight at your cursor.
</p>

---

## Platforms

### Windows — [`Windows/`](Windows/README.md)
Native **Windows (.NET 9 WPF)** system-tray dictation app *(currently built as `AirDictate.exe`)*:
- **System-Wide Push-to-Talk:** Works in any Windows app via clipboard-paste while automatically restoring your previous clipboard.
- **Tap-vs-Hold (`200 ms` default):** Share **Mouse 4** between browser **Back** (quick click) and dictation (hold slightly longer).
- **Pre-Warmed Mic & Live Waveform Pill:** Instant start with a non-focus-stealing dark glass floating pill and 14-bar live waveform.
- **6 Built-In Chimes & Encrypted Key:** Adjustable volume/preview and local **Windows DPAPI** API key storage.

### Android — [`Android/`](Android/README.md)
Native **Android Voice Keyboard (`InputMethodService`)** for Android devices — **also works system-wide across every app** (Messages, WhatsApp, Gmail, Chrome, and more) right alongside your default keyboard:
- **Zero Floating Bubbles:** Tap the bottom-right keyboard switcher icon to open the dark glass voice panel in the keyboard area.
- **Gemini Transcribe 1:** Fast HTTPS transcription via `gemini-transcribe-1` with direct cursor insertion (`InputConnection.commitText()`).
- **Mobile-Friendly Controls:** Optional Auto-Listen on Switch, Auto-Return to Previous Keyboard, haptic feedback, optional chimes, live 14-bar waveform, and one-tap Undo.
- **Encrypted Key Storage:** Saved locally with **Android Keystore** AES-256-GCM encryption.

## Getting Started

1. Grab a free or paid API key from [Google AI Studio](https://aistudio.google.com/apikey).
2. Follow the setup guide for your platform:
   - [PulseVox for Windows](Windows/README.md)
   - [PulseVox for Android](Android/README.md)

Your API key is always stored locally and encrypted (Windows DPAPI / Android Keystore) — never hardcoded or committed to this repository.
