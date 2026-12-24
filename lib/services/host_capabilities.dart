import 'platform_compatibility_service.dart';
import 'host_platform.dart';

/// Host capabilities that differ between the Android app and desktop builds.
///
/// The Flutter UI is shared. Capabilities that depend on Android-only plugins
/// (Mapbox, BLE, camera scanning, MediaStore, notifications) stay behind these
/// checks so desktop builds never call a missing native implementation.
class HostCapabilities {
  HostCapabilities._();

  static HostPlatform get platform => PlatformCompatibilityService.hostPlatform;

  static bool get isDesktop => platform.isDesktop;

  static bool get isWindows => platform.isWindows;

  static bool get isLinux => platform.isLinux;

  /// Inline WebViews are backed by WebView2 on Windows. Linux currently has no
  /// flutter_inappwebview implementation and uses link-out fallbacks instead.
  static bool get supportsEmbeddedWebView =>
      platform.isAndroid || platform.isWindows;

  /// The campus map renderer is the Android-only Mapbox plugin.
  static bool get supportsCampusMap => platform.isAndroid;

  /// Camera QR scanning uses mobile_scanner, which has no desktop support.
  static bool get supportsCameraScanning => platform.isAndroid;

  /// BLE/classic-SPP socket control uses Android Bluetooth plugins/channels.
  static bool get supportsBluetooth => platform.isAndroid;

  /// Native classroom replay uses video_player, available on Android only in
  /// this app.
  static bool get supportsNativeClassroomPlayback => platform.isAndroid;

  static bool get supportsSystemReminders => platform.isAndroid;

  /// Android-only update/install + desktop-widget integrations.
  static bool get supportsAndroidHostIntegration => platform.isAndroid;
}
