package com.pulsevox.android.core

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
    val maxRecordingMinutes: Int = DEFAULT_MAX_RECORDING_MINUTES,
    val history: List<HistoryEntry> = emptyList()
) {
    companion object {
        const val DEFAULT_MODEL_ID = "gemini-transcribe-1"
        const val DEFAULT_MODEL_DISPLAY_NAME = "Gemini Transcribe 1"
        const val LIVE_MODEL_ID = "gemini-transcribe-live-1"
        const val LIVE_MODEL_DISPLAY_NAME = "Gemini Transcribe Live"
        const val MIN_RECORDING_MINUTES = 1
        const val MAX_RECORDING_MINUTES = 5
        const val DEFAULT_MAX_RECORDING_MINUTES = 5
        const val MAX_HISTORY_ENTRIES = 50

        val CURATED_MODELS: List<String> = listOf(DEFAULT_MODEL_ID, LIVE_MODEL_ID)

        fun isLiveModel(modelId: String): Boolean =
            modelId.contains("live", ignoreCase = true)

        fun sanitizeModelId(modelId: String?): String {
            val trimmed = modelId?.trim().orEmpty()
            return CURATED_MODELS.firstOrNull { it.equals(trimmed, ignoreCase = true) }
                ?: DEFAULT_MODEL_ID
        }

        fun displayNameForModel(modelId: String): String =
            if (isLiveModel(modelId)) LIVE_MODEL_DISPLAY_NAME else DEFAULT_MODEL_DISPLAY_NAME
    }
}
