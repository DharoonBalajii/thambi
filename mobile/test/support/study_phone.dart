// The app in the tests of studying: flashcards, a plan, notifications that only write down what was
// planned, and a clock the test can set for the parts that ask the study store for the time.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/notices.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/core/study_store.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/main.dart';
import 'package:thambi_phone/rules/sync_format.dart';

import 'sample_data.dart';

/// Android's notifications, or what a phone would show of them.
class FakeNotices extends Notices {
  FakeNotices({this.allowed = true}) : super(onOpen: (_) {});
  bool allowed;

  /// By number, the way Android keeps them.
  final planned = <int, PlannedNotice>{};
  int changes = 0;

  @override
  Future<bool> start() async => true;
  @override
  Future<bool> get isAllowed async => allowed;
  @override
  Future<bool> askPermission() async => allowed;
  @override
  Future<void> reschedule(Iterable<int> ids, List<PlannedNotice> planned) async {
    changes++;
    ids.forEach(this.planned.remove);
    for (final notice in planned) {
      this.planned[notice.id] = notice;
    }
  }
}

class StudyApp extends AppController {
  StudyApp({required super.store, required this.fakeNotices, required DateTime Function() now})
      : _study = StudyStore(store, now: now),
        super(vault: SessionVault());
  final FakeNotices fakeNotices;
  final StudyStore _study;

  @override
  Notices get notices => fakeNotices;
  @override
  StudyStore get study => _study;
}

class StudyPhone {
  StudyPhone({LocalStore? store, ThambiApi? api, bool withNotes = false, bool allowed = true}) : store = store ?? agreedStore() {
    notices.allowed = allowed;
    if (withNotes) {
      this.store
        ..put('document', 'd-physics', physicsNotes)
        ..put('document', 'd-chem', chemistryNotes);
    }
    app
      ..ready = true
      ..session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site')
      ..api = api;
  }

  final LocalStore store;
  final notices = FakeNotices();

  /// The time for the study store. Null: the real one.
  DateTime? clock;
  late final app = StudyApp(store: store, fakeNotices: notices, now: () => clock ?? DateTime.now());
  late final GoRouter router = buildRouter(app);
  StudyStore get study => app.study;
  String get location => router.state.matchedLocation;

  Future<void> open(WidgetTester tester, String location, {Brightness brightness = Brightness.light, double textScale = 1, bool still = false}) async {
    // A phone-sized screen (Medium Phone), not the 800x600 test default.
    tester.view.physicalSize = const Size(1080, 2400);
    tester.view.devicePixelRatio = 2.625;
    tester.platformDispatcher.textScaleFactorTestValue = textScale;
    addTearDown(tester.view.reset);
    addTearDown(tester.platformDispatcher.clearTextScaleFactorTestValue);
    router.go(location);
    await tester.pumpWidget(ProviderScope(
      overrides: [appProvider.overrideWith((ref) => app), storeProvider.overrideWith((ref) => store)],
      child: MaterialApp.router(
        theme: buildTheme(brightness),
        routerConfig: router,
        // Android's "Remove animations".
        builder: (context, child) => MediaQuery(data: MediaQuery.of(context).copyWith(disableAnimations: still), child: child ?? const SizedBox.shrink()),
      ),
    ));
    await tester.pumpAndSettle();
  }
}

/// What is copied ends up in this list instead of the phone's clipboard.
List<String> catchCopies(WidgetTester tester) {
  final copied = <String>[], messenger = tester.binding.defaultBinaryMessenger;
  messenger.setMockMethodCallHandler(SystemChannels.platform, (call) async {
    final data = call.arguments;
    if (call.method == 'Clipboard.setData' && data is Map) copied.add('${data['text']}');
    return null;
  });
  addTearDown(() => messenger.setMockMethodCallHandler(SystemChannels.platform, null));
  return copied;
}

String cardId(int n) => '00000000-0000-4000-8000-${n.toString().padLeft(12, '0')}';

/// Puts a card in the store as if it came from the computer.
SyncCard addCard(LocalStore store, int n, {Duration dueIn = const Duration(hours: -1), String subject = 'Physics', String? source}) {
  final now = DateTime.now();
  final card = SyncCard(id: cardId(n), front: 'Question $n', back: 'Answer $n', subject: subject, source: source, created: now.millisecondsSinceEpoch - 100000 + n, due: now.add(dueIn).millisecondsSinceEpoch);
  store.put('card', card.id, card.encode());
  return card;
}

const planId = '7b1e2c34-5d6f-4a80-9b1c-2d3e4f506172';

/// A plan with an exam in five days: yesterday, today and tomorrow have tasks.
SyncPlan addPlan(LocalStore store, {String id = planId, String subject = 'Physics', List<PlanDay>? days}) {
  final plan = SyncPlan(
    id: id,
    subject: subject,
    examDate: dayFromToday(5),
    units: const ['Unit 1', 'Unit 2'],
    days: days ??
        [
          PlanDay(dayFromToday(-1), const [PlanTask(PlanTaskKind.learn, 'Unit 1')]),
          PlanDay(dayFromToday(0), const [PlanTask(PlanTaskKind.learn, 'Unit 2'), PlanTask(PlanTaskKind.papers)]),
          PlanDay(dayFromToday(1), const [PlanTask(PlanTaskKind.fullRevision)]),
        ],
    questions: const [PlanQuestion(text: 'State the laws of motion.', asked: 3, years: ['2023', '2024'], marks: 5)],
  );
  store.put('plan', id, plan.encode());
  return plan;
}
