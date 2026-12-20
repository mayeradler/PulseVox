package com.airdictate.android.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

val AirBg = Color(0xFF0B0D12)
val AirPanelBg = Color(0xFF0F1117)
val AirSurface = Color(0xFF141720)
val AirSurfaceVariant = Color(0xFF1C202D)
val AirBorder = Color(0x26FFFFFF)
val AirTextPrimary = Color(0xFFF3F4F6)
val AirTextSecondary = Color(0xFF9CA3AF)
val AirIndigo = Color(0xFF6366F1)
val AirViolet = Color(0xFF8B5CF6)
val AirCyan = Color(0xFF22D3EE)
val AirGreen = Color(0xFF34D399)
val AirRed = Color(0xFFF87171)

private val AirDarkColorScheme = darkColorScheme(
    primary = AirIndigo,
    onPrimary = Color.White,
    secondary = AirCyan,
    onSecondary = Color(0xFF062026),
    tertiary = AirViolet,
    background = AirBg,
    onBackground = AirTextPrimary,
    surface = AirSurface,
    onSurface = AirTextPrimary,
    surfaceVariant = AirSurfaceVariant,
    onSurfaceVariant = AirTextSecondary,
    error = AirRed
)

@Composable
fun AirDictateTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = AirDarkColorScheme,
        content = content
    )
}
