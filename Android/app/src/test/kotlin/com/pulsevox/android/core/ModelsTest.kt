package com.pulsevox.android.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ModelsTest {

    @Test
    fun curatedModelsContainsStandardAndLive() {
        assertEquals(
            listOf(AppSettings.DEFAULT_MODEL_ID, AppSettings.LIVE_MODEL_ID),
            AppSettings.CURATED_MODELS
        )
    }

    @Test
    fun isLiveModelDetectsLiveVariantIgnoringCase() {
        assertTrue(AppSettings.isLiveModel("gemini-transcribe-live-1"))
        assertTrue(AppSettings.isLiveModel("GEMINI-TRANSCRIBE-LIVE-1"))
        assertFalse(AppSettings.isLiveModel("gemini-transcribe-1"))
        assertFalse(AppSettings.isLiveModel(""))
    }

    @Test
    fun sanitizeModelIdFallsBackToDefaultForInvalidValues() {
        assertEquals(AppSettings.DEFAULT_MODEL_ID, AppSettings.sanitizeModelId(null))
        assertEquals(AppSettings.DEFAULT_MODEL_ID, AppSettings.sanitizeModelId(""))
        assertEquals(AppSettings.DEFAULT_MODEL_ID, AppSettings.sanitizeModelId("   "))
        assertEquals(AppSettings.DEFAULT_MODEL_ID, AppSettings.sanitizeModelId("gemini-flash-latest"))
    }

    @Test
    fun sanitizeModelIdReturnsCanonicalCuratedId() {
        assertEquals(AppSettings.DEFAULT_MODEL_ID, AppSettings.sanitizeModelId("  gemini-transcribe-1  "))
        assertEquals(AppSettings.LIVE_MODEL_ID, AppSettings.sanitizeModelId("gemini-transcribe-live-1"))
        assertEquals(AppSettings.LIVE_MODEL_ID, AppSettings.sanitizeModelId(" GEMINI-TRANSCRIBE-LIVE-1 "))
    }

    @Test
    fun displayNameForModelMatchesMode() {
        assertEquals(
            AppSettings.DEFAULT_MODEL_DISPLAY_NAME,
            AppSettings.displayNameForModel(AppSettings.DEFAULT_MODEL_ID)
        )
        assertEquals(
            AppSettings.LIVE_MODEL_DISPLAY_NAME,
            AppSettings.displayNameForModel(AppSettings.LIVE_MODEL_ID)
        )
    }
}
