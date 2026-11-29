# Changelog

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
