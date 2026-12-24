// Five questions on one note. The ones answered wrong become flashcards.
import 'package:flutter/material.dart';

import '../../design/components.dart';

class QuizScreen extends StatelessWidget {
  const QuizScreen({super.key, required this.noteId});
  final String noteId;

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Quick quiz')),
        body: const Center(child: EmptyState(icon: Icons.quiz_outlined, title: 'Quick quiz', body: 'Five questions on a note.')),
      );
}
