# Changelog

## 0.1.0, 2026-11-29

### Added
- Initial release of **Raft Atlas (航海图志)**.
- 2D nautical fog-of-war exploration map (`M` to toggle, drag/zoom/center, per-world persistence with `WorldShiftManager` compensation).
- Dynamic active islands plus persistent spoiler-free story islands (dark silhouette `?` until unlocked, clickable info cards).
- Top rolling PUBG/Palworld-style compass bar and pooled 3D world-space waypoint & teammate badges.
- Right-click custom named waypoints with icon picker, HUD toggle, and multiplayer host/client sync (`30201`).
- Reserved `IMapDataSource` interface for future optional minimap extensions.
