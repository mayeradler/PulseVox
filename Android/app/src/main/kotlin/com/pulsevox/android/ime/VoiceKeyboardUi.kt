package com.pulsevox.android.ime

import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.Backspace
import androidx.compose.material.icons.automirrored.rounded.KeyboardReturn
import androidx.compose.material.icons.automirrored.rounded.Undo
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Keyboard
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.tooling.preview.Preview
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pulsevox.android.core.AppSettings
import com.pulsevox.android.core.DictationState
import com.pulsevox.android.ui.theme.PulseBorder
import com.pulsevox.android.ui.theme.PulseCyan
import com.pulsevox.android.ui.theme.PulseVoxTheme
import com.pulsevox.android.ui.theme.PulseGreen
import com.pulsevox.android.ui.theme.PulseIndigo
import com.pulsevox.android.ui.theme.PulsePanelBg
import com.pulsevox.android.ui.theme.PulseRed
import com.pulsevox.android.ui.theme.PulseSurfaceVariant
import com.pulsevox.android.ui.theme.PulseTextPrimary
import com.pulsevox.android.ui.theme.PulseTextSecondary
import com.pulsevox.android.ui.theme.PulseViolet
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

data class VoiceKeyboardState(
    val dictationState: DictationState = DictationState.Idle,
    val statusMessage: String = "Tap mic to dictate",
    val waveformBars: List<Float> = List(14) { 0.14f },
    val canUndo: Boolean = false,
    val actionLabel: String = "Enter",
    val missingMicPermission: Boolean = false,
    val missingApiKey: Boolean = false,
    val modelLabel: String = AppSettings.DEFAULT_MODEL_DISPLAY_NAME
)

@Composable
fun VoiceKeyboardPanel(
    state: VoiceKeyboardState,
    onMicClick: () -> Unit,
    onCancelClick: () -> Unit,
    onSwitchKeyboard: () -> Unit,
    onUndo: () -> Unit,
    onBackspace: () -> Unit,
    onAction: () -> Unit,
    onOpenSettings: () -> Unit,
    modifier: Modifier = Modifier
) {
    val dotColor = when (state.dictationState) {
        DictationState.Listening -> PulseCyan
        DictationState.Processing -> PulseViolet
        DictationState.Done -> PulseGreen
        DictationState.Error -> PulseRed
        DictationState.Idle -> PulseIndigo
    }

    val pulseTransition = rememberInfiniteTransition(label = "pulse")
    val haloScale by pulseTransition.animateFloat(
        initialValue = 1.0f,
        targetValue = 1.24f,
        animationSpec = infiniteRepeatable(
            animation = tween(durationMillis = 850, easing = FastOutSlowInEasing),
            repeatMode = RepeatMode.Reverse
        ),
        label = "haloScale"
    )
    val dotAlpha by pulseTransition.animateFloat(
        initialValue = 0.45f,
        targetValue = 1.0f,
        animationSpec = infiniteRepeatable(
            animation = tween(durationMillis = 650, easing = FastOutSlowInEasing),
            repeatMode = RepeatMode.Reverse
        ),
        label = "dotAlpha"
    )

    Column(
        modifier = modifier
            .fillMaxWidth()
            .background(PulsePanelBg)
            .navigationBarsPadding()
    ) {
        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(1.dp)
                .background(PulseBorder)
        )

        Column(
            modifier = Modifier
                .fillMaxWidth()
                .height(275.dp)
                .padding(start = 14.dp, end = 14.dp, top = 10.dp, bottom = 25.dp),
            verticalArrangement = Arrangement.SpaceBetween
        ) {
            // Top Status Row
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    modifier = Modifier.weight(1f)
                ) {
                    val alpha = if (state.dictationState == DictationState.Listening ||
                        state.dictationState == DictationState.Processing
                    ) dotAlpha else 1f
                    Box(
                        modifier = Modifier
                            .size(8.dp)
                            .clip(CircleShape)
                            .background(dotColor.copy(alpha = alpha))
                    )
                    Spacer(Modifier.width(8.dp))
                    Text(
                        text = state.statusMessage,
                        color = PulseTextPrimary,
                        fontSize = 13.sp,
                        fontWeight = FontWeight.Medium,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }

                Row(verticalAlignment = Alignment.CenterVertically) {
                    Box(
                        modifier = Modifier
                            .clip(RoundedCornerShape(10.dp))
                            .background(Color(0xFF1A1E2A))
                            .border(1.dp, PulseBorder, RoundedCornerShape(10.dp))
                            .padding(horizontal = 8.dp, vertical = 3.dp)
                    ) {
                        Text(
                            text = state.modelLabel,
                            color = PulseTextSecondary,
                            fontSize = 10.5.sp,
                            fontWeight = FontWeight.Medium
                        )
                    }
                    IconButton(
                        onClick = onOpenSettings,
                        modifier = Modifier.size(34.dp)
                    ) {
                        Icon(
                            imageVector = Icons.Rounded.Settings,
                            contentDescription = "PulseVox Settings",
                            tint = PulseTextSecondary,
                            modifier = Modifier.size(18.dp)
                        )
                    }
                }
            }

            // Center Stage
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
                contentAlignment = Alignment.Center
            ) {
                if (state.missingMicPermission || state.missingApiKey) {
                    SetupPromptCard(
                        title = if (state.missingMicPermission) {
                            "Microphone access needed"
                        } else {
                            "Add your Gemini API key"
                        },
                        subtitle = if (state.missingMicPermission) {
                            "Grant microphone permission once in PulseVox settings to start dictating."
                        } else {
                            "Paste your Google AI Studio key once to enable Gemini Transcribe 1."
                        },
                        buttonLabel = if (state.missingMicPermission) "Grant Permission" else "Open Settings",
                        onClick = onOpenSettings
                    )
                } else {
                    Column(
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.Center
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.Center,
                            modifier = Modifier.fillMaxWidth()
                        ) {
                            val leftBars = state.waveformBars.take(7)
                            val rightBars = state.waveformBars.drop(7).take(7)

                            WaveformCluster(
                                bars = leftBars,
                                isActive = state.dictationState == DictationState.Listening,
                                modifier = Modifier.weight(1f)
                            )

                            Spacer(Modifier.width(14.dp))

                            MicButton(
                                state = state.dictationState,
                                haloScale = if (state.dictationState == DictationState.Listening) haloScale else 1f,
                                onClick = onMicClick
                            )

                            Spacer(Modifier.width(14.dp))

                            WaveformCluster(
                                bars = rightBars,
                                isActive = state.dictationState == DictationState.Listening,
                                modifier = Modifier.weight(1f)
                            )
                        }

                        Spacer(Modifier.height(10.dp))

                        if (state.dictationState == DictationState.Listening) {
                            Row(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(14.dp))
                                    .background(Color(0xFF1F2330))
                                    .border(1.dp, PulseBorder, RoundedCornerShape(14.dp))
                                    .clickable(onClick = onCancelClick)
                                    .padding(horizontal = 12.dp, vertical = 5.dp),
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.Close,
                                    contentDescription = "Cancel",
                                    tint = PulseTextSecondary,
                                    modifier = Modifier.size(14.dp)
                                )
                                Spacer(Modifier.width(4.dp))
                                Text(
                                    text = "Cancel",
                                    color = PulseTextSecondary,
                                    fontSize = 12.sp,
                                    fontWeight = FontWeight.Medium
                                )
                            }
                        } else {
                            Spacer(Modifier.height(26.dp))
                        }
                    }
                }
            }

            // Bottom Toolbar Row
            val isBusy = state.dictationState == DictationState.Listening ||
                state.dictationState == DictationState.Processing
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                ToolbarPillButton(
                    onClick = onSwitchKeyboard,
                    modifier = Modifier.weight(1.3f)
                ) {
                    Icon(
                        imageVector = Icons.Rounded.Keyboard,
                        contentDescription = "Switch keyboard",
                        tint = PulseTextPrimary,
                        modifier = Modifier.size(16.dp)
                    )
                    Spacer(Modifier.width(6.dp))
                    Text(
                        text = "Keyboard",
                        color = PulseTextPrimary,
                        fontSize = 12.5.sp,
                        fontWeight = FontWeight.Medium,
                        maxLines = 1
                    )
                }

                val undoEnabled = state.canUndo && !isBusy
                ToolbarPillButton(
                    onClick = onUndo,
                    enabled = undoEnabled,
                    modifier = Modifier.weight(1f)
                ) {
                    Icon(
                        imageVector = Icons.AutoMirrored.Rounded.Undo,
                        contentDescription = "Undo last dictation",
                        tint = if (undoEnabled) PulseTextPrimary else PulseTextSecondary.copy(alpha = 0.4f),
                        modifier = Modifier.size(16.dp)
                    )
                    Spacer(Modifier.width(4.dp))
                    Text(
                        text = "Undo",
                        color = if (undoEnabled) PulseTextPrimary else PulseTextSecondary.copy(alpha = 0.4f),
                        fontSize = 12.5.sp,
                        fontWeight = FontWeight.Medium
                    )
                }

                RepeatingBackspaceButton(
                    onBackspace = onBackspace,
                    enabled = !isBusy,
                    modifier = Modifier.weight(0.85f)
                )

                val actionEnabled = !isBusy
                ToolbarPillButton(
                    onClick = onAction,
                    enabled = actionEnabled,
                    containerColor = Color(0xFF23283A),
                    modifier = Modifier.weight(1f)
                ) {
                    val actionTint = if (actionEnabled) PulseCyan else PulseCyan.copy(alpha = 0.4f)
                    if (state.actionLabel == "Enter") {
                        Icon(
                            imageVector = Icons.AutoMirrored.Rounded.KeyboardReturn,
                            contentDescription = "Enter",
                            tint = actionTint,
                            modifier = Modifier.size(18.dp)
                        )
                    } else {
                        Text(
                            text = state.actionLabel,
                            color = actionTint,
                            fontSize = 12.5.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun MicButton(
    state: DictationState,
    haloScale: Float,
    onClick: () -> Unit
) {
    val accentGradient = Brush.linearGradient(
        colors = listOf(PulseIndigo, PulseViolet, PulseCyan)
    )
    val isListening = state == DictationState.Listening
    val isProcessing = state == DictationState.Processing

    Box(
        contentAlignment = Alignment.Center,
        modifier = Modifier.size(86.dp)
    ) {
        if (isListening) {
            Box(
                modifier = Modifier
                    .size(76.dp)
                    .scale(haloScale)
                    .clip(CircleShape)
                    .background(PulseIndigo.copy(alpha = 0.30f))
            )
        }

        Box(
            contentAlignment = Alignment.Center,
            modifier = Modifier
                .size(68.dp)
                .clip(CircleShape)
                .background(
                    if (isListening || isProcessing) accentGradient
                    else Brush.linearGradient(listOf(Color(0xFF252B3B), Color(0xFF1C202E)))
                )
                .border(
                    width = 1.dp,
                    color = if (isListening) Color.White.copy(alpha = 0.45f) else PulseBorder,
                    shape = CircleShape
                )
                .clickable(enabled = !isProcessing, onClick = onClick)
        ) {
            when (state) {
                DictationState.Listening -> Icon(
                    imageVector = Icons.Rounded.Stop,
                    contentDescription = "Stop listening",
                    tint = Color.White,
                    modifier = Modifier.size(30.dp)
                )

                DictationState.Processing -> CircularProgressIndicator(
                    color = Color.White,
                    strokeWidth = 3.dp,
                    modifier = Modifier.size(28.dp)
                )

                else -> Icon(
                    imageVector = Icons.Rounded.Mic,
                    contentDescription = "Start dictating",
                    tint = Color.White,
                    modifier = Modifier.size(30.dp)
                )
            }
        }
    }
}

@Composable
private fun WaveformCluster(
    bars: List<Float>,
    isActive: Boolean,
    modifier: Modifier = Modifier
) {
    val barBrush = Brush.verticalGradient(
        colors = if (isActive) {
            listOf(Color(0xFFA5B4FC), PulseIndigo, PulseCyan)
        } else {
            listOf(Color(0xFF3E455B), Color(0xFF2B3040))
        }
    )

    Row(
        modifier = modifier.height(48.dp),
        horizontalArrangement = Arrangement.spacedBy(5.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically
    ) {
        bars.forEach { level ->
            val targetHeight = (6f + level.coerceIn(0f, 1f) * 38f).dp
            Box(
                modifier = Modifier
                    .width(4.dp)
                    .height(targetHeight)
                    .clip(RoundedCornerShape(3.dp))
                    .background(barBrush)
            )
        }
    }
}

@Composable
private fun SetupPromptCard(
    title: String,
    subtitle: String,
    buttonLabel: String,
    onClick: () -> Unit
) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(16.dp))
            .background(Color(0xFF171B26))
            .border(1.dp, PulseBorder, RoundedCornerShape(16.dp))
            .padding(horizontal = 16.dp, vertical = 14.dp),
        horizontalAlignment = Alignment.CenterHorizontally
    ) {
        Text(
            text = title,
            color = PulseTextPrimary,
            fontSize = 14.sp,
            fontWeight = FontWeight.SemiBold
        )
        Spacer(Modifier.height(4.dp))
        Text(
            text = subtitle,
            color = PulseTextSecondary,
            fontSize = 12.sp
        )
        Spacer(Modifier.height(10.dp))
        Button(
            onClick = onClick,
            colors = ButtonDefaults.buttonColors(containerColor = PulseIndigo),
            contentPadding = PaddingValues(horizontal = 16.dp, vertical = 6.dp),
            shape = RoundedCornerShape(12.dp)
        ) {
            Text(text = buttonLabel, fontSize = 12.5.sp, fontWeight = FontWeight.SemiBold)
        }
    }
}

@Composable
private fun ToolbarPillButton(
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    containerColor: Color = PulseSurfaceVariant,
    content: @Composable () -> Unit
) {
    Surface(
        onClick = onClick,
        enabled = enabled,
        shape = RoundedCornerShape(12.dp),
        color = if (enabled) containerColor else containerColor.copy(alpha = 0.45f),
        border = androidx.compose.foundation.BorderStroke(1.dp, PulseBorder),
        modifier = modifier.height(42.dp)
    ) {
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.Center,
            modifier = Modifier.padding(horizontal = 8.dp)
        ) {
            content()
        }
    }
}

@Composable
private fun RepeatingBackspaceButton(
    onBackspace: () -> Unit,
    enabled: Boolean = true,
    modifier: Modifier = Modifier
) {
    val scope = rememberCoroutineScope()
    val pointerModifier = if (enabled) {
        Modifier.pointerInput(enabled) {
            detectTapGestures(
                onPress = {
                    onBackspace()
                    val repeatJob = scope.launch {
                        delay(420L)
                        while (isActive) {
                            onBackspace()
                            delay(75L)
                        }
                    }
                    try {
                        tryAwaitRelease()
                    } finally {
                        repeatJob.cancel()
                    }
                }
            )
        }
    } else {
        Modifier
    }
    Box(
        contentAlignment = Alignment.Center,
        modifier = modifier
            .height(42.dp)
            .clip(RoundedCornerShape(12.dp))
            .background(if (enabled) PulseSurfaceVariant else PulseSurfaceVariant.copy(alpha = 0.45f))
            .border(1.dp, PulseBorder, RoundedCornerShape(12.dp))
            .then(pointerModifier)
    ) {
        Icon(
            imageVector = Icons.AutoMirrored.Rounded.Backspace,
            contentDescription = "Backspace",
            tint = if (enabled) PulseTextPrimary else PulseTextSecondary.copy(alpha = 0.4f),
            modifier = Modifier.size(18.dp)
        )
    }
}

@Preview(showBackground = true, backgroundColor = 0xFF000000, widthDp = 412)
@Composable
private fun VoiceKeyboardIdlePreview() {
    PulseVoxTheme {
        VoiceKeyboardPanel(
            state = VoiceKeyboardState(
                dictationState = DictationState.Idle,
                statusMessage = "Tap mic to dictate",
                canUndo = true
            ),
            onMicClick = {},
            onCancelClick = {},
            onSwitchKeyboard = {},
            onUndo = {},
            onBackspace = {},
            onAction = {},
            onOpenSettings = {}
        )
    }
}

@Preview(showBackground = true, backgroundColor = 0xFF000000, widthDp = 412)
@Composable
private fun VoiceKeyboardListeningPreview() {
    PulseVoxTheme {
        VoiceKeyboardPanel(
            state = VoiceKeyboardState(
                dictationState = DictationState.Listening,
                statusMessage = "Listening...",
                waveformBars = listOf(0.25f, 0.55f, 0.85f, 0.6f, 0.9f, 0.45f, 0.7f, 0.65f, 0.95f, 0.5f, 0.8f, 0.6f, 0.4f, 0.2f),
                actionLabel = "Send"
            ),
            onMicClick = {},
            onCancelClick = {},
            onSwitchKeyboard = {},
            onUndo = {},
            onBackspace = {},
            onAction = {},
            onOpenSettings = {}
        )
    }
}

@Preview(showBackground = true, backgroundColor = 0xFF000000, widthDp = 412)
@Composable
private fun VoiceKeyboardProcessingPreview() {
    PulseVoxTheme {
        VoiceKeyboardPanel(
            state = VoiceKeyboardState(
                dictationState = DictationState.Processing,
                statusMessage = "Transcribing...",
                canUndo = false
            ),
            onMicClick = {},
            onCancelClick = {},
            onSwitchKeyboard = {},
            onUndo = {},
            onBackspace = {},
            onAction = {},
            onOpenSettings = {}
        )
    }
}

@Preview(showBackground = true, backgroundColor = 0xFF000000, widthDp = 412)
@Composable
private fun VoiceKeyboardNeedsSetupPreview() {
    PulseVoxTheme {
        VoiceKeyboardPanel(
            state = VoiceKeyboardState(
                dictationState = DictationState.Idle,
                statusMessage = "Setup required",
                missingApiKey = true
            ),
            onMicClick = {},
            onCancelClick = {},
            onSwitchKeyboard = {},
            onUndo = {},
            onBackspace = {},
            onAction = {},
            onOpenSettings = {}
        )
    }
}
