package com.pulsevox.android.ime

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.inputmethodservice.InputMethodService
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.view.KeyEvent
import android.view.View
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.platform.ComposeView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import androidx.lifecycle.setViewTreeLifecycleOwner
import androidx.savedstate.SavedStateRegistry
import androidx.savedstate.SavedStateRegistryController
import androidx.savedstate.SavedStateRegistryOwner
import androidx.savedstate.setViewTreeSavedStateRegistryOwner
import com.pulsevox.android.MainActivity
import com.pulsevox.android.core.AppSettings
import com.pulsevox.android.core.AudioRecorder
import com.pulsevox.android.core.ChimePlayer
import com.pulsevox.android.core.DictationState
import com.pulsevox.android.core.GeminiLiveSession
import com.pulsevox.android.core.GeminiTranscribeClient
import com.pulsevox.android.core.LiveTranscriptionSession
import com.pulsevox.android.core.SettingsRepository
import com.pulsevox.android.core.TextInsertFormatter
import com.pulsevox.android.ui.theme.PulseVoxTheme
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

class PulseVoxImeService : InputMethodService(), LifecycleOwner, SavedStateRegistryOwner {

    private val lifecycleRegistry = LifecycleRegistry(this)
    private val savedStateRegistryController = SavedStateRegistryController.create(this)
    private val imeScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    private lateinit var settingsRepository: SettingsRepository
    private val audioRecorder = AudioRecorder()
    private val geminiClient = GeminiTranscribeClient()
    private val chimePlayer = ChimePlayer()

    private val uiState = MutableStateFlow(VoiceKeyboardState())
    private var lastCommittedText: String = ""
    private var activeLiveSession: LiveTranscriptionSession? = null
    private var recordingSettings: AppSettings? = null
    private var transcribeJob: Job? = null
    private var liveBeforeChar: Char? = null
    private var hasComposingText: Boolean = false
    private var currentImeAction: Int = EditorInfo.IME_ACTION_NONE
    private var currentNoEnterAction: Boolean = false

    override val lifecycle: Lifecycle
        get() = lifecycleRegistry

    override val savedStateRegistry: SavedStateRegistry
        get() = savedStateRegistryController.savedStateRegistry

    override fun onCreate() {
        super.onCreate()
        savedStateRegistryController.performRestore(null)
        lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_CREATE)
        settingsRepository = SettingsRepository.getInstance(this)
        imeScope.launch {
            settingsRepository.settings.collect { latest ->
                uiState.update { current ->
                    if (current.dictationState == DictationState.Listening ||
                        current.dictationState == DictationState.Processing
                    ) {
                        current
                    } else {
                        current.copy(
                            missingApiKey = latest.apiKey.isBlank(),
                            modelLabel = AppSettings.displayNameForModel(latest.modelId)
                        )
                    }
                }
            }
        }
    }

    override fun onCreateInputView(): View {
        val decorView = window?.window?.decorView
        decorView?.setViewTreeLifecycleOwner(this)
        decorView?.setViewTreeSavedStateRegistryOwner(this)

        return ComposeView(this).apply {
            setViewTreeLifecycleOwner(this@PulseVoxImeService)
            setViewTreeSavedStateRegistryOwner(this@PulseVoxImeService)
            setContent {
                val state by uiState.collectAsState()
                PulseVoxTheme {
                    VoiceKeyboardPanel(
                        state = state,
                        onMicClick = ::handleMicClick,
                        onCancelClick = ::cancelRecording,
                        onSwitchKeyboard = ::switchToPreviousKeyboard,
                        onUndo = ::undoLastDictation,
                        onBackspace = ::handleBackspace,
                        onAction = ::handleEditorAction,
                        onOpenSettings = ::openSettingsActivity
                    )
                }
            }
        }
    }

    override fun onWindowShown() {
        super.onWindowShown()
        lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_START)
        lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_RESUME)
    }

    override fun onWindowHidden() {
        cancelRecording()
        lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_PAUSE)
        lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_STOP)
        super.onWindowHidden()
    }

    override fun onStartInputView(info: EditorInfo?, restarting: Boolean) {
        super.onStartInputView(info, restarting)
        cancelRecording()
        settingsRepository.reload()
        val settings = settingsRepository.settings.value
        val hasMic = hasMicPermission()
        val hasKey = settings.apiKey.isNotBlank()

        updateEditorAction(info)

        uiState.update {
            it.copy(
                missingMicPermission = !hasMic,
                missingApiKey = !hasKey,
                canUndo = lastCommittedText.isNotEmpty(),
                dictationState = DictationState.Idle,
                modelLabel = AppSettings.displayNameForModel(settings.modelId),
                waveformBars = List(WAVE_BAR_COUNT) { 0.14f },
                statusMessage = when {
                    !hasMic -> "Microphone permission required"
                    !hasKey -> "Gemini API key required"
                    else -> "Tap mic to dictate"
                }
            )
        }

        if (!restarting && hasMic && hasKey && settings.autoListenOnSwitch) {
            startRecording()
        }
    }

    override fun onFinishInputView(finishingInput: Boolean) {
        cancelRecording()
        super.onFinishInputView(finishingInput)
    }

    override fun onDestroy() {
        cancelRecording()
        imeScope.cancel()
        lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_DESTROY)
        super.onDestroy()
    }

    private fun handleMicClick() {
        when (uiState.value.dictationState) {
            DictationState.Listening -> stopAndTranscribe()
            DictationState.Processing -> Unit
            else -> {
                if (!hasMicPermission() || settingsRepository.settings.value.apiKey.isBlank()) {
                    openSettingsActivity()
                } else {
                    startRecording()
                }
            }
        }
    }

    private fun startRecording() {
        if (audioRecorder.isRecording) return
        val settings = settingsRepository.settings.value
        recordingSettings = settings
        val isLive = AppSettings.isLiveModel(settings.modelId)

        var liveSession: LiveTranscriptionSession? = null
        if (isLive) {
            liveBeforeChar = currentInputConnection?.getTextBeforeCursor(1, 0)?.firstOrNull()
            hasComposingText = false
            val session = GeminiLiveSession()
            activeLiveSession = session
            liveSession = session
            session.start(imeScope, settings.modelId, settings.apiKey) { transcript ->
                imeScope.launch {
                    if (activeLiveSession === session && uiState.value.dictationState == DictationState.Listening) {
                        val formatted = TextInsertFormatter.formatForInsertion(transcript, liveBeforeChar)
                        if (formatted.isNotEmpty()) {
                            currentInputConnection?.setComposingText(formatted, 1)
                            hasComposingText = true
                        }
                    }
                }
            }
        }

        val started = audioRecorder.start(
            scope = imeScope,
            recordWavBuffer = !isLive,
            maxDurationMs = settings.maxRecordingMinutes * 60_000L,
            onPcmChunk = if (isLive) { chunk -> liveSession?.enqueuePcmChunk(chunk) } else null,
            onMaxDurationReached = {
                imeScope.launch {
                    if (audioRecorder.isRecording && uiState.value.dictationState == DictationState.Listening) {
                        stopAndTranscribe()
                    }
                }
            }
        ) { amplitude ->
            pushWaveformSample(amplitude)
        }
        if (!started) {
            recordingSettings = null
            if (liveSession != null) {
                liveSession.abort()
                if (activeLiveSession === liveSession) {
                    activeLiveSession = null
                }
            }
            liveBeforeChar = null
            hasComposingText = false
            uiState.update {
                it.copy(
                    dictationState = DictationState.Error,
                    statusMessage = "Couldn't open microphone"
                )
            }
            if (settings.playChimes) chimePlayer.playError(imeScope, settings.chimeVolume)
            return
        }

        if (settings.hapticsEnabled) vibrateTick(strong = false)
        if (settings.playChimes) chimePlayer.playStart(imeScope, settings.chimeVolume)

        uiState.update {
            it.copy(
                dictationState = DictationState.Listening,
                modelLabel = AppSettings.displayNameForModel(settings.modelId),
                statusMessage = "Listening... tap stop when done"
            )
        }
    }

    private fun stopAndTranscribe() {
        if (!audioRecorder.isRecording) return
        val settings = recordingSettings ?: settingsRepository.settings.value
        recordingSettings = null
        val liveSession = activeLiveSession
        activeLiveSession = null

        if (settings.hapticsEnabled) vibrateTick(strong = false)
        if (settings.playChimes) chimePlayer.playStop(imeScope, settings.chimeVolume)

        uiState.update {
            it.copy(
                dictationState = DictationState.Processing,
                statusMessage = "Transcribing...",
                waveformBars = List(WAVE_BAR_COUNT) { 0.14f }
            )
        }

        transcribeJob?.cancel()
        transcribeJob = imeScope.launch {
            val currentJob = coroutineContext[Job]
            try {
                val recorded = audioRecorder.stopAndGetWav()
                if (recorded.durationMs < MIN_DURATION_MS ||
                    recorded.pcmByteCount == 0L ||
                    (liveSession == null && recorded.wavBytes.size <= 44)
                ) {
                    liveSession?.abort()
                    clearComposingText()
                    uiState.update {
                        it.copy(
                            dictationState = DictationState.Idle,
                            statusMessage = "Too short — tap mic to try again"
                        )
                    }
                    return@launch
                }

                val result = if (liveSession != null) {
                    liveSession.finish()
                } else {
                    geminiClient.transcribe(
                        wavBytes = recorded.wavBytes,
                        apiKey = settings.apiKey,
                        modelId = settings.modelId
                    )
                }

                ensureActive()
                result.fold(
                    onSuccess = { rawText ->
                        if (rawText.isBlank()) {
                            clearComposingText()
                            uiState.update {
                                it.copy(
                                    dictationState = DictationState.Idle,
                                    statusMessage = "No speech detected"
                                )
                            }
                            return@fold
                        }

                        val ic = currentInputConnection
                        val beforeChar = if (liveSession != null) {
                            liveBeforeChar
                        } else {
                            ic?.getTextBeforeCursor(1, 0)?.firstOrNull()
                        }
                        val formatted = TextInsertFormatter.formatForInsertion(rawText, beforeChar)
                        if (formatted.isNotEmpty()) {
                            ic?.commitText(formatted, 1)
                            hasComposingText = false
                            liveBeforeChar = null
                            lastCommittedText = formatted
                            settingsRepository.addHistoryEntry(rawText, settings.modelId)
                        } else {
                            clearComposingText()
                        }

                        if (settings.hapticsEnabled) vibrateTick(strong = true)

                        uiState.update {
                            it.copy(
                                dictationState = DictationState.Done,
                                statusMessage = "Inserted",
                                canUndo = lastCommittedText.isNotEmpty()
                            )
                        }

                        if (settings.autoSwitchBackAfterDictation) {
                            delay(350L)
                            switchToPreviousKeyboard()
                        } else {
                            delay(1200L)
                            if (uiState.value.dictationState == DictationState.Done) {
                                uiState.update {
                                    it.copy(
                                        dictationState = DictationState.Idle,
                                        statusMessage = "Tap mic to dictate"
                                    )
                                }
                            }
                        }
                    },
                    onFailure = { error ->
                        clearComposingText()
                        if (settings.playChimes) chimePlayer.playError(imeScope, settings.chimeVolume)
                        uiState.update {
                            it.copy(
                                dictationState = DictationState.Error,
                                statusMessage = error.message?.take(60) ?: "Transcription failed"
                            )
                        }
                    }
                )
            } finally {
                if (transcribeJob === currentJob) {
                    transcribeJob = null
                }
            }
        }
    }

    private fun clearComposingText() {
        if (hasComposingText) {
            currentInputConnection?.let { ic ->
                ic.setComposingText("", 1)
                ic.finishComposingText()
            }
            hasComposingText = false
        }
        liveBeforeChar = null
    }

    private fun cancelRecording() {
        val wasActive = audioRecorder.isRecording ||
            activeLiveSession != null ||
            transcribeJob != null ||
            uiState.value.dictationState == DictationState.Listening ||
            uiState.value.dictationState == DictationState.Processing

        transcribeJob?.cancel()
        transcribeJob = null

        activeLiveSession?.abort()
        activeLiveSession = null
        recordingSettings = null

        clearComposingText()

        if (audioRecorder.isRecording) {
            audioRecorder.cancel()
        }

        if (wasActive) {
            uiState.update {
                it.copy(
                    dictationState = DictationState.Idle,
                    statusMessage = "Cancelled — tap mic to dictate",
                    waveformBars = List(WAVE_BAR_COUNT) { 0.14f }
                )
            }
        }
    }

    private fun pushWaveformSample(amplitude: Float) {
        uiState.update { current ->
            val shifted = current.waveformBars.drop(1) + amplitude.coerceIn(0.08f, 1f)
            current.copy(waveformBars = shifted)
        }
    }

    private fun isBusy(): Boolean {
        val state = uiState.value.dictationState
        return state == DictationState.Listening || state == DictationState.Processing
    }

    private fun undoLastDictation() {
        if (isBusy()) return
        val last = lastCommittedText
        if (last.isEmpty()) return
        val ic = currentInputConnection ?: return
        val before = ic.getTextBeforeCursor(last.length, 0)?.toString()
        if (before == last) {
            ic.deleteSurroundingText(last.length, 0)
            lastCommittedText = ""
            uiState.update {
                it.copy(
                    canUndo = false,
                    statusMessage = "Undid last dictation"
                )
            }
        } else {
            lastCommittedText = ""
            uiState.update { it.copy(canUndo = false) }
        }
    }

    private fun handleBackspace() {
        if (isBusy()) return
        val ic = currentInputConnection ?: return
        val selected = ic.getSelectedText(0)
        if (!selected.isNullOrEmpty()) {
            ic.commitText("", 1)
        } else {
            ic.deleteSurroundingText(1, 0)
        }
    }

    private fun handleEditorAction() {
        if (isBusy()) return
        val ic = currentInputConnection ?: return
        val hasAction = !currentNoEnterAction &&
            currentImeAction != EditorInfo.IME_ACTION_NONE &&
            currentImeAction != EditorInfo.IME_ACTION_UNSPECIFIED

        if (hasAction) {
            ic.performEditorAction(currentImeAction)
        } else {
            ic.sendKeyEvent(KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_ENTER))
            ic.sendKeyEvent(KeyEvent(KeyEvent.ACTION_UP, KeyEvent.KEYCODE_ENTER))
        }
    }

    private fun switchToPreviousKeyboard() {
        cancelRecording()
        val switchedPrev = try {
            switchToPreviousInputMethod()
        } catch (_: Exception) {
            false
        }
        if (switchedPrev) return

        val switchedNext = try {
            switchToNextInputMethod(false)
        } catch (_: Exception) {
            false
        }
        if (switchedNext) return

        val imm = getSystemService(INPUT_METHOD_SERVICE) as? InputMethodManager
        imm?.showInputMethodPicker()
    }

    private fun openSettingsActivity() {
        cancelRecording()
        val intent = Intent(this, MainActivity::class.java).apply {
            addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP)
        }
        startActivity(intent)
    }

    private fun updateEditorAction(info: EditorInfo?) {
        val options = info?.imeOptions ?: 0
        currentNoEnterAction = (options and EditorInfo.IME_FLAG_NO_ENTER_ACTION) != 0
        currentImeAction = options and EditorInfo.IME_MASK_ACTION
        val label = if (currentNoEnterAction) {
            "Enter"
        } else {
            when (currentImeAction) {
                EditorInfo.IME_ACTION_SEND -> "Send"
                EditorInfo.IME_ACTION_SEARCH -> "Search"
                EditorInfo.IME_ACTION_GO -> "Go"
                EditorInfo.IME_ACTION_DONE -> "Done"
                EditorInfo.IME_ACTION_NEXT -> "Next"
                else -> "Enter"
            }
        }
        uiState.update { it.copy(actionLabel = label) }
    }

    private fun hasMicPermission(): Boolean {
        return ContextCompat.checkSelfPermission(
            this,
            Manifest.permission.RECORD_AUDIO
        ) == PackageManager.PERMISSION_GRANTED
    }

    private fun vibrateTick(strong: Boolean) {
        try {
            val vibrator = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                val manager = getSystemService(VIBRATOR_MANAGER_SERVICE) as? VibratorManager
                manager?.defaultVibrator
            } else {
                @Suppress("DEPRECATION")
                getSystemService(VIBRATOR_SERVICE) as? Vibrator
            } ?: return

            if (!vibrator.hasVibrator()) return
            val effectId = if (strong) {
                VibrationEffect.EFFECT_CLICK
            } else {
                VibrationEffect.EFFECT_TICK
            }
            vibrator.vibrate(VibrationEffect.createPredefined(effectId))
        } catch (_: Exception) {
            // Haptics are optional
        }
    }

    companion object {
        private const val WAVE_BAR_COUNT = 14
        private const val MIN_DURATION_MS = 250L
    }
}
