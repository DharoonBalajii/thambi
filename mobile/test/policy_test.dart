// The privacy policy on the phone is the same as on the computer: the same text and the same number.
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:thambi_phone/rules/markdown_blocks.dart';
import 'package:thambi_phone/rules/policy.dart';

void main() {
  /// A file of the repository, or null when only the phone app was copied to this computer.
  String? repositoryFile(String path) {
    final file = File('../$path');
    return file.existsSync() ? file.readAsStringSync().replaceAll('\r\n', '\n') : null;
  }

  final copy = File('assets/legal/PRIVACY.md').readAsStringSync().replaceAll('\r\n', '\n');

  test('the text is the one from the computer, word for word', () {
    final original = repositoryFile('leanring-buddy/Legal/PRIVACY.md');
    if (original == null) return markTestSkipped('leanring-buddy/Legal/PRIVACY.md is not there: the copy could not be compared.');
    expect(copy, original, reason: 'copy leanring-buddy/Legal/PRIVACY.md to mobile/assets/legal/PRIVACY.md');
  });

  test('the Mac app asks for the same version', () {
    final swift = repositoryFile('leanring-buddy/ThambiPrivacy.swift');
    if (swift == null) return markTestSkipped('leanring-buddy/ThambiPrivacy.swift is not there: the versions could not be compared.');
    expect(RegExp(r'static let currentVersion = (\d+)').firstMatch(swift)?[1], '$currentPolicyVersion');
  });

  test('the Windows app asks for the same version', () {
    final csharp = repositoryFile('windows/src/Thambi.Core/Privacy/ThambiPrivacy.cs');
    if (csharp == null) return markTestSkipped('ThambiPrivacy.cs is not there: the versions could not be compared.');
    expect(RegExp(r'currentVersion\s*(?:=>|=)\s*(\d+)', caseSensitive: false).firstMatch(csharp)?[1], '$currentPolicyVersion');
  });

  test('the text can be drawn: it has headings and more than one page of words', () {
    final blocks = parseBlocks(copy);
    expect(blocks.first.kind, BlockKind.heading);
    expect(blocks.length, greaterThan(30));
  });

  test('what changed is taken from the policy\'s own words, or left out', () {
    final policy = parseBlocks('# Policy\n\nWords.\n\n## What changed in version 10\n\n- The phone.\n- Reminders.\n\n### Small\n\nMore.\n\n## Age\n\nOld.');
    expect([for (final block in whatChanged(policy)) block.text], ['The phone.', 'Reminders.', 'Small', 'More.']);
    expect(whatChanged(parseBlocks('# Policy\n\n## Changes\n\nWe will say so.')), isEmpty);
  });

  test('the policy says what a reported answer sends, who reads it and how long it stays', () {
    final said = parseBlocks(copy).map((block) => plainText(block.text)).firstWhere((text) => text.startsWith('Reporting an answer'), orElse: () => '');
    for (final part in ['"Report this answer"', 'sends nothing until you press', 'the reason you choose', 'your note', 'the question', 'the answer', 'the version of the app', 'No picture is sent', 'without your name', '90 days', 'when you delete your account']) {
      expect(said, contains(part));
    }
  });

  test('only plain https links can be opened', () {
    final block = parseBlocks('See [our page](https://example.org/a), [this](http://example.org), [that](javascript:alert) and [other](https://example.org@evil.example/).').single;
    final links = linksIn(block);
    expect(links.single.words, 'our page');
    expect('${links.single.address}', 'https://example.org/a');
  });
}
