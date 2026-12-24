import "dart:async";

import "package:flutter/material.dart";

import "../../services/host_capabilities.dart";
import "../campus_places/campus_places.dart";
import "layers/layers.dart";
import "mapbox/mapbox_campus_map_page.dart";

export "campus_map_models.dart";
export "layers/layers.dart";
export "../campus_places/campus_places.dart"
    show UnifiedPlaceRequest, PlaceResolutionResult, PlaceCandidate;

/// Shared campus-map capability facade (SDK independent).
///
/// Business modules only depend on MyCHU place-domain types and the generic map
/// layer types. The concrete renderer is currently the official Mapbox Maps SDK
/// for Flutter; no business module receives a Mapbox controller.
class CampusMapCapability {
  /// The map renderer is the Android-only Mapbox SDK. Desktop rows still show
  /// the navigation structure, so `createPage`/`openRequest` return a clear
  /// unsupported page instead of handing a broken engine to the UI.
  bool get isSupported => HostCapabilities.supportsCampusMap;

  Widget createPage({
    Key? key,
    bool asRootTab = false,
    UnifiedPlaceRequest? destination,
    MapLayerFocusRequest? layerFocus,
    MapLayerRegistry? layerRegistry,
    MapLayerManager? layerManager,
  }) {
    if (!isSupported) {
      return UnsupportedCampusMapPage(key: key, asRootTab: asRootTab);
    }
    return MapboxCampusMapPage(
      key: key,
      asRootTab: asRootTab,
      destination: destination,
      layerFocus: layerFocus,
      layerRegistry: layerRegistry,
      layerManager: layerManager,
    );
  }

  Future<void> openRequest(BuildContext context, UnifiedPlaceRequest request) {
    if (!isSupported) return openUnsupportedPage(context);
    return Navigator.of(context).push(
      MaterialPageRoute<void>(
        builder: (_) => MapboxCampusMapPage(destination: request),
      ),
    );
  }

  Future<void> openUnsupportedPage(BuildContext context) {
    return Navigator.of(context).push(
      MaterialPageRoute<void>(
        builder: (_) => const UnsupportedCampusMapPage(),
      ),
    );
  }

  /// 打开校园地图并显示业务图层，可选定位/选中某个要素。
  ///
  /// 与用户长期保存的图层可见性偏好互不影响：这里只是本次导航的临时请求。
  /// 可同步判定的失败（图层未注册、目标校区不适用）直接返回结果，不打开地图。
  Future<MapLayerOpenResult> openLayerFocus(
    BuildContext context,
    MapLayerFocusRequest request, {
    MapLayerRegistry? layerRegistry,
    MapLayerManager? layerManager,
  }) async {
    final registry = layerRegistry ?? MapLayerRegistry.shared;
    final definition = registry.byId(request.layerId);
    if (definition == null) return MapLayerOpenResult.unknownLayer;
    final campusId = request.campusId;
    if (campusId != null && !definition.supportsCampus(campusId)) {
      return MapLayerOpenResult.unsupportedCampus;
    }
    if (!isSupported) {
      if (!context.mounted) return MapLayerOpenResult.openFailed;
      await openUnsupportedPage(context);
      return MapLayerOpenResult.openFailed;
    }
    if (!context.mounted) return MapLayerOpenResult.openFailed;
    unawaited(
      Navigator.of(context).push(
        MaterialPageRoute<void>(
          builder:
              (_) => MapboxCampusMapPage(
                layerFocus: request,
                layerRegistry: registry,
                layerManager: layerManager,
              ),
        ),
      ),
    );
    return MapLayerOpenResult.opened;
  }
}

final campusMapCapability = CampusMapCapability();

/// Shown instead of the native renderer on hosts that do not support it.
class UnsupportedCampusMapPage extends StatelessWidget {
  final bool asRootTab;

  const UnsupportedCampusMapPage({super.key, this.asRootTab = false});

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Scaffold(
      appBar: asRootTab ? null : AppBar(title: const Text('校园地图')),
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 420),
          child: Padding(
            padding: const EdgeInsets.all(32),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(Icons.map_outlined, size: 64, color: colors.primary),
                const SizedBox(height: 20),
                Text(
                  '当前平台暂不支持校园地图',
                  style: Theme.of(context).textTheme.headlineSmall,
                  textAlign: TextAlign.center,
                ),
                const SizedBox(height: 12),
                Text(
                  '地图依赖 Android 端的 Mapbox 渲染组件。教务、课表等其它功能不受影响。',
                  style: Theme.of(context).textTheme.bodyMedium?.copyWith(
                    color: colors.onSurfaceVariant,
                  ),
                  textAlign: TextAlign.center,
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
