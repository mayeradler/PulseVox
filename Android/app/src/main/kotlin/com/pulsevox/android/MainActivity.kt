package com.pulsevox.android

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.view.inputmethod.InputMethodManager
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.pulsevox.android.core.AppSettings
import com.pulsevox.android.core.FeedbackLinks
import com.pulsevox.android.core.GeminiTranscribeClient
import com.pulsevox.android.core.SettingsRepository
import com.pulsevox.android.ui.SettingsScreen
import com.pulsevox.android.ui.theme.PulseVoxTheme
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {

    private lateinit var settingsRepository: SettingsRepository
    private val geminiClient = GeminiTranscribeClient()

    private var hasMicPermission by mutableStateOf(false)
    private var isImeEnabled by mutableStateOf(false)
    private var connectionStatus by mutableStateOf<Pair<Boolean, String>?>(null)
    private var isTestingConnection by mutableStateOf(false)

    private val micPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { granted ->
        hasMicPermission = granted
        if (!granted) {
            Toast.makeText(this, "Microphone permission is required for dictation.", Toast.LENGTH_SHORT).show()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        settingsRepository = SettingsRepository.getInstance(this)
        val appVersion = resolveAppVersion()
        val osVersion = "Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})"
        refreshSystemStatus()

        enableEdgeToEdge()
        setContent {
            val settings by settingsRepository.settings.collectAsState()
            val scope = rememberCoroutineScope()
            val lifecycleOwner = LocalLifecycleOwner.current

            DisposableEffect(lifecycleOwner) {
                val observer = LifecycleEventObserver { _, event ->
                    if (event == Lifecycle.Event.ON_RESUME) {
                        refreshSystemStatus()
                        settingsRepository.reload()
                    }
                }
                lifecycleOwner.lifecycle.addObserver(observer)
                onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
            }

            PulseVoxTheme {
                SettingsScreen(
                    settings = settings,
                    hasMicPermission = hasMicPermission,
                    isImeEnabled = isImeEnabled,
                    connectionStatus = connectionStatus,
                    isTestingConnection = isTestingConnection,
                    onRequestMicPermission = {
                        micPermissionLauncher.launch(Manifest.permission.RECORD_AUDIO)
                    },
                    onOpenKeyboardSettings = {
                        startActivity(Intent(Settings.ACTION_INPUT_METHOD_SETTINGS))
                    },
                    onSaveApiKey = { key ->
                        val saved = settingsRepository.updateApiKey(key)
                        connectionStatus = null
                        val message = if (saved) {
                            "API key saved encrypted on device."
                        } else {
                            "Could not encrypt API key on this device."
                        }
                        Toast.makeText(this, message, Toast.LENGTH_SHORT).show()
                    },
                    onTestConnection = { key ->
                        if (!isTestingConnection) {
                            isTestingConnection = true
                            connectionStatus = null
                            scope.launch {
                                val draftKey = key.trim()
                                val effectiveKey = draftKey.ifEmpty { settings.apiKey }
                                val result = geminiClient.testConnection(
                                    apiKey = effectiveKey,
                                    modelId = settings.modelId
                                )
                                connectionStatus = if (result.first && draftKey.isNotEmpty() && draftKey != settings.apiKey) {
                                    true to "${result.second} (Tap Save Key to apply)"
                                } else {
                                    result
                                }
                                isTestingConnection = false
                            }
                        }
                    },
                    onUpdateSettings = { transform ->
                        val previousModelId = settings.modelId
                        settingsRepository.updateSettings(transform)
                        if (settingsRepository.settings.value.modelId != previousModelId) {
                            connectionStatus = null
                        }
                    },
                    onCopyHistory = { text ->
                        val clipboard = getSystemService(CLIPBOARD_SERVICE) as? ClipboardManager
                        clipboard?.setPrimaryClip(ClipData.newPlainText("PulseVox", text))
                        Toast.makeText(this, "Copied to clipboard", Toast.LENGTH_SHORT).show()
                    },
                    onClearHistory = {
                        settingsRepository.clearHistory()
                    },
                    appVersion = appVersion,
                    onReportBug = {
                        openExternalUrl(
                            FeedbackLinks.buildBugReportUrl(
                                version = appVersion,
                                osVersion = osVersion,
                                modelId = settings.modelId
                            )
                        )
                    },
                    onSendFeedback = {
                        openExternalUrl(FeedbackLinks.buildFeedbackUrl(version = appVersion))
                    }
                )
            }
        }
    }

    private fun refreshSystemStatus() {
        hasMicPermission = ContextCompat.checkSelfPermission(
            this,
            Manifest.permission.RECORD_AUDIO
        ) == PackageManager.PERMISSION_GRANTED

        val imm = getSystemService(INPUT_METHOD_SERVICE) as? InputMethodManager
        isImeEnabled = imm?.enabledInputMethodList?.any {
            it.packageName == packageName
        } == true
    }

    private fun resolveAppVersion(): String {
        return try {
            val info = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                packageManager.getPackageInfo(packageName, PackageManager.PackageInfoFlags.of(0))
            } else {
                @Suppress("DEPRECATION")
                packageManager.getPackageInfo(packageName, 0)
            }
            info.versionName?.takeIf { it.isNotBlank() } ?: FeedbackLinks.DEFAULT_VERSION
        } catch (_: Exception) {
            FeedbackLinks.DEFAULT_VERSION
        }
    }

    private fun openExternalUrl(url: String) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        } catch (_: Exception) {
            Toast.makeText(this, "Could not open browser.", Toast.LENGTH_SHORT).show()
        }
    }
}
