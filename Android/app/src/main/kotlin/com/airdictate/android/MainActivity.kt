package com.airdictate.android

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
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
import com.airdictate.android.core.AppSettings
import com.airdictate.android.core.GeminiTranscribeClient
import com.airdictate.android.core.SettingsRepository
import com.airdictate.android.ui.SettingsScreen
import com.airdictate.android.ui.theme.AirDictateTheme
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

            AirDictateTheme {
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
                        settingsRepository.updateApiKey(key)
                        connectionStatus = null
                        Toast.makeText(this, "API key saved encrypted on device.", Toast.LENGTH_SHORT).show()
                    },
                    onTestConnection = { key ->
                        if (!isTestingConnection) {
                            isTestingConnection = true
                            connectionStatus = null
                            scope.launch {
                                val effectiveKey = key.trim().ifEmpty { settings.apiKey }
                                connectionStatus = geminiClient.testConnection(
                                    apiKey = effectiveKey,
                                    modelId = AppSettings.DEFAULT_MODEL_ID
                                )
                                isTestingConnection = false
                            }
                        }
                    },
                    onUpdateSettings = { transform ->
                        settingsRepository.updateSettings(transform)
                    },
                    onCopyHistory = { text ->
                        val clipboard = getSystemService(CLIPBOARD_SERVICE) as? ClipboardManager
                        clipboard?.setPrimaryClip(ClipData.newPlainText("AirDictate", text))
                        Toast.makeText(this, "Copied to clipboard", Toast.LENGTH_SHORT).show()
                    },
                    onClearHistory = {
                        settingsRepository.clearHistory()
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
}
