// Settings, one section per file: the account and sync, studying, answers, and privacy.
import 'package:flutter/material.dart';

import '../../design/tokens.dart';
import 'account_section.dart';
import 'answers_section.dart';
import 'privacy_section.dart';
import 'study_section.dart';

class SettingsScreen extends StatelessWidget {
  const SettingsScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Settings')),
        // A Column, not a lazy list: the page is short, and every row is there for a screen reader.
        body: const SingleChildScrollView(
          padding: EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xl),
          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            AccountSection(),
            StudySection(),
            AnswersSection(),
            PrivacySection(),
            SizedBox(height: Space.xxl),
            SignOutButton(),
          ]),
        ),
      );
}
