// Reviewing flashcards one after another. Works without a connection.
import 'package:flutter/material.dart';

import '../../design/components.dart';

class ReviewScreen extends StatelessWidget {
  const ReviewScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Review')),
        body: const Center(child: EmptyState(icon: Icons.style_outlined, title: 'Review', body: 'Nothing is due right now.')),
      );
}
