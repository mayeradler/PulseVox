package com.pulsevox.android.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class FeedbackLinksTest {

    @Test
    fun buildBugReportUrl_includesAndroidMetadataAndEncodesSpaces() {
        val url = FeedbackLinks.buildBugReportUrl(
            version = "1.0.1",
            osVersion = "Android 15 (API 35)",
            modelId = "gemini-transcribe-1"
        )

        assertTrue(url.startsWith("${FeedbackLinks.REPO_ISSUES_NEW_URL}?template=bug_report.yml"))
        assertTrue(url.contains("&platform=Android"))
        assertTrue(url.contains("&version=1.0.1"))
        assertTrue(url.contains("&os=Android%2015%20%28API%2035%29"))
        assertTrue(url.contains("&model=gemini-transcribe-1"))
    }

    @Test
    fun buildBugReportUrl_omitsBlankOptionalFieldsAndFallsBackToDefaultVersion() {
        val url = FeedbackLinks.buildBugReportUrl(
            version = "   ",
            osVersion = "",
            modelId = " "
        )

        assertEquals(
            "${FeedbackLinks.REPO_ISSUES_NEW_URL}?template=bug_report.yml&platform=Android&version=${FeedbackLinks.DEFAULT_VERSION}",
            url
        )
        assertFalse(url.contains("&os="))
        assertFalse(url.contains("&model="))
    }

    @Test
    fun buildFeedbackUrl_includesAndroidPlatformAndVersion() {
        val url = FeedbackLinks.buildFeedbackUrl(version = "1.0.1")

        assertEquals(
            "${FeedbackLinks.REPO_ISSUES_NEW_URL}?template=feedback.yml&platform=Android&version=1.0.1",
            url
        )
    }
}
