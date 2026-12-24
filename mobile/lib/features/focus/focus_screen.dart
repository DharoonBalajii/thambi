// The focus timer: a quiet stretch of study that counts toward the streak.
import 'package:flutter/material.dart';

import '../../design/components.dart';

class FocusScreen extends StatelessWidget {
  const FocusScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Focus')),
        body: const Center(child: EmptyState(icon: Icons.timer_outlined, title: 'Focus', body: 'A quiet stretch of study that counts toward your streak.')),
      );
}
