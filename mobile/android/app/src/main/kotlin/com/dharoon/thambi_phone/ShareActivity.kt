package com.dharoon.thambi_phone

import android.app.Activity
import android.content.Intent
import android.os.Bundle

/**
 * Catches "Share" and "Explain with Thambi" from other apps and hands them to the one Thambi that
 * is open (or opens it). It shows nothing itself. Without it Android would start a second copy of
 * the app inside the other app's window.
 */
class ShareActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val readOnce = intent.flags and Intent.FLAG_GRANT_READ_URI_PERMISSION
        startActivity(
            Intent(intent)
                .setClass(this, MainActivity::class.java)
                .setFlags(readOnce or Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP),
        )
        finish()
    }
}
