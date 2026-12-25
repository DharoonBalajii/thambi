// The whole app in a widget test: the sample student, no network, and a phone-sized screen.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:thambi_phone/core/api.dart';
import 'package:thambi_phone/core/app_controller.dart';
import 'package:thambi_phone/core/local_store.dart';
import 'package:thambi_phone/core/session.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/main.dart';

import 'sample_data.dart';

class PhoneHarness {
  PhoneHarness({LocalStore? store, bool signedIn = true, bool withData = true, ThambiApi? api}) : store = store ?? agreedStore() {
    if (withData) loadSampleData(this.store);
    app
      ..ready = true
      ..api = api;
    if (signedIn) app.session = const Session(token: 'thb_phone', name: 'asha', deviceId: 1, server: 'https://api.dhelix.site');
  }

  final LocalStore store;
  late final app = AppController(store: store, vault: SessionVault());
  late final GoRouter router = buildRouter(app);

  /// Where the app is now.
  String get location => router.state.matchedLocation;

  Future<void> pump(WidgetTester tester, {String? location, Brightness brightness = Brightness.light, double textScale = 1, Size size = const Size(1080, 2400), bool still = false}) async {
    // A phone-sized screen (Medium Phone), not the 800x600 test default.
    tester.view.physicalSize = size;
    tester.view.devicePixelRatio = 2.625;
    tester.platformDispatcher.textScaleFactorTestValue = textScale;
    addTearDown(() {
      tester.view.reset();
      tester.platformDispatcher.clearTextScaleFactorTestValue();
    });
    // app.start() does this in the real app.
    app.settings.addListener(router.refresh);
    if (location != null) router.go(location);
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
