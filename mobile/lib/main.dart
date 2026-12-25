// Thambi Phone: exams and reminders, today's plan, flashcards, questions, and notes shared with
// Thambi on the computer.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';

import 'core/app_controller.dart';
import 'core/crash_reports.dart';
import 'core/local_store.dart';
import 'core/phone_parts.dart';
import 'core/session.dart';
import 'core/study_upkeep.dart';
import 'design/tokens.dart';
import 'features/ask/ask_screen.dart';
import 'features/exams/add_schedule_screen.dart';
import 'features/exams/exams_screen.dart';
import 'features/focus/focus_screen.dart';
import 'features/lock/app_lock_gate.dart';
import 'features/notes/note_editor_screen.dart';
import 'features/notes/notes_screen.dart';
import 'features/pairing/pair_screen.dart';
import 'features/plan/plan_screen.dart';
import 'features/practice/practice_screen.dart';
import 'features/practice/quiz_screen.dart';
import 'features/practice/review_screen.dart';
import 'features/privacy/consent_screen.dart';
import 'features/privacy/leaves_screen.dart';
import 'features/privacy/policy_screen.dart';
import 'features/scan/scan_screen.dart';
import 'features/settings/settings_screen.dart';
import 'features/today/today_screen.dart';
import 'features/welcome/welcome_screen.dart';
import 'features/writer/writer_screen.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final dir = await getApplicationSupportDirectory();
  final store = LocalStore.open(p.join(dir.path, 'thambi.db'));
  final app = AppController(store: store, vault: SessionVault());
  CrashReports.start(settings: app.settings, sent: app.sent, folder: dir);
  // Draw at once from the local copy; Firebase and the session load right after.
  unawaited(app.start());
  runApp(ProviderScope(
    overrides: [
      appProvider.overrideWith((ref) => app),
      storeProvider.overrideWith((ref) => store),
    ],
    child: ThambiPhone(app: app),
  ));
}

class ThambiPhone extends StatefulWidget {
  const ThambiPhone({super.key, required this.app});
  final AppController app;
  @override
  State<ThambiPhone> createState() => _ThambiPhoneState();
}

class _ThambiPhoneState extends State<ThambiPhone> with WidgetsBindingObserver {
  late final GoRouter _router = buildRouter(widget.app);
  late final _upkeep = StudyUpkeep(widget.app);
  StreamSubscription<void>? _shared;

  @override
  void initState() {
    super.initState();
    _upkeep.start();
    WidgetsBinding.instance.addObserver(this);
    widget.app.addListener(_openNext);
    widget.app.openNext.addListener(_openNext);
    _shared = PhoneShare.instance.arrived.listen((_) => _collectShared());
    unawaited(_collectShared());
  }

  @override
  void dispose() {
    _upkeep.dispose();
    WidgetsBinding.instance.removeObserver(this);
    widget.app.removeListener(_openNext);
    widget.app.openNext.removeListener(_openNext);
    _shared?.cancel();
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    // Back in the app: pick up anything a nudge asked for while it was closed.
    if (state == AppLifecycleState.resumed) {
      widget.app.sync?.run();
      _upkeep.back();
    } else if (state == AppLifecycleState.paused) {
      _upkeep.left();
    }
  }

  /// Something was shared into Thambi from another app: the Ask page shows it.
  Future<void> _collectShared() async {
    final item = await PhoneShare.instance.collect();
    if (item == null || !mounted) return;
    widget.app.shared.value = item;
    widget.app.openNext.value = '/ask';
  }

  /// Goes where a notification or a share asked to, once the app can be used.
  void _openNext() {
    final location = widget.app.openNext.value;
    if (location == null || !widget.app.inUse) return;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || widget.app.openNext.value != location) return;
      widget.app.openNext.value = null;
      if (_tabs.any((tab) => tab.path == location)) {
        _router.go(location);
      } else {
        _router.push(location);
      }
    });
    WidgetsBinding.instance.ensureVisualUpdate();
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp.router(
      title: 'Thambi',
      debugShowCheckedModeBanner: false,
      theme: buildTheme(Brightness.light),
      darkTheme: buildTheme(Brightness.dark),
      routerConfig: _router,
      builder: (context, child) => AppLockGate(lock: widget.app.lock, child: child ?? const SizedBox.shrink()),
    );
  }
}

class _Tab {
  const _Tab(this.path, this.label, this.icon, this.selectedIcon);
  final String path;
  final String label;
  final IconData icon;
  final IconData selectedIcon;
}

const _tabs = [
  _Tab('/today', 'Today', Icons.today_outlined, Icons.today),
  _Tab('/practice', 'Practice', Icons.style_outlined, Icons.style),
  _Tab('/ask', 'Ask', Icons.chat_bubble_outline, Icons.chat_bubble),
  _Tab('/notes', 'Notes', Icons.description_outlined, Icons.description),
  _Tab('/exams', 'Exams', Icons.event_note_outlined, Icons.event_note),
];

GoRouter buildRouter(AppController app) {
  return GoRouter(
    initialLocation: '/today',
    refreshListenable: app,
    redirect: (context, state) {
      final at = state.matchedLocation;
      if (!app.ready) return at == '/loading' ? null : '/loading';
      // The pages before the app itself, in this order: welcome, privacy, sign in.
      final first = !app.settings.welcomeDone
          ? '/welcome'
          : !app.hasAgreed
              ? '/consent'
              : !app.signedIn
                  ? '/pair'
                  : null;
      if (first != null) return at == first || at == '/policy' ? null : first;
      if (const ['/loading', '/welcome', '/consent', '/pair'].contains(at)) return '/today';
      return null;
    },
    routes: [
      GoRoute(path: '/loading', builder: (_, _) => const Scaffold()),
      GoRoute(path: '/welcome', builder: (_, _) => const WelcomeScreen()),
      GoRoute(path: '/consent', builder: (_, _) => const ConsentScreen()),
      GoRoute(path: '/policy', builder: (_, _) => const PolicyScreen()),
      GoRoute(path: '/pair', builder: (_, _) => const PairScreen()),
      StatefulShellRoute.indexedStack(
        builder: (context, state, shell) => _Shell(shell: shell),
        branches: [
          StatefulShellBranch(routes: [GoRoute(path: '/today', builder: (_, _) => const TodayScreen())]),
          StatefulShellBranch(routes: [GoRoute(path: '/practice', builder: (_, _) => const PracticeScreen())]),
          StatefulShellBranch(routes: [GoRoute(path: '/ask', builder: (_, _) => const AskScreen())]),
          StatefulShellBranch(routes: [GoRoute(path: '/notes', builder: (_, _) => const NotesScreen())]),
          StatefulShellBranch(routes: [GoRoute(path: '/exams', builder: (_, _) => const ExamsScreen())]),
        ],
      ),
      GoRoute(path: '/practice/review', builder: (_, s) => ReviewScreen(subject: s.uri.queryParameters['subject'])),
      GoRoute(path: '/practice/quiz/:id', builder: (_, s) => QuizScreen(noteId: s.pathParameters['id']!)),
      GoRoute(path: '/plan', builder: (_, _) => const PlanScreen()),
      GoRoute(path: '/focus', builder: (_, _) => const FocusScreen()),
      GoRoute(path: '/scan', builder: (_, _) => const ScanScreen()),
      GoRoute(path: '/exams/add', builder: (_, _) => const AddScheduleScreen()),
      GoRoute(path: '/exams/:id', builder: (_, s) => ExamDetailScreen(id: s.pathParameters['id']!)),
      GoRoute(path: '/notes/new', builder: (_, _) => const NoteEditorScreen()),
      GoRoute(path: '/notes/:id', builder: (_, s) => ReaderScreen(id: s.pathParameters['id']!, at: int.tryParse(s.uri.queryParameters['at'] ?? ''))),
      GoRoute(path: '/notes/:id/edit', builder: (_, s) => NoteEditorScreen(id: s.pathParameters['id'])),
      GoRoute(path: '/notes/:id/ask', builder: (_, s) => AskScreen(noteId: s.pathParameters['id'])),
      GoRoute(path: '/write', builder: (_, _) => const WriterScreen()),
      GoRoute(path: '/settings', builder: (_, _) => const SettingsScreen()),
      GoRoute(path: '/leaves', builder: (_, _) => const LeavesScreen()),
    ],
  );
}

class _Shell extends StatelessWidget {
  const _Shell({required this.shell});
  final StatefulNavigationShell shell;

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: shell,
      bottomNavigationBar: NavigationBar(
        selectedIndex: shell.currentIndex,
        onDestinationSelected: (i) => shell.goBranch(i, initialLocation: i == shell.currentIndex),
        destinations: [for (final tab in _tabs) NavigationDestination(icon: Icon(tab.icon), selectedIcon: Icon(tab.selectedIcon), label: tab.label)],
      ),
    );
  }
}
