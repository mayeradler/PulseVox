<p align="center">
  <img src="../Windows/Assets/PulseVox.png" width="104" alt="PulseVox Icon" />
</p>

# PulseVox for Android

**System-wide Voice Keyboard powered by Gemini Transcribe 1 & Live** — a native **Android `InputMethodService`** for Android devices.

Keep **your default keyboard** active—tap the bottom-right keyboard switcher icon anytime to open PulseVox's dark voice panel, speak naturally, and insert clean text directly at your cursor.

## Features

- **Zero Floating Bubbles:** Runs as a clean native `InputMethodService` right in the keyboard area.
- **Direct Cursor Insertion:** Uses `InputConnection.commitText()`—no clipboard overwriting and no Accessibility permissions needed.
- **Standard & Live Dictation Modes:** Switch between **`gemini-transcribe-1`** (16 kHz mono WAV over HTTPS with automatic HTTP 400 fallback retry) and **`gemini-transcribe-live-1`** (real-time WebSocket streaming directly into the active text field as you speak).
- **Android Keystore Encryption:** Stores your API key encrypted with hardware-backed AES-256-GCM (`AndroidKeyStore`) in a masked input field with copy/cut disabled.
- **Live 14-Bar Waveform:** Responsive audio meter flanked around the mic button with optional **Auto-Listen on Switch** and **Auto-Return to Previous Keyboard**.
- **Configurable Max Recording Length:** Choose a 1–5 minute cap that automatically stops recording, finishes transcription, and inserts your text.
- **Haptic Feedback & Media-Volume Chimes:** Subtle tactile ticks by default, plus optional soft chimes routed through the Media audio stream (so they work even when your phone is on Vibrate) with adjustable volume.
- **Built-in Controls:** One-tap **Undo**, repeating **Backspace**, smart **Send/Search/Go/Enter**, and **Keyboard** switch button.
- **Recent History & Quick Test Pad:** Copy recent dictations or test right inside the PulseVox settings app.

## Build & Test

Requires OpenJDK 21 and the Android SDK (`platform-tools`, `platforms/android-36`, `build-tools/36.0.0`).

```powershell
cd Android
.\gradlew.bat testDebugUnitTest
.\gradlew.bat assembleDebug
```

The debug APK is generated at:
`Android\app\build\outputs\apk\debug\app-debug.apk`

## Install on Android

### Option 1: USB / `adb`
1. Enable **Developer Options** and **USB Debugging** on your Android phone.
2. Connect via USB and run:
   ```powershell
   & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r app\build\outputs\apk\debug\app-debug.apk
   ```

### Option 2: File Transfer
Copy `app-debug.apk` to your Android phone (Google Drive, Quick Share, or USB) and tap it to install.

### Option 3: Direct Download on Your Phone (No Computer Required)
1. On your Android phone, tap **[Download PulseVox.apk](https://github.com/mayeradler/PulseVox/releases/latest/download/PulseVox.apk)** (or browse [All Releases](https://github.com/mayeradler/PulseVox/releases)).
2. Open the downloaded **`PulseVox.apk`** file. *(Android will ask once to allow **Install unknown apps** for your browser.)*
3. Tap **Install**, then open **PulseVox** and follow the setup checklist below.

## First-Time Setup on Android

1. Open **PulseVox** and follow the 3-step checklist:
   - Grant **Microphone permission**.
   - Tap **Open** to go to **Settings → System → Keyboard → On-screen keyboard** and toggle **PulseVox Voice** ON *(keep your main keyboard as default!)*.
   - Paste your **Google AI Studio API key** and tap **Save Key** → **Test**.
2. In any app (Messages, WhatsApp, Gmail, Chrome, or the built-in Quick Test Pad), tap the tiny **keyboard switcher icon** in the bottom-right corner to switch to PulseVox Voice.
