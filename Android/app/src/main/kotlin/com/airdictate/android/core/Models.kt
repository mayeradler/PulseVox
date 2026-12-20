package com.airdictate.android.core

enum class DictationState {
    Idle,
    Listening,
    Processing,
    Done,
    Error
}

data class HistoryEntry(
    val timestampMs: Long,
    val text: String,
    val modelUsed: String = AppSettings.DEFAULT_MODEL_ID
)

data class AppSettings(
    val apiKey: String = "",
    val modelId: String = DEFAULT_MODEL_ID,
    val autoListenOnSwitch: Boolean = true,
    val autoSwitchBackAfterDictation: Boolean = false,
    val hapticsEnabled: Boolean = true,
    val playChimes: Boolean = false,
    val chimeVolume: Int = 30,
    val history: List<HistoryEntry> = emptyList()
) {
    companion object {
        const val DEFAULT_MODEL_ID = "gemini-transcribe-1"
        const val DEFAULT_MODEL_DISPLAY_NAME = "Gemini Transcribe 1"
        const val MAX_HISTORY_ENTRIES = 50
    }
}
