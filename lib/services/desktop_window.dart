import 'dart:async';

import 'package:flutter/material.dart';
import 'package:window_manager/window_manager.dart';

import 'host_capabilities.dart';
import 'logging/logger.dart';

/// Configures the Windows window before the first Flutter frame.
///
/// MyCHU uses the native Windows caption and an opaque client area. The
/// in-app UI stays Flutter-drawn, so no WinUI 3 XAML is involved.
Future<void> initializeDesktopWindow() async {
  if (!HostCapabilities.isWindows) return;
  try {
    await windowManager.ensureInitialized();
    await windowManager.waitUntilReadyToShow(
      const WindowOptions(
        size: Size(1400, 900),
        minimumSize: Size(1024, 680),
        center: true,
        title: 'MyCHU',
        titleBarStyle: TitleBarStyle.normal,
        windowButtonVisibility: true,
        skipTaskbar: false,
      ),
      () async {
        await windowManager.show();
        await windowManager.focus();
      },
    );
  } catch (error, stackTrace) {
    AppLogger.error(
      error,
      stackTrace: stackTrace,
      context: '桌面窗口初始化失败 (${error.runtimeType})',
    );
  }
}
