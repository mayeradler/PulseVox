package com.airdictate.android.core

object TextInsertFormatter {
    private val noLeadingSpaceChars = setOf('(', '[', '{', '"', '\'', '/', '\n', '\r')

    fun formatForInsertion(dictatedText: String, charBeforeCursor: Char?): String {
        val trimmed = dictatedText.trim()
        if (trimmed.isEmpty()) return ""

        val needsLeadingSpace = charBeforeCursor != null &&
            !charBeforeCursor.isWhitespace() &&
            charBeforeCursor !in noLeadingSpaceChars

        return if (needsLeadingSpace) " $trimmed" else trimmed
    }
}
