<p align="center">
  <img src="../Windows/Assets/AirDictate.png" width="104" alt="PulseVox Icon" />
</p>

# PulseVox for Android

**System-wide Voice Keyboard powered by Gemini Transcribe 1** — a native **Android `InputMethodService`** for Pixel and Android devices.

Keep **Gboard** as your default keyboard—tap the bottom-right keyboard switcher icon anytime to open AirDictate's dark voice panel, speak naturally, and insert clean text directly at your cursor.

## Features

- **Zero Floating Bubbles:** Runs as a clean native `InputMethodService` right in the keyboard area.
- **Direct Cursor Insertion:** Uses `InputConnection.commitText()`—no clipboard overwriting and no Accessibility permissions needed.
- **Gemini Transcribe 1:** Sends 16 kHz mono WAV directly over HTTPS to `gemini-transcribe-1` (with automatic HTTP 400 fallback retry).
- **Android Keystore Encryption:** Stores your API key encrypted with hardware-backed AES-256-GCM (`AndroidKeyStore`).
- **Live 14-Bar Waveform:** Responsive audio meter flanked around the mic button with optional **Auto-Listen on Switch** and **Auto-Return to Gboard**.
- **Pixel Haptics & Optional Chimes:** Subtle tactile ticks by default, plus optional soft tones and volume control.
- **Built-in Controls:** One-tap **Undo**, repeating **Backspace**, smart **Send/Search/Go/Enter**, and **Gboard** switch button.
- **Recent History & Quick Test Pad:** Copy recent dictations or test right inside the AirDictate settings app.

## Build & Test

Requires OpenJDK 21 and the Android SDK (`platform-tools`, `platforms/android-36`, `build-tools/36.0.0`).

```powershell
cd Android
.\gradlew.bat testDebugUnitTest
.\gradlew.bat assembleDebug
```

The debug APK is generated at:
`Android\app\build\outputs\apk\debug\app-debug.apk`

## Install on Your Pixel

### Option 1: USB / `adb`
1. Enable **Developer Options** and **USB Debugging** on your Pixel.
2. Connect via USB and run:
   ```powershell
   & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r app\build\outputs\apk\debug\app-debug.apk
   ```

### Option 2: File Transfer
Copy `app-debug.apk` to your Pixel (Google Drive, Quick Share, or USB) and tap it to install.

## First-Time Setup on Pixel

1. Open **AirDictate** and follow the 3-step checklist:
   - Grant **Microphone permission**.
   - Tap **Open** to go to **Settings → System → Keyboard → On-screen keyboard** and toggle **AirDictate Voice** ON *(keep Gboard as your default!)*.
   - Paste your **Google AI Studio API key** and tap **Save Key** → **Test**.
2. In any app (Messages, WhatsApp, Gmail, Chrome, or the built-in Quick Test Pad), tap the tiny **keyboard switcher icon** in the bottom-right corner to switch to AirDictate Voice.
