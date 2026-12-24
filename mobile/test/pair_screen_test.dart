// Scanning the code: the student hears what the camera is for before Android asks, and can always
// type the code instead.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/design/tokens.dart';
import 'package:thambi_phone/features/pairing/pair_screen.dart';

import 'support/harness.dart';

void main() {
  const channel = MethodChannel('thambi/app');
  late List<String> calls;

  setUp(() {
    TestWidgetsFlutterBinding.ensureInitialized();
    calls = [];
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(channel, (call) async {
      calls.add(call.method);
      return false;
    });
  });
  tearDown(() => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(channel, null));

  bool codeHasFocus(WidgetTester tester) => tester.widget<TextField>(find.byType(TextField)).focusNode!.hasFocus;

  testWidgets('nothing asks for the camera until "Scan the code" is pressed, and then it is explained first', (tester) async {
    final h = PhoneHarness(signedIn: false, withData: false);
    await h.pump(tester);
    expect(calls, isEmpty);
    await tester.tap(find.text('Scan the code'));
    await tester.pumpAndSettle();
    expect(calls, ['cameraAllowed']);
    expect(find.text('Scan with the camera'), findsOneWidget);
    expect(find.textContaining('No picture is kept or sent.'), findsOneWidget);

    await tester.tap(find.text('Type the code'));
    await tester.pumpAndSettle();
    expect(find.text('Scan with the camera'), findsNothing);
    expect(codeHasFocus(tester), isTrue);
  });

  testWidgets('after a "no" it says how to type the code and where to allow the camera', (tester) async {
    var typed = 0, opened = 0;
    await tester.pumpWidget(MaterialApp(theme: buildTheme(Brightness.light), home: Scaffold(body: NoCamera(refused: true, onType: () => typed++, onSettings: () => opened++))));
    expect(find.textContaining('You can type the code instead.'), findsOneWidget);
    expect(find.textContaining('Permissions'), findsOneWidget);
    await tester.tap(find.text('Type the code'));
    await tester.tap(find.text('Open Android settings'));
    expect((typed, opened), (1, 1));
  });

  testWidgets('a camera that does not start is not blamed on the student', (tester) async {
    await tester.pumpWidget(MaterialApp(theme: buildTheme(Brightness.dark), home: Scaffold(body: NoCamera(refused: false, onType: () {}, onSettings: () {}))));
    expect(find.text('The camera did not start'), findsOneWidget);
    expect(find.text('Open Android settings'), findsNothing);
    expect(find.text('Type the code'), findsOneWidget);
  });
}
