// Practice: the flashcards that are due today, by subject, and a quick quiz on a note.
import 'package:flutter/material.dart';

import '../../design/components.dart';

class PracticeScreen extends StatelessWidget {
  const PracticeScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Practice')),
        body: const Center(child: EmptyState(icon: Icons.style_outlined, title: 'Practice', body: 'Cards that are due show up here.')),
      );
}
