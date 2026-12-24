package com.dharoon.thambi_phone

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import java.util.Locale

/**
 * The phone's own voice (reading a note aloud) and hearing (asking out loud). Reading uses the
 * phone's text-to-speech. Hearing uses Android's on-device recognizer where there is one; the
 * phone's speech service, which may send sound to its maker, is used only when Dart says the
 * student agreed ("allowService").
 */
class VoicePart(activity: MainActivity) : PhonePart(activity, "thambi/voice") {
    private val main = Handler(Looper.getMainLooper())

    private var speech: TextToSpeech? = null
    private var speechIsReady = false
    private var waitingToSpeak: (() -> Unit)? = null
    private var lastPart = -1

    private var recognizer: SpeechRecognizer? = null
    private var waitingForMicrophone: (() -> Unit)? = null

    override fun onMethodCall(call: MethodCall, result: MethodChannel.Result) {
        when (call.method) {
            "speak" -> {
                val parts = call.argument<List<String>>("parts") ?: emptyList()
                val rate = (call.argument<Double>("rate") ?: 1.0).coerceIn(0.5, 2.0)
                speak(parts, rate.toFloat(), call.argument<String>("language"))
                result.success(null)
            }
            "stopSpeaking" -> {
                stopSpeaking()
                result.success(null)
            }
            "hearing" -> result.success(hearing())
            "listen" -> {
                listen(call.argument<String>("language"), call.argument<Boolean>("allowService") == true)
                result.success(null)
            }
            "stopListening" -> {
                recognizer?.stopListening()
                result.success(null)
            }
            "cancelListening" -> {
                endListening()
                result.success(null)
            }
            else -> result.notImplemented()
        }
    }

    // ---- reading aloud

    private fun speak(parts: List<String>, rate: Float, language: String?) {
        if (parts.isEmpty()) return
        val start = { startSpeaking(parts, rate, language) }
        val ready = speech
        if (ready != null && speechIsReady) {
            start()
            return
        }
        waitingToSpeak = start
        if (ready != null) return
        speech = TextToSpeech(activity.applicationContext) { status ->
            main.post {
                val next = waitingToSpeak
                waitingToSpeak = null
                if (status == TextToSpeech.SUCCESS) {
                    speechIsReady = true
                    next?.invoke()
                } else {
                    speech?.shutdown()
                    speech = null
                    tell("speakFailed", "noVoice")
                }
            }
        }
    }

    private fun startSpeaking(parts: List<String>, rate: Float, language: String?) {
        val voice = speech ?: return
        val locale = if (language.isNullOrBlank()) Locale.getDefault() else Locale.forLanguageTag(language)
        val known = voice.setLanguage(locale)
        if (known == TextToSpeech.LANG_MISSING_DATA || known == TextToSpeech.LANG_NOT_SUPPORTED) {
            tell("speakFailed", "noLanguage")
            return
        }
        voice.setSpeechRate(rate)
        voice.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
            override fun onStart(utteranceId: String?) = tellPart("speaking", utteranceId)

            override fun onDone(utteranceId: String?) {
                main.post { if (utteranceId?.toIntOrNull() == lastPart) tell("spoken", null) }
            }

            @Deprecated("Android still calls this one on older versions")
            override fun onError(utteranceId: String?) {
                main.post { tell("speakFailed", "error") }
            }

            override fun onError(utteranceId: String?, errorCode: Int) {
                main.post { tell("speakFailed", "error") }
            }
        })
        voice.stop()
        lastPart = parts.lastIndex
        val longest = TextToSpeech.getMaxSpeechInputLength() - 1
        parts.forEachIndexed { index, text ->
            voice.speak(text.take(longest), if (index == 0) TextToSpeech.QUEUE_FLUSH else TextToSpeech.QUEUE_ADD, Bundle(), index.toString())
        }
    }

    private fun stopSpeaking() {
        waitingToSpeak = null
        lastPart = -1
        speech?.stop()
    }

    // ---- hearing

    /** "phone": on this phone only. "service": only through the phone's speech service. "none": neither. */
    private fun hearing(): String = when {
        hearsOnThePhone() -> "phone"
        SpeechRecognizer.isRecognitionAvailable(activity) -> "service"
        else -> "none"
    }

    private fun hearsOnThePhone(): Boolean =
        Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && SpeechRecognizer.isOnDeviceRecognitionAvailable(activity)

    private fun listen(language: String?, allowService: Boolean) {
        if (activity.checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) {
            startListening(language, allowService)
            return
        }
        waitingForMicrophone = { startListening(language, allowService) }
        activity.requestPermissions(arrayOf(Manifest.permission.RECORD_AUDIO), REQUEST)
    }

    override fun onPermissionResult(requestCode: Int, grantResults: IntArray) {
        if (requestCode != REQUEST) return
        val next = waitingForMicrophone
        waitingForMicrophone = null
        if (grantResults.firstOrNull() == PackageManager.PERMISSION_GRANTED) next?.invoke() else tell("listenFailed", "noPermission")
    }

    private fun startListening(language: String?, allowService: Boolean) {
        endListening()
        stopSpeaking()
        val listener = when {
            Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && SpeechRecognizer.isOnDeviceRecognitionAvailable(activity) ->
                SpeechRecognizer.createOnDeviceSpeechRecognizer(activity)
            allowService && SpeechRecognizer.isRecognitionAvailable(activity) -> SpeechRecognizer.createSpeechRecognizer(activity)
            else -> null
        }
        if (listener == null) {
            tell("listenFailed", "none")
            return
        }
        recognizer = listener
        listener.setRecognitionListener(object : RecognitionListener {
            override fun onReadyForSpeech(params: Bundle?) = tell("listening", null)
            override fun onBeginningOfSpeech() {}
            override fun onRmsChanged(rmsdB: Float) {}
            override fun onBufferReceived(buffer: ByteArray?) {}
            override fun onEndOfSpeech() {}
            override fun onEvent(eventType: Int, params: Bundle?) {}

            override fun onPartialResults(partialResults: Bundle?) {
                best(partialResults)?.let { tell("heard", mapOf("text" to it, "final" to false)) }
            }

            override fun onResults(results: Bundle?) {
                tell("heard", mapOf("text" to (best(results) ?: ""), "final" to true))
                endListening()
            }

            override fun onError(error: Int) {
                tell("listenFailed", when (error) {
                    SpeechRecognizer.ERROR_NO_MATCH, SpeechRecognizer.ERROR_SPEECH_TIMEOUT -> "nothingHeard"
                    SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS -> "noPermission"
                    SpeechRecognizer.ERROR_NETWORK, SpeechRecognizer.ERROR_NETWORK_TIMEOUT -> "network"
                    SpeechRecognizer.ERROR_LANGUAGE_NOT_SUPPORTED, SpeechRecognizer.ERROR_LANGUAGE_UNAVAILABLE -> "noLanguage"
                    else -> "error"
                })
                endListening()
            }
        })
        val ask = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            .putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
            .putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true)
            .putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 1)
        if (!language.isNullOrBlank()) ask.putExtra(RecognizerIntent.EXTRA_LANGUAGE, language)
        listener.startListening(ask)
    }

    private fun best(results: Bundle?): String? =
        results?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull()?.takeIf { it.isNotBlank() }

    private fun endListening() {
        val old = recognizer ?: return
        recognizer = null
        old.cancel()
        old.destroy()
    }

    // ---- telling Dart

    private fun tellPart(event: String, utteranceId: String?) {
        val index = utteranceId?.toIntOrNull() ?: return
        main.post { tell(event, index) }
    }

    /** Always on the main thread: Flutter channels must not be used from any other. */
    private fun tell(event: String, value: Any?) {
        channel?.invokeMethod(event, value)
    }

    override fun detach() {
        endListening()
        waitingForMicrophone = null
        waitingToSpeak = null
        speech?.shutdown()
        speech = null
        speechIsReady = false
        super.detach()
    }

    private companion object {
        const val REQUEST = 7102
    }
}
