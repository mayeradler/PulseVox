package com.pulsevox.android.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

val PulseBg = Color(0xFF0B0D12)
val PulsePanelBg = Color(0xFF0F1117)
val PulseSurface = Color(0xFF141720)
val PulseSurfaceVariant = Color(0xFF1C202D)
val PulseBorder = Color(0x26FFFFFF)
val PulseTextPrimary = Color(0xFFF3F4F6)
val PulseTextSecondary = Color(0xFF9CA3AF)
val PulseIndigo = Color(0xFF6366F1)
val PulseViolet = Color(0xFF8B5CF6)
val PulseCyan = Color(0xFF22D3EE)
val PulseGreen = Color(0xFF34D399)
val PulseRed = Color(0xFFF87171)

private val PulseDarkColorScheme = darkColorScheme(
    primary = PulseIndigo,
    onPrimary = Color.White,
    secondary = PulseCyan,
    onSecondary = Color(0xFF062026),
    tertiary = PulseViolet,
    background = PulseBg,
    onBackground = PulseTextPrimary,
    surface = PulseSurface,
    onSurface = PulseTextPrimary,
    surfaceVariant = PulseSurfaceVariant,
    onSurfaceVariant = PulseTextSecondary,
    error = PulseRed
)

@Composable
fun PulseVoxTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = PulseDarkColorScheme,
        content = content
    )
}
