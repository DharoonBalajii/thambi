// The first pages: what Thambi does, how it goes with the computer, and what stays private. Three
// short pages to swipe or skip, each with one drawing made of the app's own pieces.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';

class WelcomeScreen extends ConsumerStatefulWidget {
  const WelcomeScreen({super.key});

  @override
  ConsumerState<WelcomeScreen> createState() => _WelcomeScreenState();
}

class _WelcomeScreenState extends ConsumerState<WelcomeScreen> {
  final _pages = PageController();
  int _page = 0;

  static const _content = [
    (
      drawing: _StudyDrawing(),
      title: 'Your exams, notes and questions',
      text: 'See which exam is next, study with flashcards, and ask Thambi anything about your subjects: type it, say it, or photograph it.',
    ),
    (
      drawing: _TogetherDrawing(),
      title: 'Together with your computer',
      text: 'Exams and notes from Thambi on your computer show up here, and what you write or photograph here reaches the computer.',
    ),
    (
      drawing: _PrivateDrawing(),
      title: 'What stays private',
      text: 'Nothing is sent to be answered unless you ask. Your voice never goes to Thambi, and your questions are not kept unless you report an answer. The next page says it in full.',
    ),
  ];

  @override
  void dispose() {
    _pages.dispose();
    super.dispose();
  }

  void _finish() => ref.read(settingsProvider).welcomeDone = true;

  void _next() {
    if (_page == _content.length - 1) {
      _finish();
    } else if (context.reduceMotion) {
      _pages.jumpToPage(_page + 1);
    } else {
      unawaited(_pages.nextPage(duration: Motion.slow, curve: Motion.ease));
    }
  }

  @override
  Widget build(BuildContext context) {
    final isLast = _page == _content.length - 1;
    return Scaffold(
      body: SafeArea(
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Align(
            alignment: Alignment.centerRight,
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: Space.sm),
              child: TextButton(style: TextButton.styleFrom(minimumSize: const Size(64, 48)), onPressed: _finish, child: const Text('Skip')),
            ),
          ),
          Expanded(
            child: PageView(
              controller: _pages,
              onPageChanged: (page) => setState(() => _page = page),
              children: [
                for (final page in _content)
                  // Scrolls when large letters need more than the screen.
                  SingleChildScrollView(
                    padding: const EdgeInsets.fromLTRB(Space.xl, Space.md, Space.xl, Space.xl),
                    child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                      ExcludeSemantics(child: page.drawing),
                      const SizedBox(height: Space.xxl),
                      Text(page.title, style: context.text.headlineMedium),
                      const SizedBox(height: Space.md),
                      Text(page.text, style: context.text.bodyLarge?.copyWith(color: context.colors.textSecondary)),
                    ]),
                  ),
              ],
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(Space.xl, Space.sm, Space.xl, Space.lg),
            child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              _Progress(page: _page, pages: _content.length),
              const SizedBox(height: Space.lg),
              FilledButton(onPressed: _next, child: Text(isLast ? 'Continue' : 'Next')),
            ]),
          ),
        ]),
      ),
    );
  }
}

/// How far along: one short bar for each page.
class _Progress extends StatelessWidget {
  const _Progress({required this.page, required this.pages});
  final int page;
  final int pages;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Semantics(
      label: 'Page ${page + 1} of $pages',
      child: Row(children: [
        for (var i = 0; i < pages; i++) ...[
          if (i > 0) const SizedBox(width: Space.sm),
          Expanded(
            child: AnimatedContainer(
              duration: Motion.of(context, Motion.medium),
              height: 4,
              decoration: BoxDecoration(color: i <= page ? c.accent : c.surface3, borderRadius: BorderRadius.circular(2)),
            ),
          ),
        ],
      ]),
    );
  }
}

/// A question in the student's colour, and the exam it is for.
class _StudyDrawing extends StatelessWidget {
  const _StudyDrawing();

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Group(padding: const EdgeInsets.all(Space.lg), children: [
        Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('Next exam', style: context.text.labelMedium),
          const SizedBox(height: Space.xs),
          Text('Operating systems', style: context.text.titleLarge),
          const SizedBox(height: Space.sm),
          Wrap(crossAxisAlignment: WrapCrossAlignment.end, spacing: Space.sm, children: [
            Text('6', style: TextStyle(fontFamily: monoFamily, fontSize: 36, height: 1, fontWeight: FontWeight.w600, color: c.textPrimary)),
            Text('days to go', style: context.text.bodyMedium),
          ]),
        ]),
      ]),
      const SizedBox(height: Space.md),
      Align(
        alignment: Alignment.centerRight,
        child: Container(
          margin: const EdgeInsets.only(left: Space.xxl),
          padding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: Space.md),
          decoration: BoxDecoration(color: c.accentSubtle, borderRadius: BorderRadius.circular(Radii.lg)),
          child: Text('What is a deadlock, for 5 marks?', style: context.text.bodyLarge),
        ),
      ),
    ]);
  }
}

/// The phone and the computer, with a note and an exam between them.
class _TogetherDrawing extends StatelessWidget {
  const _TogetherDrawing();

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    Widget device(IconData icon) => Container(
          width: 84,
          height: 84,
          decoration: BoxDecoration(color: c.surface1, borderRadius: BorderRadius.circular(Radii.lg)),
          child: Icon(icon, size: 40, color: c.textPrimary),
        );
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Space.xl),
      child: Row(children: [
        device(Icons.smartphone),
        Expanded(
          child: Column(mainAxisSize: MainAxisSize.min, children: [
            Icon(Icons.description_outlined, color: c.cool),
            Padding(padding: const EdgeInsets.all(Space.md), child: Divider(color: c.cool)),
            Icon(Icons.event_note_outlined, color: c.cool),
          ]),
        ),
        device(Icons.computer),
      ]),
    );
  }
}

/// Three things the app keeps to, in a few words each.
class _PrivateDrawing extends StatelessWidget {
  const _PrivateDrawing();

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Group(children: [
      for (final (icon, text) in const [
        (Icons.mic_none, 'Your voice does not go to Thambi'),
        (Icons.photo_camera_outlined, 'Pictures in a question are not kept'),
        (Icons.lock_outline, 'Sync can be switched off'),
      ])
        ListTile(leading: Icon(icon, color: c.cool), title: Text(text)),
    ]);
  }
}
