# Changelog

## 0.2.0, 2026-11-30

### Added
- Redesigned the sea chart into a full-screen **Don't Starve: Shipwrecked** inspired dark-parchment canvas with a 2,200 m active sea radar boundary, dashed raft wake trail, compass rose, dynamic scale bar, and cursor-anchored smooth zooming.
- Made all map icons interactive `MapEntity` objects with hover spring-scaling, floating tooltips, bottom-left detail/action cards, universal 3D tracking, and drag-and-drop marker repositioning with automatic snap-anchoring to Story Islands, Regular Islands, and the Raft.
- Added distinct hand-drawn woodcut-ink icons for all 5 regular island types (`island_small`, `island_big`, `island_pilot`, `island_boat`, `island_raft`).

### Fixed
- Fixed the inverted `WorldShiftManager` sign bug (`accumulatedShift += delta`) and persisted/synced world shift offsets so markers and explored sea never drift after world recentering or reloads.
- Automatically prunes expired fog cells and unloaded regular island / out-of-range sea pins beyond the active sea radius while keeping Story Island & Raft anchored pins permanently aligned.

## 0.1.7, 2026-11-30

### Changed
- Condensed `modinfo.json` description for crisp, unclipped display in the RML Mod Manager UI.

## 0.1.6, 2026-11-29

### Fixed
- Simplified `modinfo.json` display name to `Raft Atlas` so the RML Mod Manager row renders cleanly on a single line without missing CJK glyph boxes (`□`).

## 0.1.5, 2026-11-29

### Changed
- Redesigned the top compass HUD into a compact, unobtrusive pale-yellow parchment strip (`360x52`, vertical & horizontal gradient fade) showing only the current heading and ~5 ticks on each side in 75% translucent white.
- Lowered both HUD canvases to `sortingOrder = -10` so they stay beneath vanilla HUD elements (including the diving oxygen bar).
- Restricted 3D world badges (teammates and tracked waypoints) to front-facing FOV only instead of clamping off-screen edges.

### Performance
- Split top compass strip and 3D world badges into separate canvases, removed `RectMask2D`, added yaw dirty-checking, replaced heavy `Outline` with `Shadow`, and relaxed island chunk scanning to every 1.5 seconds.

## 0.1.4, 2026-11-29

### Performance
- Pooled `ActiveIsland` and `RemoteTeammate` objects in `WorldTracker` and cached `Camera.main` to eliminate per-frame GC allocations.
- Added dirty checks and integer-distance string caching in `CompassBarHud` so static HUD frames skip Canvas rebuilds and text allocations.
- Offloaded periodic world-save JSON serialization and file writes to a background thread in `SaveStore` (30s interval) while keeping synchronous flush on world unload.
- Made embedded UI textures non-readable after GPU upload (except `parchment_tex` used for fog sampling) to halve texture memory footprint.
- Reused map node click listeners without per-frame closures, added dirty checks, throttled fog redraws during dragging, and cut fog hash lookups by skipping interior neighbor checks.

## 0.1.3, 2026-11-29

### Changed
- Narrowed the top compass bar vertically and stretched it horizontally (`580x82`) for a sleeker HUD profile without blocking view.
- Moved the map close button (`✕`) outside the top-right corner of the wooden frame as a standalone framed button and fixed click handling so it closes reliably.
- Removed the on-screen "Center" button and bottom hint footer; tightened map panel bottom padding.
- Added `Space` key to re-center the map on the player and `Tab` key to close the map directly (suppressing the vanilla inventory menu).

## 0.1.0, 2026-11-29

### Added
- Initial release of **Raft Atlas (航海图志)**.
- 2D nautical fog-of-war exploration map (`M` to toggle, drag/zoom/center, per-world persistence with `WorldShiftManager` compensation).
- Dynamic active islands plus persistent spoiler-free story islands (dark silhouette `?` until unlocked, clickable info cards).
- Top rolling PUBG/Palworld-style compass bar and pooled 3D world-space waypoint & teammate badges.
- Right-click custom named waypoints with icon picker, HUD toggle, and multiplayer host/client sync (`30201`).
- Reserved `IMapDataSource` interface for future optional minimap extensions.
