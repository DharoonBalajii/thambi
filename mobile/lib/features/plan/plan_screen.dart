// The exam plan made on the computer: its days and tasks, ticked off here or there.
import 'package:flutter/material.dart';

import '../../design/components.dart';

class PlanScreen extends StatelessWidget {
  const PlanScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Plan')),
        body: const Center(child: EmptyState(icon: Icons.checklist_outlined, title: 'Plan', body: 'Plans made on your computer show up here.')),
      );
}
