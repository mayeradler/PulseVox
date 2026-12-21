package com.pulsevox.android.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.ContentCopy
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.ErrorOutline
import androidx.compose.material.icons.rounded.Key
import androidx.compose.material.icons.rounded.Keyboard
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.Visibility
import androidx.compose.material.icons.rounded.VisibilityOff
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.tooling.preview.Preview
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pulsevox.android.R
import com.pulsevox.android.core.AppSettings
import com.pulsevox.android.core.FeedbackLinks
import com.pulsevox.android.core.HistoryEntry
import com.pulsevox.android.ui.theme.PulseBg
import com.pulsevox.android.ui.theme.PulseBorder
import com.pulsevox.android.ui.theme.PulseCyan
import com.pulsevox.android.ui.theme.PulseVoxTheme
import com.pulsevox.android.ui.theme.PulseGreen
import com.pulsevox.android.ui.theme.PulseIndigo
import com.pulsevox.android.ui.theme.PulseRed
import com.pulsevox.android.ui.theme.PulseSurface
import com.pulsevox.android.ui.theme.PulseSurfaceVariant
import com.pulsevox.android.ui.theme.PulseTextPrimary
import com.pulsevox.android.ui.theme.PulseTextSecondary
import java.text.DateFormat
import java.util.Date

@Composable
fun SettingsScreen(
    settings: AppSettings,
    hasMicPermission: Boolean,
    isImeEnabled: Boolean,
    connectionStatus: Pair<Boolean, String>?,
    isTestingConnection: Boolean,
    onRequestMicPermission: () -> Unit,
    onOpenKeyboardSettings: () -> Unit,
    onSaveApiKey: (String) -> Unit,
    onTestConnection: (String) -> Unit,
    onUpdateSettings: ((AppSettings) -> AppSettings) -> Unit,
    onCopyHistory: (String) -> Unit,
    onClearHistory: () -> Unit,
    appVersion: String = FeedbackLinks.DEFAULT_VERSION,
    onReportBug: () -> Unit = {},
    onSendFeedback: () -> Unit = {},
    modifier: Modifier = Modifier
) {
    var apiKeyDraft by remember(settings.apiKey) { mutableStateOf(settings.apiKey) }
    var showApiKey by remember { mutableStateOf(false) }
    var testPadText by remember { mutableStateOf("") }

    Column(
        modifier = modifier
            .fillMaxSize()
            .background(PulseBg)
            .safeDrawingPadding()
            .verticalScroll(rememberScrollState())
            .padding(horizontal = 18.dp, vertical = 16.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp)
    ) {
        // Header
        Row(
            verticalAlignment = Alignment.CenterVertically,
            modifier = Modifier.fillMaxWidth()
        ) {
            Image(
                painter = painterResource(id = R.drawable.ic_pulsevox_logo),
                contentDescription = "PulseVox icon",
                modifier = Modifier
                    .size(52.dp)
                    .clip(RoundedCornerShape(14.dp))
                    .border(1.dp, PulseBorder, RoundedCornerShape(14.dp))
            )
            Spacer(Modifier.width(14.dp))
            Column {
                Text(
                    text = "PulseVox",
                    color = PulseTextPrimary,
                    fontSize = 22.sp,
                    fontWeight = FontWeight.Bold
                )
                Text(
                    text = "${AppSettings.DEFAULT_MODEL_DISPLAY_NAME} Voice Keyboard",
                    color = PulseTextSecondary,
                    fontSize = 13.sp
                )
            }
        }

        // Setup Checklist Card
        PulseCard(title = "Setup Checklist") {
            ChecklistRow(
                icon = Icons.Rounded.Mic,
                title = "Microphone permission",
                subtitle = if (hasMicPermission) "Ready to record voice" else "Needed to capture dictation",
                isDone = hasMicPermission,
                actionLabel = "Allow",
                onAction = onRequestMicPermission
            )
            HorizontalDivider(color = PulseBorder, modifier = Modifier.padding(vertical = 8.dp))
            ChecklistRow(
                icon = Icons.Rounded.Keyboard,
                title = "Enable PulseVox Voice keyboard",
                subtitle = if (isImeEnabled) {
                    "Enabled — tap the keyboard switcher icon anytime to use PulseVox"
                } else {
                    "Keep your main keyboard as default, just toggle PulseVox Voice on"
                },
                isDone = isImeEnabled,
                actionLabel = "Open",
                onAction = onOpenKeyboardSettings
            )
            HorizontalDivider(color = PulseBorder, modifier = Modifier.padding(vertical = 8.dp))
            ChecklistRow(
                icon = Icons.Rounded.Key,
                title = "Gemini API key",
                subtitle = if (settings.apiKey.isNotBlank()) {
                    "Encrypted with Android Keystore"
                } else {
                    "Add your Google AI Studio key below"
                },
                isDone = settings.apiKey.isNotBlank(),
                actionLabel = null,
                onAction = {}
            )
        }

        // Gemini API Card
        PulseCard(title = "Gemini API") {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Box(
                    modifier = Modifier
                        .clip(RoundedCornerShape(8.dp))
                        .background(PulseIndigo.copy(alpha = 0.18f))
                        .border(1.dp, PulseIndigo.copy(alpha = 0.45f), RoundedCornerShape(8.dp))
                        .padding(horizontal = 10.dp, vertical = 4.dp)
                ) {
                    Text(
                        text = AppSettings.DEFAULT_MODEL_ID,
                        color = Color(0xFFC7D2FE),
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold
                    )
                }
                Text(
                    text = "Active model",
                    color = PulseTextSecondary,
                    fontSize = 12.sp
                )
            }

            Spacer(Modifier.height(10.dp))

            OutlinedTextField(
                value = apiKeyDraft,
                onValueChange = { apiKeyDraft = it },
                label = { Text("Google AI Studio API Key") },
                placeholder = { Text("AIza...") },
                singleLine = true,
                visualTransformation = if (showApiKey) VisualTransformation.None else PasswordVisualTransformation(),
                trailingIcon = {
                    IconButton(onClick = { showApiKey = !showApiKey }) {
                        Icon(
                            imageVector = if (showApiKey) Icons.Rounded.VisibilityOff else Icons.Rounded.Visibility,
                            contentDescription = if (showApiKey) "Hide API key" else "Show API key",
                            tint = PulseTextSecondary
                        )
                    }
                },
                colors = OutlinedTextFieldDefaults.colors(
                    focusedBorderColor = PulseIndigo,
                    unfocusedBorderColor = PulseBorder,
                    focusedTextColor = PulseTextPrimary,
                    unfocusedTextColor = PulseTextPrimary,
                    focusedLabelColor = Color(0xFFA5B4FC),
                    unfocusedLabelColor = PulseTextSecondary
                ),
                modifier = Modifier.fillMaxWidth()
            )

            Spacer(Modifier.height(10.dp))

            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Button(
                    onClick = { onSaveApiKey(apiKeyDraft) },
                    colors = ButtonDefaults.buttonColors(containerColor = PulseIndigo),
                    shape = RoundedCornerShape(10.dp),
                    modifier = Modifier.weight(1f)
                ) {
                    Text("Save Key", fontWeight = FontWeight.SemiBold)
                }

                OutlinedButton(
                    onClick = { onTestConnection(apiKeyDraft) },
                    enabled = !isTestingConnection,
                    border = BorderStroke(1.dp, PulseBorder),
                    shape = RoundedCornerShape(10.dp),
                    modifier = Modifier.weight(1f)
                ) {
                    if (isTestingConnection) {
                        CircularProgressIndicator(
                            strokeWidth = 2.dp,
                            color = PulseCyan,
                            modifier = Modifier.size(16.dp)
                        )
                        Spacer(Modifier.width(8.dp))
                    }
                    Text("Test", color = PulseTextPrimary)
                }
            }

            if (connectionStatus != null) {
                val (ok, msg) = connectionStatus
                Spacer(Modifier.height(10.dp))
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(10.dp))
                        .background(if (ok) PulseGreen.copy(alpha = 0.14f) else PulseRed.copy(alpha = 0.14f))
                        .padding(horizontal = 12.dp, vertical = 8.dp)
                ) {
                    Icon(
                        imageVector = if (ok) Icons.Rounded.CheckCircle else Icons.Rounded.ErrorOutline,
                        contentDescription = null,
                        tint = if (ok) PulseGreen else PulseRed,
                        modifier = Modifier.size(16.dp)
                    )
                    Spacer(Modifier.width(8.dp))
                    Text(
                        text = msg,
                        color = if (ok) PulseGreen else PulseRed,
                        fontSize = 12.sp
                    )
                }
            }
        }

        // Keyboard Behavior Card
        PulseCard(title = "Keyboard Behavior") {
            SettingToggleRow(
                title = "Auto-listen on switch",
                subtitle = "Start recording immediately when switching to PulseVox",
                checked = settings.autoListenOnSwitch,
                onCheckedChange = { checked ->
                    onUpdateSettings { it.copy(autoListenOnSwitch = checked) }
                }
            )
            HorizontalDivider(color = PulseBorder, modifier = Modifier.padding(vertical = 8.dp))
            SettingToggleRow(
                title = "Auto-return to previous keyboard",
                subtitle = "Switch back to your previous keyboard after inserting text",
                checked = settings.autoSwitchBackAfterDictation,
                onCheckedChange = { checked ->
                    onUpdateSettings { it.copy(autoSwitchBackAfterDictation = checked) }
                }
            )
            HorizontalDivider(color = PulseBorder, modifier = Modifier.padding(vertical = 8.dp))
            SettingToggleRow(
                title = "Haptic feedback",
                subtitle = "Subtle tactile tick on start, stop, and insert",
                checked = settings.hapticsEnabled,
                onCheckedChange = { checked ->
                    onUpdateSettings { it.copy(hapticsEnabled = checked) }
                }
            )
            HorizontalDivider(color = PulseBorder, modifier = Modifier.padding(vertical = 8.dp))
            SettingToggleRow(
                title = "Audio chimes",
                subtitle = "Play soft tones when recording starts and stops",
                checked = settings.playChimes,
                onCheckedChange = { checked ->
                    onUpdateSettings { it.copy(playChimes = checked) }
                }
            )
            if (settings.playChimes) {
                Spacer(Modifier.height(6.dp))
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween,
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Text(text = "Chime volume", color = PulseTextSecondary, fontSize = 12.sp)
                    Text(text = "${settings.chimeVolume}%", color = PulseTextPrimary, fontSize = 12.sp)
                }
                Slider(
                    value = settings.chimeVolume.toFloat(),
                    onValueChange = { vol ->
                        onUpdateSettings { it.copy(chimeVolume = vol.toInt()) }
                    },
                    valueRange = 0f..100f,
                    colors = SliderDefaults.colors(
                        thumbColor = PulseCyan,
                        activeTrackColor = PulseIndigo
                    )
                )
            }
        }

        // Quick Test Pad Card
        PulseCard(title = "Quick Test Pad") {
            Text(
                text = "Tap below, then tap the bottom-right keyboard icon to switch to PulseVox Voice and try a quick sentence.",
                color = PulseTextSecondary,
                fontSize = 12.sp
            )
            Spacer(Modifier.height(8.dp))
            OutlinedTextField(
                value = testPadText,
                onValueChange = { testPadText = it },
                placeholder = { Text("Your dictation will appear here...") },
                minLines = 3,
                colors = OutlinedTextFieldDefaults.colors(
                    focusedBorderColor = PulseCyan,
                    unfocusedBorderColor = PulseBorder,
                    focusedTextColor = PulseTextPrimary,
                    unfocusedTextColor = PulseTextPrimary
                ),
                modifier = Modifier.fillMaxWidth()
            )
        }

        // Recent Dictations Card
        PulseCard(
            title = "Recent Dictations",
            headerAction = {
                if (settings.history.isNotEmpty()) {
                    TextButton(
                        onClick = onClearHistory,
                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp)
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.DeleteOutline,
                            contentDescription = "Clear history",
                            tint = PulseTextSecondary,
                            modifier = Modifier.size(16.dp)
                        )
                        Spacer(Modifier.width(4.dp))
                        Text("Clear", color = PulseTextSecondary, fontSize = 12.sp)
                    }
                }
            }
        ) {
            if (settings.history.isEmpty()) {
                Text(
                    text = "No dictations yet. Your recent transcripts will appear here.",
                    color = PulseTextSecondary,
                    fontSize = 12.5.sp
                )
            } else {
                val timeFmt = remember { DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT) }
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    settings.history.take(15).forEach { entry ->
                        Row(
                            verticalAlignment = Alignment.Top,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(10.dp))
                                .background(PulseSurfaceVariant)
                                .padding(horizontal = 12.dp, vertical = 9.dp)
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = entry.text,
                                    color = PulseTextPrimary,
                                    fontSize = 13.sp
                                )
                                Spacer(Modifier.height(3.dp))
                                Text(
                                    text = timeFmt.format(Date(entry.timestampMs)),
                                    color = PulseTextSecondary,
                                    fontSize = 11.sp
                                )
                            }
                            IconButton(
                                onClick = { onCopyHistory(entry.text) },
                                modifier = Modifier.size(32.dp)
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.ContentCopy,
                                    contentDescription = "Copy text",
                                    tint = PulseTextSecondary,
                                    modifier = Modifier.size(16.dp)
                                )
                            }
                        }
                    }
                }
            }
        }

        // Feedback & Support Card
        PulseCard(
            title = "Feedback & Support",
            headerAction = {
                Text(
                    text = "v$appVersion",
                    color = PulseTextSecondary,
                    fontSize = 12.sp
                )
            }
        ) {
            Text(
                text = "Found a bug or have an idea? Open a pre-filled issue on GitHub (your API key and dictations are never included).",
                color = PulseTextSecondary,
                fontSize = 12.sp
            )
            Spacer(Modifier.height(10.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                OutlinedButton(
                    onClick = onReportBug,
                    border = BorderStroke(1.dp, PulseBorder),
                    shape = RoundedCornerShape(10.dp),
                    modifier = Modifier.weight(1f)
                ) {
                    Text("Report a Bug", color = PulseTextPrimary, fontSize = 12.5.sp)
                }
                OutlinedButton(
                    onClick = onSendFeedback,
                    border = BorderStroke(1.dp, PulseBorder),
                    shape = RoundedCornerShape(10.dp),
                    modifier = Modifier.weight(1f)
                ) {
                    Text("Send Feedback", color = PulseTextPrimary, fontSize = 12.5.sp)
                }
            }
        }

        Spacer(Modifier.height(12.dp))
    }
}

@Composable
private fun PulseCard(
    title: String,
    headerAction: (@Composable () -> Unit)? = null,
    content: @Composable () -> Unit
) {
    Surface(
        shape = RoundedCornerShape(18.dp),
        color = PulseSurface,
        border = BorderStroke(1.dp, PulseBorder),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(16.dp)) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
                modifier = Modifier.fillMaxWidth()
            ) {
                Text(
                    text = title,
                    color = PulseTextPrimary,
                    fontSize = 15.sp,
                    fontWeight = FontWeight.SemiBold
                )
                headerAction?.invoke()
            }
            Spacer(Modifier.height(12.dp))
            content()
        }
    }
}

@Composable
private fun ChecklistRow(
    icon: ImageVector,
    title: String,
    subtitle: String,
    isDone: Boolean,
    actionLabel: String?,
    onAction: () -> Unit
) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        modifier = Modifier.fillMaxWidth()
    ) {
        Box(
            contentAlignment = Alignment.Center,
            modifier = Modifier
                .size(36.dp)
                .clip(CircleShape)
                .background(if (isDone) PulseGreen.copy(alpha = 0.16f) else PulseSurfaceVariant)
        ) {
            Icon(
                imageVector = if (isDone) Icons.Rounded.CheckCircle else icon,
                contentDescription = null,
                tint = if (isDone) PulseGreen else PulseTextSecondary,
                modifier = Modifier.size(19.dp)
            )
        }
        Spacer(Modifier.width(12.dp))
        Column(modifier = Modifier.weight(1f)) {
            Text(text = title, color = PulseTextPrimary, fontSize = 13.5.sp, fontWeight = FontWeight.Medium)
            Text(text = subtitle, color = PulseTextSecondary, fontSize = 11.5.sp)
        }
        if (!isDone && actionLabel != null) {
            Spacer(Modifier.width(8.dp))
            Button(
                onClick = onAction,
                colors = ButtonDefaults.buttonColors(containerColor = PulseIndigo),
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp),
                shape = RoundedCornerShape(10.dp)
            ) {
                Text(text = actionLabel, fontSize = 12.sp)
            }
        }
    }
}

@Composable
private fun SettingToggleRow(
    title: String,
    subtitle: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit
) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.weight(1f)) {
            Text(text = title, color = PulseTextPrimary, fontSize = 13.5.sp, fontWeight = FontWeight.Medium)
            Text(text = subtitle, color = PulseTextSecondary, fontSize = 11.5.sp)
        }
        Spacer(Modifier.width(10.dp))
        Switch(
            checked = checked,
            onCheckedChange = onCheckedChange,
            colors = SwitchDefaults.colors(
                checkedThumbColor = Color.White,
                checkedTrackColor = PulseIndigo,
                uncheckedBorderColor = PulseBorder
            )
        )
    }
}

@Preview(showBackground = true, backgroundColor = 0xFF0B0D12, widthDp = 412, heightDp = 915)
@Composable
private fun SettingsScreenPreview() {
    PulseVoxTheme {
        SettingsScreen(
            settings = AppSettings(
                apiKey = "AIzaExample",
                playChimes = true,
                history = listOf(
                    HistoryEntry(System.currentTimeMillis(), "Hey, I'm running about ten minutes late.")
                )
            ),
            hasMicPermission = true,
            isImeEnabled = false,
            connectionStatus = true to "Connected successfully to gemini-transcribe-1.",
            isTestingConnection = false,
            onRequestMicPermission = {},
            onOpenKeyboardSettings = {},
            onSaveApiKey = {},
            onTestConnection = {},
            onUpdateSettings = {},
            onCopyHistory = {},
            onClearHistory = {},
            appVersion = "1.0.1"
        )
    }
}
