package com.pulsevox.android.core

import java.net.URLEncoder
import java.nio.charset.StandardCharsets

object FeedbackLinks {
    const val REPO_ISSUES_NEW_URL = "https://github.com/mayeradler/PulseVox/issues/new"
    const val DEFAULT_VERSION = "2.0.0"

    private const val BUG_REPORT_TEMPLATE = "bug_report.yml"
    private const val FEEDBACK_TEMPLATE = "feedback.yml"

    fun buildBugReportUrl(
        version: String = DEFAULT_VERSION,
        osVersion: String = "",
        modelId: String = AppSettings.DEFAULT_MODEL_ID
    ): String {
        val appVersion = version.trim().ifEmpty { DEFAULT_VERSION }
        val os = osVersion.trim()
        val model = modelId.trim()

        val sb = StringBuilder(REPO_ISSUES_NEW_URL)
            .append("?template=").append(BUG_REPORT_TEMPLATE)
            .append("&platform=Android")
            .append("&version=").append(encode(appVersion))

        if (os.isNotEmpty()) {
            sb.append("&os=").append(encode(os))
        }
        if (model.isNotEmpty()) {
            sb.append("&model=").append(encode(model))
        }

        return sb.toString()
    }

    fun buildFeedbackUrl(version: String = DEFAULT_VERSION): String {
        val appVersion = version.trim().ifEmpty { DEFAULT_VERSION }
        return "$REPO_ISSUES_NEW_URL?template=$FEEDBACK_TEMPLATE&platform=Android&version=${encode(appVersion)}"
    }

    private fun encode(value: String): String =
        URLEncoder.encode(value, StandardCharsets.UTF_8.name()).replace("+", "%20")
}
