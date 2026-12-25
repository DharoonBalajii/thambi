// Thambi's design tokens, the same values as the Mac's DesignSystem.swift (DS.Colors).
// Amber (accent) means the student: their one primary action, their current choice.
// Cool blue means Thambi: what the AI found, its status. Green and red are for status only.
// No gradients, no all-caps labels, no card inside a card. Numbers use the monospaced face.
import 'package:flutter/material.dart';

class ThambiColors extends ThemeExtension<ThambiColors> {
  const ThambiColors({
    required this.background,
    required this.surface1,
    required this.surface2,
    required this.surface3,
    required this.border,
    required this.textPrimary,
    required this.textSecondary,
    required this.textTertiary,
    required this.accent,
    required this.accentText,
    required this.accentSubtle,
    required this.onAccent,
    required this.cool,
    required this.coolSubtle,
    required this.success,
    required this.successSubtle,
    required this.warning,
    required this.danger,
    required this.dangerSubtle,
  });

  final Color background, surface1, surface2, surface3, border;
  final Color textPrimary, textSecondary, textTertiary;
  final Color accent, accentText, accentSubtle, onAccent;
  final Color cool, coolSubtle;
  final Color success, successSubtle, warning, danger, dangerSubtle;

  static const light = ThambiColors(
    background: Color(0xFFFFFFFF),
    surface1: Color(0xFFF4F4F5),
    surface2: Color(0xFFEDEDEF),
    surface3: Color(0xFFE4E4E7),
    border: Color(0xFFE5E5E8),
    textPrimary: Color(0xFF1C1C1E),
    textSecondary: Color(0xFF48484D),
    textTertiary: Color(0xFF64646A),
    accent: Color(0xFFB45309),
    accentText: Color(0xFFA14A08),
    accentSubtle: Color(0xFFFCF0DC),
    onAccent: Color(0xFFFFFFFF),
    cool: Color(0xFF1B60C9),
    coolSubtle: Color(0xFFE7F0FD),
    success: Color(0xFF17713A),
    successSubtle: Color(0xFFE4F4E9),
    warning: Color(0xFF8F4A06),
    danger: Color(0xFFD12C2C),
    dangerSubtle: Color(0xFFFCE9E9),
  );

  static const dark = ThambiColors(
    background: Color(0xFF1B1B1E),
    surface1: Color(0xFF1F1F22),
    surface2: Color(0xFF28282C),
    surface3: Color(0xFF323237),
    border: Color(0xFF2C2C30),
    textPrimary: Color(0xFFF3F3F4),
    textSecondary: Color(0xFFBDBDC2),
    textTertiary: Color(0xFF9A9AA0),
    accent: Color(0xFFF5A524),
    accentText: Color(0xFFF5A524),
    accentSubtle: Color(0xFF33260F),
    onAccent: Color(0xFF1E1405),
    cool: Color(0xFF6AAEFF),
    coolSubtle: Color(0xFF15263D),
    success: Color(0xFF4FD483),
    successSubtle: Color(0xFF14281B),
    warning: Color(0xFFF5C04A),
    danger: Color(0xFFF47171),
    dangerSubtle: Color(0xFF341B1C),
  );

  @override
  ThambiColors copyWith() => this;

  @override
  ThambiColors lerp(ThemeExtension<ThambiColors>? other, double t) => t < 0.5 ? this : (other as ThambiColors? ?? this);
}

extension ThambiTheme on BuildContext {
  ThambiColors get colors => Theme.of(this).extension<ThambiColors>()!;
  TextTheme get text => Theme.of(this).textTheme;
  /// Android's "Remove animations" setting.
  bool get reduceMotion => MediaQuery.of(this).disableAnimations;
}

class Space {
  static const xs = 4.0, sm = 8.0, md = 12.0, lg = 16.0, xl = 20.0, xxl = 28.0;
}

class Radii {
  static const sm = 8.0, md = 12.0, lg = 16.0, sheet = 24.0;
}

/// Every animation in the app. Short, few, and none at all with "Remove animations" on.
class Motion {
  static const fast = Duration(milliseconds: 150);
  static const medium = Duration(milliseconds: 220);
  static const slow = Duration(milliseconds: 300);
  static const stagger = Duration(milliseconds: 45);
  static const ease = Curves.easeOutCubic;
  static Duration of(BuildContext context, Duration d) => context.reduceMotion ? Duration.zero : d;
}

/// What Thambi marks a photo with. A mark lands on any photo, so these are the same in light and
/// dark: the brighter of the computer's two sets (DesignSystem.swift, highlight...), which shows
/// better on a photo, over a near-black edge.
class MarkColors {
  static const yellow = Color(0xFFFFD60A), tick = Color(0xFF5BDD8E), cross = Color(0xFFFF9A91), edge = Color(0xFF1A1400);
}

const monoFamily = 'monospace';

ThemeData buildTheme(Brightness brightness) {
  final c = brightness == Brightness.dark ? ThambiColors.dark : ThambiColors.light;
  final scheme = ColorScheme(
    brightness: brightness,
    primary: c.accent,
    onPrimary: c.onAccent,
    secondary: c.cool,
    onSecondary: c.background,
    error: c.danger,
    onError: c.background,
    surface: c.background,
    onSurface: c.textPrimary,
    surfaceContainerLowest: c.background,
    surfaceContainerLow: c.surface1,
    surfaceContainer: c.surface1,
    surfaceContainerHigh: c.surface2,
    surfaceContainerHighest: c.surface3,
    onSurfaceVariant: c.textSecondary,
    outline: c.border,
    outlineVariant: c.border,
  );
  final base = ThemeData(colorScheme: scheme, useMaterial3: true, brightness: brightness);
  final text = base.textTheme.apply(bodyColor: c.textPrimary, displayColor: c.textPrimary).copyWith(
        headlineMedium: base.textTheme.headlineMedium?.copyWith(fontSize: 28, fontWeight: FontWeight.w600, letterSpacing: -0.4, color: c.textPrimary),
        titleLarge: base.textTheme.titleLarge?.copyWith(fontSize: 20, fontWeight: FontWeight.w600, color: c.textPrimary),
        titleMedium: base.textTheme.titleMedium?.copyWith(fontSize: 16, fontWeight: FontWeight.w600, color: c.textPrimary),
        bodyLarge: base.textTheme.bodyLarge?.copyWith(fontSize: 16, height: 1.5, color: c.textPrimary),
        bodyMedium: base.textTheme.bodyMedium?.copyWith(fontSize: 14, height: 1.4, color: c.textSecondary),
        labelMedium: base.textTheme.labelMedium?.copyWith(fontSize: 13, fontWeight: FontWeight.w500, color: c.textTertiary),
      );
  return base.copyWith(
    scaffoldBackgroundColor: c.background,
    textTheme: text,
    extensions: [c],
    splashFactory: InkSparkle.splashFactory,
    appBarTheme: AppBarTheme(backgroundColor: c.background, foregroundColor: c.textPrimary, elevation: 0, scrolledUnderElevation: 0, centerTitle: false, titleTextStyle: text.titleMedium),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        backgroundColor: c.accent,
        foregroundColor: c.onAccent,
        minimumSize: const Size.fromHeight(52),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(Radii.md)),
        textStyle: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600),
      ),
    ),
    textButtonTheme: TextButtonThemeData(style: TextButton.styleFrom(foregroundColor: c.textPrimary, textStyle: const TextStyle(fontSize: 15, fontWeight: FontWeight.w500))),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        foregroundColor: c.textPrimary,
        side: BorderSide(color: c.border),
        minimumSize: const Size.fromHeight(48),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(Radii.md)),
      ),
    ),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: c.surface1,
      border: OutlineInputBorder(borderRadius: BorderRadius.circular(Radii.md), borderSide: BorderSide.none),
      focusedBorder: OutlineInputBorder(borderRadius: BorderRadius.circular(Radii.md), borderSide: BorderSide(color: c.accent, width: 1.5)),
      contentPadding: const EdgeInsets.symmetric(horizontal: Space.lg, vertical: 14),
    ),
    bottomSheetTheme: BottomSheetThemeData(
      backgroundColor: c.background,
      showDragHandle: true,
      dragHandleColor: c.surface3,
      shape: const RoundedRectangleBorder(borderRadius: BorderRadius.vertical(top: Radius.circular(Radii.sheet))),
    ),
    navigationBarTheme: NavigationBarThemeData(
      backgroundColor: c.background,
      indicatorColor: c.accentSubtle,
      elevation: 0,
      height: 68,
      labelTextStyle: WidgetStateProperty.resolveWith((s) => TextStyle(fontSize: 12, fontWeight: s.contains(WidgetState.selected) ? FontWeight.w600 : FontWeight.w500, color: s.contains(WidgetState.selected) ? c.textPrimary : c.textTertiary)),
      iconTheme: WidgetStateProperty.resolveWith((s) => IconThemeData(color: s.contains(WidgetState.selected) ? c.accentText : c.textTertiary)),
    ),
    dividerTheme: DividerThemeData(color: c.border, thickness: 1, space: 1),
    snackBarTheme: SnackBarThemeData(behavior: SnackBarBehavior.floating, backgroundColor: c.textPrimary, contentTextStyle: TextStyle(color: c.background), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(Radii.md))),
    pageTransitionsTheme: const PageTransitionsTheme(builders: {TargetPlatform.android: PredictiveBackPageTransitionsBuilder()}),
  );
}
