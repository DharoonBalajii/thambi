package com.dharoon.thambi_phone

import android.content.ContentResolver
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import java.io.File
import java.io.IOException
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

/**
 * Things another app hands to Thambi: selected text ("Explain with Thambi"), shared text, pictures
 * or a PDF. They are copied into the app's own cache at once, with limits on size and number, and
 * Dart asks for them with "take". Nothing is sent anywhere until the student presses Ask or Send.
 */
class SharePart(activity: MainActivity) : PhonePart(activity, "thambi/share") {
    private val main = Handler(Looper.getMainLooper())
    private val files: ExecutorService = Executors.newSingleThreadExecutor()

    /** Set until Dart has taken what the app was opened with. */
    private var unread: Intent? = activity.intent

    override fun onNewIntent(intent: Intent) {
        if (!carriesSomething(intent)) return
        unread = intent
        channel?.invokeMethod("arrived", null)
    }

    override fun onMethodCall(call: MethodCall, result: MethodChannel.Result) {
        when (call.method) {
            "take" -> take(result)
            "pdfPages" -> pdfPages(
                call.argument<String>("path"),
                call.argument<Int>("from") ?: 0,
                (call.argument<Int>("count") ?: 1).coerceIn(1, 30),
                (call.argument<Int>("width") ?: 1400).coerceIn(400, 2000),
                result,
            )
            "clear" -> {
                files.execute { folder().deleteRecursively() }
                result.success(null)
            }
            else -> result.notImplemented()
        }
    }

    private fun carriesSomething(intent: Intent): Boolean {
        // Opened again from the recent-apps view: Android repeats the old intent, already dealt with.
        if (intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) return false
        return intent.action == Intent.ACTION_SEND || intent.action == Intent.ACTION_SEND_MULTIPLE || intent.action == Intent.ACTION_PROCESS_TEXT
    }

    private fun take(result: MethodChannel.Result) {
        val intent = unread
        unread = null
        if (intent == null || !carriesSomething(intent)) {
            result.success(null)
            return
        }
        // Turning the phone must not hand over the same thing twice.
        activity.intent = Intent(Intent.ACTION_MAIN)
        if (intent.action == Intent.ACTION_PROCESS_TEXT) {
            result.success(textItem(intent.getCharSequenceExtra(Intent.EXTRA_PROCESS_TEXT), true))
            return
        }
        val uris = sharedFiles(intent)
        if (uris.isEmpty()) {
            result.success(textItem(intent.getCharSequenceExtra(Intent.EXTRA_TEXT), false))
            return
        }
        files.execute {
            val item = copy(uris)
            main.post { result.success(item) }
        }
    }

    private fun textItem(text: CharSequence?, explain: Boolean): Map<String, Any>? {
        val clean = text?.toString()?.trim()?.take(MAX_TEXT)
        return if (clean.isNullOrEmpty()) null else mapOf("kind" to "text", "text" to clean, "explain" to explain)
    }

    private fun sharedFiles(intent: Intent): List<Uri> {
        val all: List<Uri?> = if (intent.action == Intent.ACTION_SEND_MULTIPLE) {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java) ?: emptyList()
            } else {
                @Suppress("DEPRECATION")
                intent.getParcelableArrayListExtra<Uri>(Intent.EXTRA_STREAM) ?: emptyList()
            }
        } else {
            listOf(
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                    intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
                } else {
                    @Suppress("DEPRECATION")
                    intent.getParcelableExtra<Uri>(Intent.EXTRA_STREAM)
                },
            )
        }
        return all.filterNotNull().filter(::isFromAnotherApp).take(MAX_PICTURES)
    }

    /** Only what another app offers: never a plain file path, never this app's own files. */
    private fun isFromAnotherApp(uri: Uri): Boolean {
        if (uri.scheme != ContentResolver.SCHEME_CONTENT) return false
        val owner = uri.authority ?: return false
        return !owner.substringAfterLast('@').startsWith(activity.packageName)
    }

    private fun folder(): File = File(activity.cacheDir, "shared")

    private fun copy(uris: List<Uri>): Map<String, Any> {
        folder().deleteRecursively()
        folder().mkdirs()
        val pictures = mutableListOf<String>()
        for ((index, uri) in uris.withIndex()) {
            val type = try { activity.contentResolver.getType(uri) } catch (ignored: SecurityException) { null } ?: continue
            if (type == "application/pdf") {
                val path = copyOne(uri, "$index.pdf", MAX_PDF_BYTES) ?: return problem()
                return mapOf("kind" to "pdf", "path" to path, "pages" to pageCount(File(path)))
            }
            if (type.startsWith("image/")) copyOne(uri, "$index.image", MAX_PICTURE_BYTES)?.let(pictures::add)
        }
        return if (pictures.isEmpty()) problem() else mapOf("kind" to "pictures", "paths" to pictures)
    }

    private fun problem(): Map<String, Any> = mapOf("kind" to "unreadable")

    private fun copyOne(uri: Uri, name: String, limit: Long): String? {
        val target = File(folder(), name)
        return try {
            activity.contentResolver.openInputStream(uri)?.use { input ->
                target.outputStream().use { output ->
                    val buffer = ByteArray(64 * 1024)
                    var total = 0L
                    while (true) {
                        val read = input.read(buffer)
                        if (read < 0) break
                        total += read
                        if (total > limit) throw IOException("too large")
                        output.write(buffer, 0, read)
                    }
                }
                target.path
            }
        } catch (ignored: IOException) {
            target.delete()
            null
        } catch (ignored: SecurityException) {
            target.delete()
            null
        }
    }

    private fun pageCount(file: File): Int = try {
        ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY).use { open -> PdfRenderer(open).use { it.pageCount } }
    } catch (ignored: Exception) {
        // Locked with a password or damaged.
        0
    }

    /** Draws PDF pages as JPEG files, so they can be asked about or sent to the library like photos. */
    private fun pdfPages(path: String?, from: Int, count: Int, width: Int, result: MethodChannel.Result) {
        val file = path?.let(::File)
        if (file == null || file.parentFile?.canonicalPath != folder().canonicalPath) {
            result.success(emptyList<String>())
            return
        }
        files.execute {
            val pages = mutableListOf<String>()
            try {
                ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY).use { open ->
                    PdfRenderer(open).use { pdf ->
                        for (index in from until minOf(from + count, pdf.pageCount)) {
                            pdf.openPage(index).use { page ->
                                val height = (width.toLong() * page.height / page.width.coerceAtLeast(1)).toInt().coerceIn(1, width * 4)
                                val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
                                bitmap.eraseColor(Color.WHITE)
                                page.render(bitmap, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                                val target = File(folder(), "page-$index.jpg")
                                target.outputStream().use { bitmap.compress(Bitmap.CompressFormat.JPEG, 82, it) }
                                bitmap.recycle()
                                pages.add(target.path)
                            }
                        }
                    }
                }
            } catch (ignored: Exception) {
                // What was drawn so far is still useful; an unreadable file gives an empty list.
            }
            main.post { result.success(pages) }
        }
    }

    override fun detach() {
        files.shutdown()
        super.detach()
    }

    private companion object {
        const val MAX_TEXT = 20_000
        const val MAX_PICTURES = 5
        const val MAX_PICTURE_BYTES = 25L * 1024 * 1024
        const val MAX_PDF_BYTES = 40L * 1024 * 1024
    }
}
