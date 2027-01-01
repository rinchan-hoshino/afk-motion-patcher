# Changelog

All notable changes to **AFK Motion Patcher** are documented in this file.

## [2.0.3] - 2026-11-28

### Changed
- **Explicit, Zero-Touch-by-Default Eye Tracking & FX Layer Controls**:
  - Added `lockEyesDuringAfk` (`bool`, default `false`) on `AfkMotionPatch`. By default, the plugin leaves `PreExitStates` eye-tracking controls and target FX eye-tracking restore transitions untouched. When explicitly enabled (for closed-eye sleep motions), it locks active AFK Action states to `trackingEyes = Animation` and guards target FX `trackingEyes = Tracking` incoming transitions with `AFK == false`.
  - Added `mutedFxLayersDuringAfk` (`List<string>`, default empty) on `AfkMotionPatch` and removed fuzzy `"AFK"` layer-name matching. By default, no target FX layer is modified; when layer names are explicitly specified, only exact `Ordinal` matches have their `AFK == true` entry transitions stripped.
  - Added Inspector controls in **1. Source & Action Merge** with an automatic target FX layer picker dropdown, manual entry/editing, and full 5-language localization.
  - Enforces the single active component contract during NDMF build: disabled components are ignored, and multiple active `AfkMotionPatch` components on the same avatar report an error and leave target Action/FX controllers untouched.

## [2.0.2] - 2026-11-28

### Fixed
- **AFK Eye-Tracking & Blink Clipping Prevention (Action + FX)**:
  - Automatically ensures all active AFK Action states (`Prepare AFK`, `AFK_Intro`, `AFK`, `AFK_Outro`) lock `VRCAnimatorTrackingControl.trackingEyes = Animation` while leaving exit restore states (`Restore Tracking AFK`) intact.
  - Automatically inspects the target avatar's `FX` controller during NDMF build: adds the `AFK` (`Bool`) parameter if missing and injects `AFK == false` onto incoming transitions (including `AnyState` transitions) targeting any FX state that resets `trackingEyes` to `Tracking` (such as `Blink Control -> BlinkPlay` / `Blink` on avatars like Lime, Chiffon, and Salt), eliminating EyeLook blink clipping during AFK.
  - Automatically strips `AFK == true` entry transitions on conflicting native FX `AFK` layers (e.g. Salt's built-in fish-cushion FX AFK layer) while preserving beneficial AFK-pausing FX layers (such as tail sway stop or blink lock).

## [2.0.1] - 2026-11-20

### Added
- **Build-Time Humanoid Contact & Pose Tuning (`HumanoidPoseAdjustment`)**: Contact-weighted (`w = 0` while standing, `w = 1` near head) 2-bone analytic arm IK baking and leg/knee posture adjustment written directly into standard Humanoid muscle curves with zero runtime overhead, exposed in the Inspector with 5-language UI and live preview sync.
- **Root Quaternion Continuity & Hemisphere Normalization**: Automatically repairs opposite-hemisphere `RootQ` discontinuities (`Dot(prev, curr) < 0`) and normalizes single-hemisphere clips to `w >= 0` while preserving genuine continuous rotations and all `AnimationClipSettings`.
- **Clean Exit BlendShape Restoration**: Automatically injects rest-pose reset curves on exit/neutral AFK clips (such as `BlendOut AFK` / `Restore Tracking AFK`) so exiting AFK never leaves residual closed-eye or expression BlendShapes.

### Fixed
- **Preview SkinnedMeshRenderer Refresh**: Enabled `forceMatrixRecalculationPerRender` and `updateWhenOffscreen` on `AfkMotionPreviewWindow` preview instances to guarantee reliable multi-frame EditMode skinning updates.

## [2.0.0] - 2026-11-20

### Added
- **Non-Destructive Action Merge (`PreserveExistingAction`)**: Preserves existing Action layers and parameters (dances, poses, and custom Action gimmicks) by surgically stripping only old `AFK == true` triggers before appending the retargeted AFK layer. Includes optional `ReplaceEntireAction` mode.
- **Smart Auto-Match (`Auto-Match Hierarchy & BlendShapes`)**: Automatically matches isomorphic non-humanoid bone chains (`Tail.001..007 ↔ Tail_1..7`, `Ear_L/R`) and similar BlendShapes between source and target avatars.
- **Rest-Pose Delta & Intuitive Angle Sliders**: One-click `Match Rest-Pose Delta` plus live **Pitch / Yaw / Roll (-90° ~ +90°)** sliders for target bones and **Strength** sliders for expression BlendShapes.
- **Same-Frame Live Preview Sync**: Dragging any pose or BlendShape slider in the Inspector immediately updates the open **Source / Result** Preview window.
- **Safe AnimationEvent Handling**: Automatically strips `AnimationEvent` entries from source AFK clips by default with an Inspector toggle and status notice.
- **Streamlined Three-Section Inspector**: Organized into *1. Source & Action Merge*, *2. Auto-Match & Pose Tuning*, and *3. Advanced Rules* (collapsed by default).
- **Five-Language Native Localization**: Complete UI translations for `en-US`, `ja-JP`, `zh-Hans`, `zh-Hant`, and `ko-KR`.
- **EditMode Test Suite**: Automated NUnit coverage for non-destructive Action layer merging, hierarchy & BlendShape auto-matching, rest-pose delta & bone rotation offsets, and AnimationEvent stripping.
