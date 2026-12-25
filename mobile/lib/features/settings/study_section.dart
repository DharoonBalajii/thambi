// Studying: the daily reminder and its time, and the home screen widget.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/app_controller.dart';
import '../../core/phone_parts.dart';
import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/reminder_plan.dart';

/// Whether the home screen of this phone takes a widget from an app. It does not change while
/// Thambi is open.
final _widgetOfferProvider = FutureProvider<bool>((ref) => PhoneWidget.canAdd());

class StudySection extends ConsumerStatefulWidget {
  const StudySection({super.key});

  @override
  ConsumerState<StudySection> createState() => _StudySectionState();
}

class _StudySectionState extends ConsumerState<StudySection> {
  bool _isAsking = false;

  /// Android said no the last time the switch was turned on.
  bool _isRefused = false;

  Future<void> _turn(bool on) async {
    final app = ref.read(appProvider);
    if (!on) {
      app.settings.studyReminder = '';
      setState(() => _isRefused = false);
      return;
    }
    if (_isAsking) return;
    setState(() => _isAsking = true);
    final isAllowed = await app.notices.askPermission();
    if (isAllowed) app.settings.studyReminder = StudyReminderPlan.usualTime;
    if (!mounted) return;
    setState(() {
      _isAsking = false;
      _isRefused = !isAllowed;
    });
  }

  Future<void> _pickTime(({int hour, int minute}) time) async {
    final settings = ref.read(settingsProvider);
    final picked = await showTimePicker(context: context, initialTime: TimeOfDay(hour: time.hour, minute: time.minute));
    // Turned off on the way, or signed out: then there is no time to change.
    if (picked == null || settings.studyReminder.isEmpty) return;
    settings.studyReminder = StudyReminderPlan.saved(hour: picked.hour, minute: picked.minute);
  }

  @override
  Widget build(BuildContext context) {
    final saved = ref.watch(settingsProvider).studyReminder, time = StudyReminderPlan.time(saved), canAdd = ref.watch(_widgetOfferProvider).value;
    final small = context.text.bodyMedium;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      const SectionLabel('Studying'),
      Group(children: [
        SwitchListTile(
          secondary: const Icon(Icons.alarm),
          title: const Text('Remind me to study'),
          subtitle: Text('Once a day, when cards or tasks are waiting. It never names a subject.', style: small),
          value: time != null,
          onChanged: _isAsking ? null : _turn,
        ),
        if (time != null)
          ListTile(
            leading: const Icon(Icons.schedule),
            title: const Text('Time'),
            subtitle: Text('It may come a few minutes later.', style: small),
            trailing: Text(MaterialLocalizations.of(context).formatTimeOfDay(TimeOfDay(hour: time.hour, minute: time.minute), alwaysUse24HourFormat: MediaQuery.alwaysUse24HourFormatOf(context)), style: context.text.bodyLarge?.copyWith(fontFamily: monoFamily)),
            onTap: () => _pickTime(time),
          ),
        if (_isRefused)
          const ListTile(
            title: Text('Android does not let Thambi show notifications.'),
            subtitle: Text('Allow them on Thambi\'s page in Android\'s settings, then turn this on again.'),
            trailing: TextButton(onPressed: PhoneApp.openSettings, child: Text('Open')),
          ),
        if (canAdd == true)
          ListTile(
            leading: const Icon(Icons.widgets_outlined),
            title: const Text('Add to home screen'),
            subtitle: Text('Days to the next exam and cards due', style: small),
            onTap: PhoneWidget.add,
          )
        else if (canAdd == false)
          ListTile(
            leading: const Icon(Icons.widgets_outlined),
            title: const Text('Home screen widget'),
            subtitle: Text('To add it, hold an empty spot on your home screen, then choose Widgets and Thambi.', style: small),
          ),
      ]),
    ]);
  }
}
