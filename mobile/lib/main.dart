// Thambi Phone: exam schedule and reminders, notes from the Mac, and "Write for me".
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';

import 'core/app_controller.dart';
import 'core/local_store.dart';
import 'core/session.dart';
import 'design/tokens.dart';
import 'features/exams/add_schedule_screen.dart';
import 'features/exams/exams_screen.dart';
import 'features/notes/notes_screen.dart';
import 'features/pairing/pair_screen.dart';
import 'features/settings/settings_screen.dart';
import 'features/today/today_screen.dart';
import 'features/writer/writer_screen.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final dir = await getApplicationSupportDirectory();
  final store = LocalStore.open(p.join(dir.path, 'thambi.db'));
  final app = AppController(store: store, vault: SessionVault());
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
  StreamSubscription<String>? _openExam;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _openExam = widget.app.openExamRequests.stream.listen((id) => _router.push('/exams/$id'));
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _openExam?.cancel();
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    // Back in the app: pick up anything a nudge asked for while it was closed.
    if (state == AppLifecycleState.resumed) widget.app.sync?.run();
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp.router(
      title: 'Thambi',
      debugShowCheckedModeBanner: false,
      theme: buildTheme(Brightness.light),
      darkTheme: buildTheme(Brightness.dark),
      routerConfig: _router,
    );
  }
}

GoRouter buildRouter(AppController app) {
  return GoRouter(
    initialLocation: '/today',
    refreshListenable: app,
    redirect: (context, state) {
      if (!app.ready) return state.matchedLocation == '/loading' ? null : '/loading';
      final pairing = state.matchedLocation == '/pair';
      if (!app.signedIn) return pairing ? null : '/pair';
      if (pairing || state.matchedLocation == '/loading') return '/today';
      return null;
    },
    routes: [
      GoRoute(path: '/loading', builder: (_, _) => const Scaffold()),
      GoRoute(path: '/pair', builder: (_, _) => const PairScreen()),
      StatefulShellRoute.indexedStack(
        builder: (context, state, shell) => _Shell(shell: shell),
        branches: [
          StatefulShellBranch(routes: [GoRoute(path: '/today', builder: (_, _) => const TodayScreen())]),
          StatefulShellBranch(routes: [GoRoute(path: '/exams', builder: (_, _) => const ExamsScreen())]),
          StatefulShellBranch(routes: [GoRoute(path: '/notes', builder: (_, _) => const NotesScreen())]),
        ],
      ),
      GoRoute(path: '/exams/add', builder: (_, _) => const AddScheduleScreen()),
      GoRoute(path: '/exams/:id', builder: (_, s) => ExamDetailScreen(id: s.pathParameters['id']!)),
      GoRoute(path: '/notes/:id', builder: (_, s) => ReaderScreen(id: s.pathParameters['id']!)),
      GoRoute(path: '/write', builder: (_, _) => const WriterScreen()),
      GoRoute(path: '/settings', builder: (_, _) => const SettingsScreen()),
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
        destinations: const [
          NavigationDestination(icon: Icon(Icons.today_outlined), selectedIcon: Icon(Icons.today), label: 'Today'),
          NavigationDestination(icon: Icon(Icons.event_note_outlined), selectedIcon: Icon(Icons.event_note), label: 'Exams'),
          NavigationDestination(icon: Icon(Icons.description_outlined), selectedIcon: Icon(Icons.description), label: 'Notes'),
        ],
      ),
    );
  }
}
