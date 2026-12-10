// First screen: link this phone to the student's Thambi account by scanning the code the Mac
// shows (Settings, Connect phone), typing it, or signing in with the account in the browser.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:mobile_scanner/mobile_scanner.dart';

import '../../core/api.dart';
import '../../core/app_controller.dart';
import '../../design/tokens.dart';

/// The QR code holds "thambi-pair:ABCDE-FGHJK". A bare code also works.
String? codeFromScan(String raw) {
  final text = raw.trim();
  final code = text.startsWith('thambi-pair:') ? text.substring(12) : text;
  final plain = code.toUpperCase().replaceAll(RegExp(r'[\s-]'), '');
  return RegExp(r'^[A-HJ-NP-Z2-9]{10}$').hasMatch(plain) ? '${plain.substring(0, 5)}-${plain.substring(5)}' : null;
}

class PairScreen extends ConsumerStatefulWidget {
  const PairScreen({super.key});
  @override
  ConsumerState<PairScreen> createState() => _PairScreenState();
}

class _PairScreenState extends ConsumerState<PairScreen> {
  final _code = TextEditingController();
  bool _busy = false;
  String? _error;

  /// Set while the browser sign-in is open; completing it gives up the wait.
  Completer<void>? _browserWait;

  @override
  void dispose() {
    _code.dispose();
    super.dispose();
  }

  Future<void> _submit(String raw) async {
    final code = codeFromScan(raw);
    if (code == null) {
      setState(() => _error = 'That is not a Thambi code. It looks like ABCDE-FGHJK.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(appProvider).pair(code, 'Android phone');
      HapticFeedback.lightImpact();
    } on ApiError catch (e) {
      setState(() => _error = e.message);
    } catch (_) {
      setState(() => _error = 'Could not reach Thambi Cloud. Check your connection.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _signInWithAccount() async {
    final cancel = Completer<void>();
    setState(() {
      _busy = true;
      _browserWait = cancel;
      _error = null;
    });
    final app = ref.read(appProvider);
    try {
      final result = await app.signInWithAccount('Android phone', cancel: cancel.future);
      switch (result.outcome) {
        case AccountSignInOutcome.done:
          HapticFeedback.lightImpact();
        case AccountSignInOutcome.gaveUp:
          break;
        case AccountSignInOutcome.noBrowser:
          if (mounted) setState(() => _error = 'No browser opened. Install or turn on a browser, then try again.');
        case AccountSignInOutcome.needsInvite:
          if (!mounted) return;
          final invite = await _askForInvite();
          if (invite == null) return;
          await app.finishAccountSignIn(result.clerkSession!, 'Android phone', invite: invite);
          HapticFeedback.lightImpact();
      }
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = e.message);
    } catch (_) {
      if (mounted) setState(() => _error = 'Could not reach Thambi Cloud. Check your connection.');
    } finally {
      if (mounted) {
        setState(() {
          _busy = false;
          _browserWait = null;
        });
      }
    }
  }

  Future<String?> _askForInvite() {
    final field = TextEditingController();
    return showDialog<String>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Invite code'),
        content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
          const Text('Enter your invite code once to turn on Thambi Cloud for this account. Do it within a minute, or sign in again.'),
          const SizedBox(height: Space.md),
          TextField(
            controller: field,
            autofocus: true,
            autocorrect: false,
            style: const TextStyle(fontFamily: monoFamily),
            onSubmitted: (v) => Navigator.of(context).pop(v),
          ),
        ]),
        actions: [
          TextButton(onPressed: () => Navigator.of(context).pop(), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.of(context).pop(field.text), child: const Text('Continue')),
        ],
      ),
    ).whenComplete(field.dispose);
  }

  Future<void> _scan() async {
    final raw = await Navigator.of(context).push<String>(MaterialPageRoute(builder: (_) => const _ScanPage(), fullscreenDialog: true));
    if (raw != null) await _submit(raw);
  }

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Scaffold(
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.fromLTRB(Space.xl, Space.xxl * 2, Space.xl, Space.xl),
          children: [
            // A ListView stretches its children; Align keeps the tile square.
            Align(
              alignment: Alignment.centerLeft,
              child: Container(
                width: 56,
                height: 56,
                alignment: Alignment.center,
                decoration: BoxDecoration(color: c.coolSubtle, borderRadius: BorderRadius.circular(Radii.md)),
                child: Icon(Icons.school_outlined, color: c.cool, size: 28),
              ),
            ),
            const SizedBox(height: Space.xl),
            Text('Thambi on your phone', style: context.text.headlineMedium),
            const SizedBox(height: Space.sm),
            Text('Your exams, reminders and the notes Thambi writes on your Mac, here too.', style: context.text.bodyLarge?.copyWith(color: c.textSecondary)),
            const SizedBox(height: Space.xxl),
            _Step(number: 1, text: 'On your Mac, open Thambi, then Settings, then Connect phone.'),
            _Step(number: 2, text: 'Scan the code it shows. It works for 5 minutes.'),
            const SizedBox(height: Space.xxl),
            FilledButton.icon(onPressed: _busy ? null : _scan, icon: const Icon(Icons.qr_code_scanner), label: const Text('Scan the code')),
            const SizedBox(height: Space.xl),
            Text('Or type it', style: context.text.labelMedium),
            const SizedBox(height: Space.sm),
            TextField(
              controller: _code,
              enabled: !_busy,
              textCapitalization: TextCapitalization.characters,
              autocorrect: false,
              style: const TextStyle(fontFamily: monoFamily, fontSize: 18, letterSpacing: 2),
              decoration: InputDecoration(
                hintText: 'ABCDE-FGHJK',
                suffixIcon: _busy
                    ? const Padding(padding: EdgeInsets.all(14), child: SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)))
                    : IconButton(icon: const Icon(Icons.arrow_forward), onPressed: () => _submit(_code.text)),
              ),
              onSubmitted: _submit,
            ),
            const SizedBox(height: Space.xxl),
            Text('No Mac? Use Thambi on your phone alone.', style: context.text.labelMedium),
            const SizedBox(height: Space.sm),
            if (_browserWait == null)
              OutlinedButton.icon(
                onPressed: _busy ? null : _signInWithAccount,
                icon: const Icon(Icons.person_outline),
                label: const Text('Sign in with a Thambi account'),
              )
            else
              Row(children: [
                const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)),
                const SizedBox(width: Space.md),
                Expanded(child: Text('Finish signing in in your browser, then come back here.', style: context.text.bodyMedium)),
                TextButton(onPressed: () => _browserWait?.complete(), child: const Text('Cancel')),
              ]),
            AnimatedSize(
              duration: Motion.of(context, Motion.fast),
              child: _error == null
                  ? const SizedBox(width: double.infinity)
                  : Padding(
                      padding: const EdgeInsets.only(top: Space.md),
                      child: Text(_error!, style: TextStyle(color: c.danger, fontSize: 14)),
                    ),
            ),
          ],
        ),
      ),
    );
  }
}

class _Step extends StatelessWidget {
  const _Step({required this.number, required this.text});
  final int number;
  final String text;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Padding(
      padding: const EdgeInsets.only(bottom: Space.md),
      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Container(
          width: 24,
          height: 24,
          alignment: Alignment.center,
          decoration: BoxDecoration(color: c.surface2, shape: BoxShape.circle),
          child: Text('$number', style: TextStyle(fontFamily: monoFamily, fontSize: 12, color: c.textSecondary)),
        ),
        const SizedBox(width: Space.md),
        Expanded(child: Padding(padding: const EdgeInsets.only(top: 2), child: Text(text, style: context.text.bodyMedium))),
      ]),
    );
  }
}

class _ScanPage extends StatefulWidget {
  const _ScanPage();
  @override
  State<_ScanPage> createState() => _ScanPageState();
}

class _ScanPageState extends State<_ScanPage> {
  final _controller = MobileScannerController(formats: const [BarcodeFormat.qrCode]);
  bool _done = false;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: Colors.black,
      appBar: AppBar(backgroundColor: Colors.black, foregroundColor: Colors.white, title: const Text('Scan the code on your Mac')),
      body: Stack(children: [
        MobileScanner(
          controller: _controller,
          onDetect: (capture) {
            if (_done) return;
            for (final barcode in capture.barcodes) {
              final raw = barcode.rawValue;
              if (raw != null && codeFromScan(raw) != null) {
                _done = true;
                HapticFeedback.selectionClick();
                Navigator.of(context).pop(raw);
                return;
              }
            }
          },
        ),
        Center(
          child: Container(
            width: 240,
            height: 240,
            decoration: BoxDecoration(border: Border.all(color: Colors.white70, width: 2), borderRadius: BorderRadius.circular(Radii.lg)),
          ),
        ),
      ]),
    );
  }
}
