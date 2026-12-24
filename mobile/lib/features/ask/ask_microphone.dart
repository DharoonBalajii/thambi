// Asking out loud: hold the microphone and talk, or tap to start and tap to stop. The phone turns
// the words into text by itself, or through its own speech service when the student allowed that.
// The words land in the question field, where they can still be changed. No sound goes to Thambi.
import 'dart:async';

import 'package:flutter/material.dart';

import '../../core/phone_parts.dart';
import '../../core/phone_settings.dart';
import '../../design/tokens.dart';
import '../../rules/answer_language.dart';
import '../../rules/ask_prompt.dart';
import '../../rules/spoken_note.dart' show languageName;

enum MicrophoneState {
  off,

  /// Android opens it, or asks the student whether it may.
  opening,
  listening,

  /// The student stopped talking and the last words are on their way.
  closing,
}

class AskMicrophone extends ChangeNotifier {
  AskMicrophone({required this.field, required this.onHeard}) {
    _events = _voice.events.listen(_onEvent);
    loaded = _load();
    // Out of the app nobody sees that the microphone is open.
    _lifecycle = AppLifecycleListener(onHide: cancel);
  }

  final TextEditingController field;

  /// All the words are in the field. [held]: the student held the button and let go.
  final void Function({required bool held}) onHeard;

  static final _voice = PhoneVoice.instance;
  late final StreamSubscription<VoiceEvent> _events;
  late final AppLifecycleListener _lifecycle;

  /// The page that listens now. Two pages can be open, one above the other.
  static AskMicrophone? _listening;

  /// Done when [hearing] is known.
  late final Future<void> loaded;

  /// Null until the phone has said what it can do.
  Hearing? hearing;
  MicrophoneState state = MicrophoneState.off;

  /// Why nothing was heard, for the student.
  String? problem;

  String _before = '';
  String _language = '';
  bool _hasWords = false;
  bool _held = false;
  bool _disposed = false;
  Timer? _giveUp;

  bool get canHear => hearing != null && hearing != Hearing.none;
  bool get isOn => state != MicrophoneState.off;

  Future<void> _load() async {
    final answer = await _voice.hearing();
    if (_disposed) return;
    hearing = answer;
    notifyListeners();
  }

  /// [language] is a tag such as "ta-IN"; empty means the phone's own.
  void start({required String language, required bool allowService}) {
    if (isOn || _disposed) return;
    _before = field.text.trimRight();
    _language = language;
    _hasWords = false;
    _held = false;
    problem = null;
    state = MicrophoneState.opening;
    _listening = this;
    unawaited(_voice.listen(language: language, allowService: allowService));
    notifyListeners();
  }

  /// The student stopped talking. [held]: by letting go of the button.
  void stop({bool held = false}) {
    if (state == MicrophoneState.opening) {
      cancel();
      return;
    }
    if (state != MicrophoneState.listening) return;
    _held = held;
    state = MicrophoneState.closing;
    unawaited(_voice.stopListening());
    // Some speech services never send the last words. What was heard so far is kept.
    _giveUp = Timer(const Duration(seconds: 4), _finish);
    notifyListeners();
  }

  /// Closes the microphone at once, and keeps the words that are already in the field.
  void cancel() {
    if (!isOn) return;
    unawaited(_voice.cancelListening());
    _close();
    notifyListeners();
  }

  void forgetProblem() {
    if (problem == null) return;
    problem = null;
    notifyListeners();
  }

  void _onEvent(VoiceEvent event) {
    if (!isOn) {
      // It opened after the student had already given up, for example while Android was asking.
      if (event is ListeningStarted && _listening == null) unawaited(_voice.cancelListening());
      return;
    }
    switch (event) {
      case ListeningStarted():
        if (state != MicrophoneState.opening) return;
        state = MicrophoneState.listening;
        notifyListeners();
      case HeardText heard:
        _write(heard.text);
        if (heard.isFinal) _finish();
      case ListenFailed failure:
        // Words that were already heard are worth more than the reason it stopped.
        if (!_hasWords) problem = _sentence(failure.reason);
        _close();
        notifyListeners();
      case SpeakingPart _ || SpokenAll _ || SpeakFailed _:
        break;
    }
  }

  void _write(String heard) {
    final words = heard.trim();
    if (words.isEmpty) return;
    _hasWords = true;
    final all = _before.isEmpty ? words : '$_before $words';
    final text = all.length > maxQuestionCharacters ? all.substring(0, maxQuestionCharacters) : all;
    field.value = TextEditingValue(text: text, selection: TextSelection.collapsed(offset: text.length));
  }

  void _finish() {
    final hasWords = _hasWords, held = _held;
    if (!hasWords) problem = _sentence('nothingHeard');
    _close();
    notifyListeners();
    if (hasWords) onHeard(held: held);
  }

  void _close() {
    _giveUp?.cancel();
    _giveUp = null;
    state = MicrophoneState.off;
    if (identical(_listening, this)) _listening = null;
  }

  String _sentence(String reason) => switch (reason) {
        'noPermission' => 'Thambi may not use the microphone. Allow it in Android\'s settings, under Apps, Thambi, Permissions.',
        'noLanguage' => _language.isEmpty
            ? 'This phone cannot listen in its own language yet. Type the question instead.'
            : 'This phone cannot listen in ${languageName(_language)} yet. Choose another answer language, or type the question.',
        'nothingHeard' => 'No words were heard. Try again, a little closer to the phone.',
        'network' => 'The speech service of this phone needs a connection.',
        'none' => 'This phone cannot turn speech into text. Type the question instead.',
        _ => 'The microphone stopped. Try again.',
      };

  @override
  void dispose() {
    _disposed = true;
    if (isOn) unawaited(_voice.cancelListening());
    _close();
    _lifecycle.dispose();
    unawaited(_events.cancel());
    super.dispose();
  }
}

/// The button: press and hold to talk, or tap once to start and once more to stop.
class MicrophoneButton extends StatefulWidget {
  const MicrophoneButton({super.key, required this.microphone, required this.onStart, this.isEnabled = true});
  final AskMicrophone microphone;

  /// Starts listening, after asking what has to be asked first.
  final VoidCallback onStart;
  final bool isEnabled;

  @override
  State<MicrophoneButton> createState() => _MicrophoneButtonState();
}

class _MicrophoneButtonState extends State<MicrophoneButton> {
  /// A shorter press is a tap.
  static const _hold = Duration(milliseconds: 350);
  Duration? _downAt;

  void _down(PointerDownEvent event) {
    _downAt = null;
    if (widget.microphone.isOn) {
      widget.microphone.stop();
    } else if (widget.isEnabled) {
      _downAt = event.timeStamp;
      widget.onStart();
    }
  }

  void _up(PointerUpEvent event) {
    final downAt = _downAt;
    _downAt = null;
    // While the microphone is still opening (Android may be asking for it) letting go changes
    // nothing: it listens, and the next tap stops it.
    if (downAt == null || event.timeStamp - downAt < _hold || widget.microphone.state != MicrophoneState.listening) return;
    widget.microphone.stop(held: true);
  }

  /// A screen reader or a keyboard presses without a finger on the glass.
  void _press() => widget.microphone.isOn ? widget.microphone.stop() : widget.onStart();

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final isOn = widget.microphone.isOn;
    final label = isOn ? 'Stop listening' : 'Ask out loud';
    return Semantics(
      button: true,
      enabled: widget.isEnabled || isOn,
      label: label,
      onTap: widget.isEnabled || isOn ? _press : null,
      excludeSemantics: true,
      child: Tooltip(
        message: label,
        // Holding the button talks, so it must not also open the tooltip.
        triggerMode: TooltipTriggerMode.manual,
        child: Listener(
          behavior: HitTestBehavior.opaque,
          onPointerDown: _down,
          onPointerUp: _up,
          onPointerCancel: (_) => _downAt = null,
          child: Container(
            width: 48,
            height: 48,
            decoration: BoxDecoration(color: isOn ? c.accentSubtle : null, shape: BoxShape.circle),
            child: Icon(isOn ? Icons.stop_rounded : Icons.mic_none, color: isOn ? c.accentText : (widget.isEnabled ? c.textSecondary : c.textTertiary)),
          ),
        ),
      ),
    );
  }
}

/// Starts [microphone] in the language of the answers. The first time on a phone that needs its
/// speech service, the student is told where their voice goes, and chooses.
Future<void> startListening(BuildContext context, AskMicrophone microphone, PhoneSettings settings) async {
  if (microphone.hearing == Hearing.throughService && !settings.speechServiceAllowed) {
    final allowed = await showModalBottomSheet<bool>(context: context, useSafeArea: true, isScrollControlled: true, builder: (_) => const _SpeechServiceSheet());
    if (allowed != true) return;
    settings.speechServiceAllowed = true;
    if (!context.mounted) return;
  }
  microphone.start(language: AnswerLanguage.fromSaved(settings.answerLanguage).speechTag, allowService: settings.speechServiceAllowed);
}

class _SpeechServiceSheet extends StatelessWidget {
  const _SpeechServiceSheet();

  @override
  Widget build(BuildContext context) => SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Text('Ask out loud', style: context.text.titleLarge),
          const SizedBox(height: Space.sm),
          Text('This phone turns speech into text through its own speech service. Your voice goes to that service, not to Thambi.', style: context.text.bodyLarge),
          const SizedBox(height: Space.sm),
          Text('You can change this in Settings, under Answers.', style: context.text.bodyMedium),
          const SizedBox(height: Space.xl),
          FilledButton(onPressed: () => Navigator.of(context).pop(true), child: const Text('Allow')),
          const SizedBox(height: Space.sm),
          OutlinedButton(onPressed: () => Navigator.of(context).pop(false), child: const Text('Type instead')),
        ]),
      );
}
