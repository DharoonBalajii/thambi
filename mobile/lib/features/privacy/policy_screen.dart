// The privacy policy, the same text and version as in the Mac and Windows apps.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../design/components.dart';
import '../../design/tokens.dart';
import '../../rules/markdown_blocks.dart';
import '../../rules/policy.dart';
import '../notes/notes_screen.dart' show BlockView;

/// The policy that came with the app.
Future<List<Block>> loadPolicy() async => parseBlocks(await rootBundle.loadString('assets/legal/PRIVACY.md'));

class PolicyScreen extends StatefulWidget {
  const PolicyScreen({super.key});
  @override
  State<PolicyScreen> createState() => _PolicyScreenState();
}

class _PolicyScreenState extends State<PolicyScreen> {
  late final Future<List<Block>> _policy = loadPolicy();

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Privacy policy')),
        body: FutureBuilder<List<Block>>(
          future: _policy,
          builder: (context, snap) {
            if (snap.hasError) {
              return const Center(child: EmptyState(icon: Icons.policy_outlined, title: 'The policy could not be opened', body: 'You can read the same text in Thambi on your computer.'));
            }
            final blocks = snap.data;
            if (blocks == null) return const SizedBox.shrink();
            return ListView.builder(
              padding: const EdgeInsets.fromLTRB(Space.xl, 0, Space.xl, Space.xxl * 2),
              itemCount: blocks.length,
              itemBuilder: (context, i) => _PolicyBlock(blocks[i]),
            );
          },
        ),
      );
}

/// A part of the text, and under it a button for each web address in it. Nothing opens by itself.
class _PolicyBlock extends StatelessWidget {
  const _PolicyBlock(this.block);
  final Block block;

  Future<void> _open(BuildContext context, Uri address) async {
    final messenger = ScaffoldMessenger.of(context);
    var opened = false;
    try {
      opened = await launchUrl(address, mode: LaunchMode.externalApplication);
    } catch (_) {
      // No browser on this phone: said below.
    }
    if (!opened) messenger.showSnackBar(const SnackBar(content: Text('This phone could not open the page.')));
  }

  @override
  Widget build(BuildContext context) {
    final links = linksIn(block);
    if (links.isEmpty) return BlockView(block);
    return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      BlockView(block),
      for (final link in links)
        TextButton.icon(onPressed: () => _open(context, link.address), icon: const Icon(Icons.open_in_new, size: 18), label: Text('${link.words} (${link.address.host})')),
    ]);
  }
}
