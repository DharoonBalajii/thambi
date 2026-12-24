// Reads a note aloud with the phone's own voice, from the block the student was on. Everything stays
// on the phone. Leaving the page stops the voice.
import 'dart:async';

import 'package:flutter/material.dart';

import '../../core/phone_parts.dart';
import '../../design/tokens.dart';
import '../../rules/markdown_blocks.dart';
import '../../rules/spoken_note.dart';

class ListenBar extends StatefulWidget {
  const ListenBar({super.key, required this.blocks, required this.from, required this.onBlock, required this.onClose});
  final List<Block> blocks;

  /// Where reading starts.
  final int from;

  /// The block being read now, so the page can follow.
  final ValueChanged<int> onBlock;
  final VoidCallback onClose;

  @override
  State<ListenBar> createState() => _ListenBarState();
}

class _ListenBarState extends State<ListenBar> {
  static const _speeds = [0.8, 1.0, 1.25, 1.5];
  static final _voice = PhoneVoice.instance;

  /// Made once: the page draws this bar again with every step it follows.
  late final List<SpokenPart> _parts = spokenParts(widget.blocks);
  late final StreamSubscription<VoiceEvent> _events;

  /// The part being read, or the one to go on with.
  int _at = 0;

  /// What the phone was given last: the parts from here to [_runEnd]. A run has one language, because
  /// the phone reads a whole run with one voice.
  int _runStart = 0;
  int _runEnd = 0;
  bool _isPlaying = false;
  double _speed = 1;
  String? _problem;

  @override
  void initState() {
    super.initState();
    _events = _voice.events.listen(_onEvent);
    final start = _parts.indexWhere((part) => part.block >= widget.from);
    _at = start < 0 ? 0 : start;
    if (_parts.isEmpty) {
      _problem = 'There is nothing to read aloud here.';
    } else {
      _speak();
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    // Another page is on top: the voice stops, and this place is kept. A build follows by itself.
    if (!TickerMode.valuesOf(context).enabled && _isPlaying) {
      _isPlaying = false;
      unawaited(_voice.stopSpeaking());
    }
  }

  @override
  void dispose() {
    unawaited(_events.cancel());
    if (_isPlaying) unawaited(_voice.stopSpeaking());
    super.dispose();
  }

  /// Reads from [_at] to the end of the parts in the same language.
  void _speak() {
    final language = _parts[_at].language;
    var end = _at + 1;
    while (end < _parts.length && _parts[end].language == language) {
      end++;
    }
    _runStart = _at;
    _runEnd = end;
    _isPlaying = true;
    _problem = null;
    unawaited(_voice.speak([for (final part in _parts.sublist(_at, end)) part.text], rate: _speed, language: language));
  }

  void _onEvent(VoiceEvent event) {
    if (!_isPlaying) return;
    switch (event) {
      case SpeakingPart part:
        final at = _runStart + part.index;
        if (at < _runStart || at >= _runEnd) return;
        final isNewBlock = _parts[at].block != _parts[_at].block || at == _runStart;
        setState(() => _at = at);
        if (isNewBlock) widget.onBlock(_parts[at].block);
      case SpokenAll _:
        // From a run that was cut short: the phone is already reading the next one.
        if (_at != _runEnd - 1) return;
        setState(() {
          if (_runEnd < _parts.length) {
            _at = _runEnd;
            _speak();
          } else {
            // The end: play starts again at the top.
            _isPlaying = false;
            _at = 0;
          }
        });
      case SpeakFailed failure:
        // After one part failed the phone would go on with the next.
        unawaited(_voice.stopSpeaking());
        setState(() {
          _isPlaying = false;
          _problem = _sentence(failure.reason);
        });
      case ListeningStarted _ || HeardText _ || ListenFailed _:
        break;
    }
  }

  String _sentence(String reason) => switch (reason) {
        'noLanguage' => _parts[_at].language.isEmpty
            ? 'No voice for this phone\'s language. Add one in Android\'s settings: search for "text-to-speech".'
            : 'No voice for ${languageName(_parts[_at].language)} on this phone. Add one in Android\'s settings: search for "text-to-speech".',
        'noVoice' => 'This phone has no voice yet. Add one in Android\'s settings: search for "text-to-speech".',
        _ => 'The voice stopped. Press play to go on.',
      };

  void _playOrPause() => setState(() {
        if (_isPlaying) {
          _isPlaying = false;
          unawaited(_voice.stopSpeaking());
        } else {
          _speak();
        }
      });

  /// The start of the block [by] blocks away that has something to say.
  void _step(int by) {
    final block = _parts[_at].block;
    final target = by > 0
        ? _parts.indexWhere((part) => part.block > block)
        : switch (_parts.lastIndexWhere((part) => part.block < block)) {
            -1 => 0,
            final last => _parts.indexWhere((part) => part.block == _parts[last].block),
          };
    if (target < 0) return;
    setState(() {
      _at = target;
      _problem = null;
      if (_isPlaying) _speak();
    });
    widget.onBlock(_parts[target].block);
  }

  void _nextSpeed() => setState(() {
        _speed = _speeds[(_speeds.indexOf(_speed) + 1) % _speeds.length];
        // The phone takes a new speed only with new words: the part starts again.
        if (_isPlaying) _speak();
      });

  static String _speedText(double speed) => '${speed == speed.roundToDouble() ? speed.toInt() : speed}×';

  @override
  Widget build(BuildContext context) {
    final c = context.colors, problem = _problem;
    final hasWords = _parts.isNotEmpty;
    final hasNext = hasWords && _parts.last.block > _parts[_at].block;
    return Material(
      color: c.surface1,
      child: SafeArea(
        top: false,
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: Space.md, vertical: Space.xs),
          child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            if (problem != null)
              Padding(
                padding: const EdgeInsets.fromLTRB(Space.sm, Space.sm, Space.sm, Space.xs),
                child: Semantics(liveRegion: true, child: Text(problem, style: context.text.bodyMedium)),
              ),
            Row(children: [
              IconButton(icon: const Icon(Icons.skip_previous), tooltip: 'Back', onPressed: hasWords ? () => _step(-1) : null),
              IconButton(icon: Icon(_isPlaying ? Icons.pause : Icons.play_arrow), color: c.accentText, tooltip: _isPlaying ? 'Pause' : 'Play', onPressed: hasWords ? _playOrPause : null),
              IconButton(icon: const Icon(Icons.skip_next), tooltip: 'Forward', onPressed: hasNext ? () => _step(1) : null),
              const Spacer(),
              Tooltip(
                message: 'Speed',
                child: TextButton(
                  style: TextButton.styleFrom(minimumSize: const Size(56, 48), textStyle: const TextStyle(fontFamily: monoFamily, fontSize: 15)),
                  onPressed: hasWords ? _nextSpeed : null,
                  child: Text(_speedText(_speed)),
                ),
              ),
              IconButton(icon: const Icon(Icons.close), tooltip: 'Stop listening', onPressed: widget.onClose),
            ]),
          ]),
        ),
      ),
    );
  }
}
