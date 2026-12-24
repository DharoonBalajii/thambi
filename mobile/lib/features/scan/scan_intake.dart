// Something shared into Thambi that the student chose to scan into their library. The Ask page puts
// it here and the scan page takes it, once.
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/phone_parts.dart';

class ScanIntake {
  SharedItem? _waiting;

  void put(SharedItem item) => _waiting = item;

  SharedItem? handOver() {
    final item = _waiting;
    _waiting = null;
    return item;
  }
}

final scanIntakeProvider = Provider<ScanIntake>((ref) => ScanIntake());
