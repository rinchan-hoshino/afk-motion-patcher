# AFK Motion Patcher

**AFK Motion Patcher** is a non-destructive [NDMF](https://ndmf.nadena.dev/) editor tool for porting another VRChat avatar's AFK pose (`Intro → Loop → Outro`) onto your avatar — while keeping your existing Action layers (GoGoLoco, dances, sitting poses, and emotes) intact.

## Installation

1. **[Add the VPM repository to VCC / ALCOM](vcc://vpm/addRepo?url=https%3A%2F%2Fvpm.k-neco.com%2Findex.json)** (or add `https://vpm.k-neco.com/index.json` manually under **Settings → Packages → Add Repository**).
2. Open **Manage Project** on your avatar project and add **AFK Motion Patcher**.

You can also import `AFK-Motion-Patcher-2.0.1.unitypackage` directly from [BOOTH](https://the-cattail.booth.pm/items/8783972) or [GitHub Releases](https://github.com/rinchan-hoshino/afk-motion-patcher/releases).

## What It Solves

- **Keeps GoGoLoco & custom Action layers working**: Replaces only the old AFK branch on your avatar's Action controller while leaving GoGoLoco, dances, and poses untouched (an optional full Action replacement mode is also included).
- **One-click ear, tail & expression matching**: Automatically pairs matching ear/tail bone chains and sleep BlendShapes between the source and target avatars, and calculates initial rest-pose angle differences so ears and tails don't twist out of shape.
- **Sleeve clearance & pose sliders**: Fine-tune ear/tail **Pitch / Yaw / Roll (`-90° ~ +90°`)**, expression strength, leg tuck, and **hand-to-cheek clearance** so wide or puffy sleeves don't clip through your avatar's face while sleeping.
- **Live side-by-side preview**: Scrub or play `Intro`, `Loop`, and `Outro` with synchronized **Source** and **Result** cameras right inside Unity. Slider tweaks update on the same frame.
- **Clean wakeup & PhysBone handling**: Automatically resets sleep expressions when exiting AFK (preventing stuck half-closed eyes on Write Defaults OFF setups), strips unmatched `AnimationEvent` calls safely, and enables `Is Animated` on affected PhysBone chains during build.
- **Non-destructive build**: Runs only during NDMF avatar build — your original avatar prefabs, animation clips, and controllers are never modified, and no runtime scripts or extra synced parameters are added.

## Quick Usage

1. Add **THE_cattail / AFK Motion Patch** to any GameObject inside your target avatar.
2. Assign the **Source Avatar** prefab and leave Action merge set to **Preserve Existing Action**.
3. Click **Auto-Match Hierarchy & BlendShapes** and **Match Rest-Pose Delta**.
4. Click **Open Preview** to check `Intro → Loop → Outro`, adjust any ear/tail, sleeve clearance, or expression sliders if needed, and upload your avatar as usual.

Pre-tuned preset packages (such as **Chocolat AFK Adapters**) can also configure all sliders for supported avatars in one click.

## Requirements

- **Unity** `2022.3`
- **VRChat Avatars SDK 3** (`>= 3.7.0 < 3.11.0`)
- **NDMF** (`>= 1.11.0`)

## Scope & License

This repository contains only the generic AFK Motion Patcher editor tool (`MIT` — see [LICENSE](LICENSE)). No third-party avatars, meshes, textures, or animation clips are included; only use avatars and animations you own the rights to use.
