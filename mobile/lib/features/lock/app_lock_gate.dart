// The app lock: with it on, Thambi asks for the phone's own fingerprint, face or PIN when it
// opens, and hides what it shows in the recent-apps view. While it is locked the pages stay alive
// under the lock page, so nothing typed is lost, but nothing of them is drawn, tapped or read out.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../core/app_lock.dart';
import '../../core/phone_parts.dart';
import '../../design/tokens.dart';

class AppLockGate extends StatefulWidget {
  const AppLockGate({super.key, required this.lock, required this.child});
  final AppLock lock;
  final Widget child;

  @override
  State<AppLockGate> createState() => _AppLockGateState();
}

class _AppLockGateState extends State<AppLockGate> with WidgetsBindingObserver {
  late final AppLifecycleListener _life;
  late bool _covered;

  /// Whether the pages want the back button (Android asks beforehand, to draw its own preview).
  bool _pagesTakeBack = false;

  bool get _shouldCover => widget.lock.locked || widget.lock.wasTurnedOff;

  @override
  void initState() {
    super.initState();
    _covered = _shouldCover;
    // Before the router's own: observers are asked in this order when back is pressed.
    WidgetsBinding.instance.addObserver(this);
    _life = AppLifecycleListener(onHide: widget.lock.left, onShow: widget.lock.back, onResume: widget.lock.resumed);
    widget.lock.addListener(_changed);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) widget.lock.start();
    });
  }

  @override
  void dispose() {
    widget.lock.removeListener(_changed);
    _life.dispose();
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  void _changed() {
    if (!mounted) return;
    final cover = _shouldCover;
    if (cover != _covered) unawaited(SystemNavigator.setFrameworkHandlesBack(!cover && _pagesTakeBack));
    setState(() => _covered = cover);
  }

  /// Back on the lock page leaves the app. It never moves the pages under it.
  @override
  Future<bool> didPopRoute() async {
    if (!_covered) return false;
    await PhoneLock.goAway();
    return true;
  }

  @override
  Widget build(BuildContext context) => Stack(fit: StackFit.expand, children: [
        Offstage(
          offstage: _covered,
          child: TickerMode(
            enabled: !_covered,
            child: ExcludeFocus(
              excluding: _covered,
              child: NotificationListener<NavigationNotification>(
                onNotification: (notification) {
                  _pagesTakeBack = notification.canHandlePop;
                  return _covered;
                },
                child: widget.child,
              ),
            ),
          ),
        ),
        if (widget.lock.locked)
          _LockPage(
            icon: Icons.lock_outline,
            title: 'Thambi is locked',
            text: 'Use this phone\'s fingerprint, face or PIN.',
            button: 'Unlock',
            onPressed: widget.lock.unlock,
          )
        else if (widget.lock.wasTurnedOff)
          _LockPage(
            icon: Icons.lock_open_outlined,
            title: 'The app lock is off',
            text: 'This phone no longer has a screen lock, so Thambi has nothing to ask for. Set one in Android\'s settings, then turn the app lock on again in Thambi\'s settings.',
            button: 'Continue',
            onPressed: widget.lock.noticeRead,
          ),
      ]);
}

class _LockPage extends StatelessWidget {
  const _LockPage({required this.icon, required this.title, required this.text, required this.button, required this.onPressed});
  final IconData icon;
  final String title;
  final String text;
  final String button;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) => Material(
        color: context.colors.background,
        child: SafeArea(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.all(Space.xxl),
              child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                Icon(icon, size: 36, color: context.colors.textTertiary),
                const SizedBox(height: Space.lg),
                Text(title, style: context.text.titleLarge, textAlign: TextAlign.center),
                const SizedBox(height: Space.xs),
                Text(text, style: context.text.bodyMedium, textAlign: TextAlign.center),
                const SizedBox(height: Space.xl),
                FilledButton(onPressed: onPressed, child: Text(button)),
              ]),
            ),
          ),
        ),
      );
}
