# AirDictate for Android

This folder will hold the **AirDictate Android Voice Keyboard** (`InputMethodService`) app.

## Planned Architecture

- **Custom Voice Keyboard (`InputMethodService`):** Keep Gboard as your default keyboard and switch to AirDictate with one tap on the bottom-right keyboard switcher icon—no floating overlay bubble.
- **Direct Cursor Insertion:** Uses Android's `InputConnection.commitText()` to insert clean transcribed text directly into the active app.
- **Google AI Studio (Gemini API):** Connects directly over HTTPS to `gemini-transcribe-1`, `gemini-flash-latest`, or `gemini-3.8-flash` using your API key stored encrypted via **Android Keystore**.
- **Extras:** Optional Auto-Listen on switch, Pixel haptics, optional chimes, live waveform, one-tap Undo, writing styles, custom vocabulary, and a quick button back to Gboard.
