package com.pulsevox.android.core

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import org.json.JSONArray
import org.json.JSONObject

class SettingsRepository private constructor(
    context: Context,
    private val secretStore: SecretStore
) {
    private val prefs = context.applicationContext.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
    private val _settings = MutableStateFlow(loadFromDisk())
    val settings: StateFlow<AppSettings> = _settings.asStateFlow()

    fun reload() {
        _settings.value = loadFromDisk()
    }

    fun updateApiKey(apiKey: String): Boolean {
        val trimmed = apiKey.trim()
        if (!secretStore.saveApiKey(trimmed)) {
            return false
        }
        _settings.value = _settings.value.copy(apiKey = trimmed)
        return true
    }

    fun updateSettings(transform: (AppSettings) -> AppSettings) {
        val updated = transform(_settings.value).let {
            it.copy(
                modelId = AppSettings.sanitizeModelId(it.modelId),
                chimeVolume = it.chimeVolume.coerceIn(0, 100),
                maxRecordingMinutes = it.maxRecordingMinutes.coerceIn(
                    AppSettings.MIN_RECORDING_MINUTES,
                    AppSettings.MAX_RECORDING_MINUTES
                )
            )
        }
        prefs.edit()
            .putString(KEY_MODEL_ID, updated.modelId)
            .putBoolean(KEY_AUTO_LISTEN, updated.autoListenOnSwitch)
            .putBoolean(KEY_AUTO_SWITCH_BACK, updated.autoSwitchBackAfterDictation)
            .putBoolean(KEY_HAPTICS, updated.hapticsEnabled)
            .putBoolean(KEY_PLAY_CHIMES, updated.playChimes)
            .putInt(KEY_CHIME_VOLUME, updated.chimeVolume)
            .putInt(KEY_MAX_RECORDING_MINUTES, updated.maxRecordingMinutes)
            .apply()
        _settings.value = updated
    }

    fun addHistoryEntry(text: String, modelUsed: String = AppSettings.DEFAULT_MODEL_ID) {
        val clean = text.trim()
        if (clean.isEmpty()) return

        val entry = HistoryEntry(
            timestampMs = System.currentTimeMillis(),
            text = clean,
            modelUsed = modelUsed
        )
        val updatedHistory = (listOf(entry) + _settings.value.history)
            .take(AppSettings.MAX_HISTORY_ENTRIES)
        saveHistory(updatedHistory)
        _settings.value = _settings.value.copy(history = updatedHistory)
    }

    fun clearHistory() {
        prefs.edit().remove(KEY_HISTORY_JSON).apply()
        _settings.value = _settings.value.copy(history = emptyList())
    }

    private fun loadFromDisk(): AppSettings {
        return AppSettings(
            apiKey = secretStore.loadApiKey(),
            modelId = AppSettings.sanitizeModelId(
                prefs.getString(KEY_MODEL_ID, AppSettings.DEFAULT_MODEL_ID)
            ),
            autoListenOnSwitch = prefs.getBoolean(KEY_AUTO_LISTEN, true),
            autoSwitchBackAfterDictation = prefs.getBoolean(KEY_AUTO_SWITCH_BACK, false),
            hapticsEnabled = prefs.getBoolean(KEY_HAPTICS, true),
            playChimes = prefs.getBoolean(KEY_PLAY_CHIMES, false),
            chimeVolume = prefs.getInt(KEY_CHIME_VOLUME, 30).coerceIn(0, 100),
            maxRecordingMinutes = prefs.getInt(
                KEY_MAX_RECORDING_MINUTES,
                AppSettings.DEFAULT_MAX_RECORDING_MINUTES
            ).coerceIn(AppSettings.MIN_RECORDING_MINUTES, AppSettings.MAX_RECORDING_MINUTES),
            history = loadHistory()
        )
    }

    private fun saveHistory(history: List<HistoryEntry>) {
        val arr = JSONArray()
        for (item in history) {
            arr.put(
                JSONObject()
                    .put("timestampMs", item.timestampMs)
                    .put("text", item.text)
                    .put("modelUsed", item.modelUsed)
            )
        }
        prefs.edit().putString(KEY_HISTORY_JSON, arr.toString()).apply()
    }

    private fun loadHistory(): List<HistoryEntry> {
        val raw = prefs.getString(KEY_HISTORY_JSON, null) ?: return emptyList()
        return try {
            val arr = JSONArray(raw)
            buildList(arr.length()) {
                for (i in 0 until arr.length()) {
                    val obj = arr.optJSONObject(i) ?: continue
                    val text = obj.optString("text", "")
                    if (text.isNotEmpty()) {
                        add(
                            HistoryEntry(
                                timestampMs = obj.optLong("timestampMs", 0L),
                                text = text,
                                modelUsed = obj.optString("modelUsed", AppSettings.DEFAULT_MODEL_ID)
                            )
                        )
                    }
                }
            }
        } catch (_: Exception) {
            emptyList()
        }
    }

    companion object {
        private const val PREFS_NAME = "pulsevox_prefs"
        private const val KEY_MODEL_ID = "model_id"
        private const val KEY_AUTO_LISTEN = "auto_listen_on_switch"
        private const val KEY_AUTO_SWITCH_BACK = "auto_switch_back_after_dictation"
        private const val KEY_HAPTICS = "haptics_enabled"
        private const val KEY_PLAY_CHIMES = "play_chimes"
        private const val KEY_CHIME_VOLUME = "chime_volume"
        private const val KEY_MAX_RECORDING_MINUTES = "max_recording_minutes"
        private const val KEY_HISTORY_JSON = "history_json"

        @Volatile
        private var instance: SettingsRepository? = null

        fun getInstance(context: Context): SettingsRepository {
            return instance ?: synchronized(this) {
                instance ?: SettingsRepository(
                    context = context.applicationContext,
                    secretStore = KeystoreSecretStore(context.applicationContext)
                ).also { instance = it }
            }
        }
    }
}
