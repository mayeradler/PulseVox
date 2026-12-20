package com.airdictate.android.core

import org.junit.Assert.assertEquals
import org.junit.Test

class TextInsertFormatterTest {

    @Test
    fun formatForInsertion_addsLeadingSpaceOnlyWhenAppropriate() {
        assertEquals("hello", TextInsertFormatter.formatForInsertion("  hello  ", null))
        assertEquals("hello", TextInsertFormatter.formatForInsertion("hello", ' '))
        assertEquals("hello", TextInsertFormatter.formatForInsertion("hello", '\n'))
        assertEquals("hello", TextInsertFormatter.formatForInsertion("hello", '('))
        assertEquals("hello", TextInsertFormatter.formatForInsertion("hello", '"'))
        assertEquals(" hello", TextInsertFormatter.formatForInsertion("hello", '.'))
        assertEquals(" hello", TextInsertFormatter.formatForInsertion("hello", 'a'))
        assertEquals("", TextInsertFormatter.formatForInsertion("   ", 'a'))
    }
}
