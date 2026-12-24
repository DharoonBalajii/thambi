// The version of the privacy policy. The same number as ThambiPrivacy.currentVersion in the Mac app
// and Core/Privacy/ThambiPrivacy.cs in the Windows app: raise all three when Legal/PRIVACY.md
// changes, and copy the text to assets/legal/PRIVACY.md. test/policy_test.dart fails when one was
// forgotten.
import 'markdown_blocks.dart';

const currentPolicyVersion = 10;

/// The policy's own list of what is new: everything under a heading that starts with "What changed".
/// Empty when the text has no such part.
List<Block> whatChanged(List<Block> policy) {
  final start = policy.indexWhere((b) => b.kind == BlockKind.heading && b.text.toLowerCase().startsWith('what changed'));
  if (start < 0) return const [];
  final level = policy[start].level;
  final part = <Block>[];
  for (final block in policy.skip(start + 1)) {
    if (block.kind == BlockKind.heading && block.level <= level) break;
    part.add(block);
  }
  return part;
}

/// A link a document offers: its words, and where it goes.
class DocumentLink {
  const DocumentLink(this.words, this.address);
  final String words;
  final Uri address;
}

final _link = RegExp(r'\[([^\]]+)\]\(([^)\s]+)\)');

/// The links in one block that may be opened: https only, and no address that hides where it goes.
List<DocumentLink> linksIn(Block block) {
  final links = <DocumentLink>[];
  for (final text in [block.text, for (final row in block.rows) ...row]) {
    for (final match in _link.allMatches(text)) {
      final address = Uri.tryParse(match[2]!);
      if (address == null || !address.isScheme('https') || address.host.isEmpty || address.userInfo.isNotEmpty) continue;
      links.add(DocumentLink(plainText(match[1]!), address));
    }
  }
  return links;
}
