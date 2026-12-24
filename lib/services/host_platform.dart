import 'package:flutter/foundation.dart' show defaultTargetPlatform, kIsWeb;

/// A normalized platform identity for shared host logic.
enum HostPlatform {
  android,
  windows,
  linux,
  web,
  other;

  /// The current runtime platform, normalized for host capabilities.
  static HostPlatform get current =>
      resolve(platformName: defaultTargetPlatform.name, isWeb: kIsWeb);

  bool get isAndroid => this == HostPlatform.android;

  bool get isDesktop =>
      this == HostPlatform.windows || this == HostPlatform.linux;

  bool get isWindows => this == HostPlatform.windows;

  bool get isLinux => this == HostPlatform.linux;

  /// Maps Flutter's platform name to the host identity.
  static HostPlatform resolve({
    required String platformName,
    required bool isWeb,
  }) {
    if (isWeb) return HostPlatform.web;
    switch (platformName.trim().toLowerCase()) {
      case 'android':
        return HostPlatform.android;
      case 'windows':
        return HostPlatform.windows;
      case 'linux':
        return HostPlatform.linux;
      case 'ios':
      case 'macos':
        // Mobile iOS support moved to a separate repository from 1.3.5. The
        // desktop host currently targets Windows (and Linux); other Apple
        // hosts intentionally stay unsupported so no mobile-only capability
        // treats them as a working platform.
        return HostPlatform.other;
      default:
        return HostPlatform.other;
    }
  }
}
