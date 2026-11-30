# Changelog

## Unreleased

## 0.2.0, 2026-11-30

### Added
- **Chest quick transfer (`Storage.ChestQuickInteract`):** Minecraft / Don't Starve style container shortcuts compatible with vanilla Shift+Left-Click and dragging — Right-click transfers 1 item (hold right-click to repeat continuously) and Ctrl+Right-click transfers half a stack, bidirectionally between player inventory and chests.
- **Bottom-left oxygen bar & status percentages (`HUD.StatusBarColors`):** hides the top radial oxygen HUD and renders a matching sky-blue-to-red oxygen bar above the bottom-left health bar, with compact percentage labels (`100%+XX%` with bonus) across all four status bars.
- **Survival penalty warning vignette (`HUD.LowOxygenAlert`):** pulses a soft amber screen-edge glow when hunger or thirst drops to or below 28% (before hitting the 15% penalty line), continuing until restored (low-oxygen red glow takes priority).
- **RML Chinese font fix (`HUD.RmlChineseFont`):** dynamically attaches Windows Microsoft YaHei fallback glyphs to RML's TextMeshPro UI and enables word-wrapping/auto-sizing on description panels so Chinese mod descriptions render without tofu squares (`□`) or clipping.

### Changed
- **Smarter inventory (`Inventory.SmartInventory`):** all newly picked-up items (including food, animal heads, and gear) now prioritize backpack slots before empty hotbar slots, while still topping up existing hotbar stacks.
- **Quick deposit (`Storage.QuickDeposit`):** allows depositing durable foods (watermelon, pineapple, cooked dishes) with remaining uses preserved, while keeping tools, weapons, wearable equipment, water bottles/cups, and batteries protected.
- **Craft from nearby chests (`Storage.CraftFromChests`):** fixed secondary crafting sub-menus (such as quick-crafting Bolts inside the Iron Spear recipe panel) to count and consume materials from nearby chests.
- **Durability calculation & HUD (`Inventory.Durability`, `HUD.DurabilityDisplay`, `HUD.ItemTooltips`):** fixed consumables (water bottles, food) incorrectly inheriting 2x/3x tool multipliers; unified real durability calculation for equipment and tools inside backpacks as well; moved slot durability numbers to a smaller calm off-white label in the bottom-left corner with `Hover` as the default mode; and updated item descriptions to show live `remaining/max` durability for hovered instances.
- **Status bar gradients (`HUD.StatusBarColors`):** switched to per-frame perceptual HSV color interpolation and smooth target-bar tinting so bars transition seamlessly during food/water recovery.
- **Low oxygen voice alerts (`HUD.LowOxygenAlert`):** removed beep prefixes from the 30% and 15% warnings (voice only), retaining the sharp triple-beep alert exclusively for the 5% critical tier and 2.5s loop.

## 0.1.10, 2026-11-29

### Fixed
- Simplified `modinfo.json` `name` (`Raft QoL Plus`) and `author` (`red-socket / DammnMing`) to fit cleanly on a single line in the RML Mod Manager list without wrapping or missing CJK glyph boxes (`□`).

## 0.1.9, 2026-11-29

### Added
- **5% critical oxygen tier & repeating alert (`HUD.LowOxygenAlert`):** added a 5% critical oxygen threshold with faster red edge pulsing (`3.2 Hz`), a sharp triple-beep + `"危险"` / `"Danger"` voice warning, and a repeating `2.5s` triple-beep alert until surfacing.
- **Bilingual voice switcher:** added `Voice language` (`Chinese` / `English`) in `HUD.LowOxygenAlert` settings (`语音语言：中文 / 英文`).

### Changed
- **Cold AI system voice & concise prompts:** replaced the warm radio voice lines with concise, synthesized cold AI system prompts (`30%` single beep + `"氧气低"` / `"O2 low"`, `15%` double beep + `"缺氧"` / `"O2 critical"`, `5%` triple beep + `"危险"` / `"Danger"`).

## 0.1.8, 2026-11-29

### Added
- **Durability remaining uses (`HUD.DurabilityDisplay`):** shows the real remaining uses in the slot corner (held item or low durability by default, optional always-on; 2x/3x tiers folded in; batteries as a percentage). The vanilla durability bar is untouched.
- **Low oxygen alert (`HUD.LowOxygenAlert`):** pulsing red screen edges below 30% oxygen (faster and stronger below 15%) plus two embedded Chinese voice warnings with a retro radio filter, with separate vignette/voice toggles and volume.

### Changed
- **Hunger & thirst bar colors:** continuous gradient (solid green above 75%, then green to yellow to orange to red down to 10%); the recovery preview bar is colored by its target level.

## 0.1.7, 2026-11-29

### Added
- **Hunger & thirst bar colors (`HUD.StatusBarColors`):** colors the hunger and thirst bars by remaining level (`>60%` green, `30–60%` yellow, `15–30%` orange, `<=15%` red) with highlighted bonus bars (gold / cyan), restoring original colors when disabled.

### Removed
- **Decoupled navigation features (`HUD.Compass`, `HUD.PlayerMarkers`):** removed the built-in compass/raft marker and teammate markers to make room for the upcoming standalone map & navigation mod.

## 0.1.6, 2026-11-29

### Changed
- **Rebranded fork identity:** renamed display title to `Raft QoL Plus (更好的体验)` and RML package output to `RaftQoLPlus-<version>.rmod`, preserving `red-socket` attribution and `raft-qol` config/slug compatibility while removing the upstream `updateUrl` to avoid accidental overwrites.
- **Categorized & collapsible settings menu (`Ui.SettingsTab`):** sorted modules by usage frequency (`Storage`, `Inventory`, `Crafting`, `Survival`, `Gathering`, `Raft`, `HUD`, `Dev`) and made every category header clickable to expand/collapse its rows (all collapsed by default, remembering state per session).

## 0.1.5, 2026-11-29

### Added
- **Host-to-client gameplay config sync (`Core.HostConfigSync`):** clients running Raft QoL automatically handshake with a modded host to sync gameplay & balance settings for the session (preserving local language, keybinds, HUD layout, and toast preferences, and restoring local values when leaving the world).

### Changed
- **Client nearby-chest support:** unlocked `QuickDeposit`, `CraftFromChests`, `BuildFromChests`, and `SmartInventory` chest refills for multiplayer clients by sending vanilla `Message_Storage_Close` snapshots to the host (`NearbyChests.Push`).

## 0.1.4, 2026-11-29

### Added
- **Slower hunger & thirst (`Survival.SurvivalDrain`):** added a shared drain tier setting (`Default` 1x / `Slower15x` 1.5x slower / `Slower2x` 2x slower) for hunger and thirst depletion (including bonus bars), off in Vanilla+ and set to 1.5x slower by default in Relaxed.

## 0.1.3, 2026-11-29

### Added
- **Equipment & tool durability (`Inventory.Durability`):** added separate 1x (`Default`), 2x (`Double`), and 3x (`Triple`) durability tiers for worn equipment and for tools/weapons/raft machine batteries (host setting applies to machines), using deterministic consumption scaling that preserves vanilla max durability and save compatibility.
- **Empty-swing durability fix:** prevented durability loss when reeling in an empty hook or digging with a shovel outside a treasure point while the feature is enabled.

## 0.1.2, 2026-11-29

### Added
- **Internationalization (i18n) and Simplified Chinese:** added built-in i18n support (`Auto`, `English`, `ZhCn`), following Raft's in-game language by default with a live language dropdown in the **QoL** tab and dynamic CJK font fallback.
- **Teammate markers (`HUD.PlayerMarkers`):** added local-only on-screen markers for remote teammates showing their name and distance, plus directional edge arrows when out of view, with settings for distance display, off-screen arrows, minimum hide distance, and font size.

### Changed
- **HUD & i18n performance:** cached CJK font checks in `Locale.EnsureCjkFont`, added dirty-checking in `HudText` to avoid redundant UGUI rebuilds, and pooled/cached `PlayerMarkers` labels with threshold-gated `RectTransform` updates for zero per-frame allocations when steady.

### Unreleased

## 0.2.0, 2026-11-30

### Added
- **Chest quick transfer (`Storage.ChestQuickInteract`):** Minecraft / Don't Starve style container shortcuts compatible with vanilla Shift+Left-Click and dragging — Right-click transfers 1 item (hold right-click to repeat continuously) and Ctrl+Right-click transfers half a stack, bidirectionally between player inventory and chests.
- **Bottom-left oxygen bar & status percentages (`HUD.StatusBarColors`):** hides the top radial oxygen HUD and renders a matching sky-blue-to-red oxygen bar above the bottom-left health bar, with compact percentage labels (`100%+XX%` with bonus) across all four status bars.
- **Survival penalty warning vignette (`HUD.LowOxygenAlert`):** pulses a soft amber screen-edge glow when hunger or thirst drops to or below 28% (before hitting the 15% penalty line), continuing until restored (low-oxygen red glow takes priority).
- **RML Chinese font fix (`HUD.RmlChineseFont`):** dynamically attaches Windows Microsoft YaHei fallback glyphs to RML's TextMeshPro UI and enables word-wrapping/auto-sizing on description panels so Chinese mod descriptions render without tofu squares (`□`) or clipping.

### Changed
- **Smarter inventory (`Inventory.SmartInventory`):** all newly picked-up items (including food, animal heads, and gear) now prioritize backpack slots before empty hotbar slots, while still topping up existing hotbar stacks.
- **Quick deposit (`Storage.QuickDeposit`):** allows depositing durable foods (watermelon, pineapple, cooked dishes) with remaining uses preserved, while keeping tools, weapons, wearable equipment, water bottles/cups, and batteries protected.
- **Craft from nearby chests (`Storage.CraftFromChests`):** fixed secondary crafting sub-menus (such as quick-crafting Bolts inside the Iron Spear recipe panel) to count and consume materials from nearby chests.
- **Durability calculation & HUD (`Inventory.Durability`, `HUD.DurabilityDisplay`, `HUD.ItemTooltips`):** fixed consumables (water bottles, food) incorrectly inheriting 2x/3x tool multipliers; unified real durability calculation for equipment and tools inside backpacks as well; moved slot durability numbers to a smaller calm off-white label in the bottom-left corner with `Hover` as the default mode; and updated item descriptions to show live `remaining/max` durability for hovered instances.
- **Status bar gradients (`HUD.StatusBarColors`):** switched to per-frame perceptual HSV color interpolation and smooth target-bar tinting so bars transition seamlessly during food/water recovery.
- **Low oxygen voice alerts (`HUD.LowOxygenAlert`):** removed beep prefixes from the 30% and 15% warnings (voice only), retaining the sharp triple-beep alert exclusively for the 5% critical tier and 2.5s loop.

## 0.1.10, 2026-11-29

### Fixed
- Simplified `modinfo.json` `name` (`Raft QoL Plus`) and `author` (`red-socket / DammnMing`) to fit cleanly on a single line in the RML Mod Manager list without wrapping or missing CJK glyph boxes (`□`).

## 0.1.9, 2026-11-29

### Added
- **5% critical oxygen tier & repeating alert (`HUD.LowOxygenAlert`):** added a 5% critical oxygen threshold with faster red edge pulsing (`3.2 Hz`), a sharp triple-beep + `"危险"` / `"Danger"` voice warning, and a repeating `2.5s` triple-beep alert until surfacing.
- **Bilingual voice switcher:** added `Voice language` (`Chinese` / `English`) in `HUD.LowOxygenAlert` settings (`语音语言：中文 / 英文`).

### Changed
- **Cold AI system voice & concise prompts:** replaced the warm radio voice lines with concise, synthesized cold AI system prompts (`30%` single beep + `"氧气低"` / `"O2 low"`, `15%` double beep + `"缺氧"` / `"O2 critical"`, `5%` triple beep + `"危险"` / `"Danger"`).

## 0.1.8, 2026-11-29

### Added
- **Durability remaining uses (`HUD.DurabilityDisplay`):** shows the real remaining uses in the slot corner (held item or low durability by default, optional always-on; 2x/3x tiers folded in; batteries as a percentage). The vanilla durability bar is untouched.
- **Low oxygen alert (`HUD.LowOxygenAlert`):** pulsing red screen edges below 30% oxygen (faster and stronger below 15%) plus two embedded Chinese voice warnings with a retro radio filter, with separate vignette/voice toggles and volume.

### Changed
- **Hunger & thirst bar colors:** continuous gradient (solid green above 75%, then green to yellow to orange to red down to 10%); the recovery preview bar is colored by its target level.

## 0.1.7, 2026-11-29

### Added
- **Hunger & thirst bar colors (`HUD.StatusBarColors`):** colors the hunger and thirst bars by remaining level (`>60%` green, `30–60%` yellow, `15–30%` orange, `<=15%` red) with highlighted bonus bars (gold / cyan), restoring original colors when disabled.

### Removed
- **Decoupled navigation features (`HUD.Compass`, `HUD.PlayerMarkers`):** removed the built-in compass/raft marker and teammate markers to make room for the upcoming standalone map & navigation mod.

## 0.1.6, 2026-11-29

### Changed
- **Rebranded fork identity:** renamed display title to `Raft QoL Plus (更好的体验)` and RML package output to `RaftQoLPlus-<version>.rmod`, preserving `red-socket` attribution and `raft-qol` config/slug compatibility while removing the upstream `updateUrl` to avoid accidental overwrites.
- **Categorized & collapsible settings menu (`Ui.SettingsTab`):** sorted modules by usage frequency (`Storage`, `Inventory`, `Crafting`, `Survival`, `Gathering`, `Raft`, `HUD`, `Dev`) and made every category header clickable to expand/collapse its rows (all collapsed by default, remembering state per session). from upstream
- **Inventory sort button:** the inventory gets the same sort button as chests. It stacks and orders the items in your inventory and backpack; the hotbar and equipment stay as they are. On by default (Vanilla+), mouse and keyboard only, like the chest button.

## 0.1.1, 2026-11-03

### Added
- **Raft Mod Loader:** the mod manager and update mods can check RaftModding for newer versions of Raft QoL.

### Changed
- The source now builds with C# 7.3, so the Raft Mod Loader version can ship it as `.cs` files. Features, settings and the config file are unchanged; the BepInEx version behaves the same as 0.1.0.

## 0.1.0 for Raft Mod Loader, 2026-11-03

### Added
- **Raft Mod Loader (RML) version:** `RaftQoL-<version>.rmod`, with the same features, settings and QoL tab as the BepInEx version. Settings are stored in `mods/ModData/raft-qol/raft-qol.cfg`. The `.rmod` contains the mod's source files, which RML compiles when it loads the mod. The mod can be unloaded and loaded again from RML's mod manager while the game runs; unloading removes its patches, the QoL tab, the HUD and its notifications.

## 0.1.0 (beta), 2026-11-03

First public build. Tested in single-player and when hosting, on Raft 1.1.01 (build 22312909) with BepInEx 5.4.23.6.

### Features
- **Craft from nearby chests:** crafting counts and uses items in closed chests within 20 m, after your inventory. (Host)
- **Build from nearby chests:** building, upgrading, repairing and reinforcing use items from nearby chests. (Host)
- **Quick deposit (G):** moves your items into nearby chests that already hold the same item. Tools, equipment and the hotbar stay with you. (Host)
- **Bulk craft:** Shift-click Craft makes 5, Ctrl-click makes as many as you can.
- **Hold to fill:** hold Interact on tanks, grills, smelters, purifiers and cooking pots to keep adding or collecting items. (Host)
- **Return containers:** bowls, plates and drinking glasses come back after eating and drinking.
- **Raft controls:** K turns all engines on or off, Shift+K reverses them, J raises or drops all anchors, L opens or closes all sails.
- **Steering wheel recenter:** a released wheel turns back to straight; U locks it. (Host)
- **Look-at info:** tank levels, battery charge, fuel, cooking time left and chest fill under the crosshair.
- **Item details:** food, water, durability and cooking results in item descriptions.
- **Compass and raft marker:** your heading, plus the distance and direction to the raft when you are away from it, and to the island your receiver is tuned to.
- **Relaxed preset only:** keep inventory on death, full refund when removing blocks, faster hook, stacking sails and stronger engines, smarter inventory (materials go to the backpack first, and the item in your hand refills when it runs out).

### Settings
- A **QoL** tab in Raft's Settings window (main menu and pause menu) with every feature, its settings and its keys.
- Presets: **Vanilla+** (default, convenience only), **Relaxed** (adds the balance changes), **Custom**.
- Settings are stored in `BepInEx/config/raft-qol.cfg`, and edits to that file apply while the game runs.
