# Bliss

SPT Rage "mod" consisting of some helpful tools that could potentially aid in some mod creation, cheat features, general features, features to aid players, and non-cheat visual QOL features.

> **Single-player only.** Bliss runs only on SPT. It refuses to load without SPT, and it switches itself off if Fika (co-op) is installed. It is built for SPT's game version and cannot run on live Escape from Tarkov. The code is also explicitly made for zero anticheat SPT. Trying to adapt it for the live game will get you banned.

## Requirements

- SPT 4.1.6 (EFT 0.16.9)
- BepInEx 5, which comes with SPT

## Install

1. Download the latest release zip.
2. Extract it into your SPT folder, so you end up with `BepInEx/plugins/Bliss/Bliss.dll` and `BepInEx/plugins/Bliss/bliss.bundle`.
3. Start SPT and press **Insert** to open the menu.

To uninstall, delete the `BepInEx/plugins/Bliss` folder.

## Features (Mentions a majority of the features, there are much more.)

| Section | What's in it |
|---|---|
| **Aim** | Aimbot with multi-part targeting (face, arms, legs, chest sides) and least armor, silent aim, FOV, smoothing, body aim, visibility checks, target lock, lead and bullet drop |
| **Rage** | Silent aim, auto shoot, lethal shot, min damage override, multipoint, auto-wall, anti-aim |
| **Visuals** | Player ESP (names, health, weapons, boxes, skeletons), chams, bullet tracers with an optional limit |
| **World** | Time and weather control, sky, cloud, light and fog colors, sky glow, ground mist, aurora, shooting stars, stars over clouds, moon and sun ray controls, lightning storms, seasons, particles (fireflies, dust, ash, embers, snow, leaves, petals, sparkles), screen filter with bloom, vignette and grain, door and switch tools, exfil markers |
| **Camera** | Third person, free camera, zoom, camera and viewmodel FOV, thermal and night vision, fullbright, no head bob, aspect ratio |
| **Combat** | Hit markers, hit sound, damage numbers, kill feed |
| **General** | Custom crosshair, disable the AFK timer |
| **HUD** | Radar, ammo info, active feature list, watermark |
| **Loot** | Loot ESP with prices, quest items, faster looting, inventory tools |
| **Movement** | Speed hack, high jump, infinite stamina, no weight, no inertia, no fall damage, silent steps, run and gun, bunnyhop with air control, extended lean |
| **Player** | God mode, perfect physical state, no aim punch, infinite item uses, gear repair |
| **Weapon** | No spread, no recoil, no sway, no malfunctions, fast aim, infinite ammo, instant hit, no drop off |
| **Grenade** | Throw trajectory and blast radius preview, fragment paths with ricochets |
| **Quests** | Quest zones and items |
| **Fun** | Spawn items, request an airdrop, bullet time, big heads, ragdoll launch, kill effects, custom character models |

Everything can be bound to a key, and the menu has a search box.

## Profiles

Settings are saved as profiles in `BepInEx/config/Bliss/profiles/`. You can create, rename and switch profiles from the **Configuration** section, give each one a switch key, and choose which sections stay the same when you switch. A profile only needs the sections it changes: anything it leaves out goes back to its default.

**Panic key:** set one under Configuration to switch Bliss off at once: every visual change and every combat feature, until you press it again.

## Custom models

The **Custom model** option under Fun swaps your character for a model of your own. Bliss doesn't come with any models.

- Put `.glb` or `.gltf` files in `BepInEx/plugins/Bliss/models` (subfolders are fine), then press **Rescan models**.
- The model needs a humanoid skeleton with a hips bone. Common bone names work (Mixamo, VRChat, Unity humanoid), and models rigged with Tarkov's own bone names bind straight to the game's bones. Size and facing don't matter.
- Textures can be PNG or JPG: base color, normal, emissive and alpha are used.
- Not supported: FBX or .blend files, Draco or meshopt mesh compression, KTX2, WebP or AVIF textures. Export again without compression if a model is refused.
- Morph targets, animations and vertex colors are ignored.

## Building from source

1. Copy the game, Unity, BepInEx and SPT assemblies into a `libs/` folder at the repo root. They come from your SPT install: `EscapeFromTarkov_Data/Managed`, `BepInEx/core` and `BepInEx/plugins/spt`. They are not included here.
2. Build the plugin:
   ```
   dotnet build src/Bliss.Plugin -c Release
   ```
   To have the build copy Bliss into your game, pass `-p:SptDir=C:\Path\To\SPT`, or set the `SPT_DIR` environment variable.
3. The shaders, fonts and images live in `bliss.bundle`, built with **Unity 2022.3.43f1** from `unity/BlissAssets`:
   ```
   Unity.exe -batchmode -quit -nographics -projectPath unity/BlissAssets -executeMethod BuildBliss.Build
   ```
   The bundle is written to `unity/build/bliss.bundle` and copied with the plugin on deploy.

## Troubleshooting

- **Bliss doesn't open:** check `BepInEx/LogOutput.log` for lines starting with `Bliss`. It explains why Bliss stayed off (SPT missing, Fika installed).
- **A section says "unavailable":** something the feature uses wasn't found in your game version. The log has the details.
- **Frame drops in big fights with bullet tracers on:** turn on **Limit tracers** under Visuals.
- **Performance or a feature acting up:** turn on **Diagnostics log** under Configuration. It logs what Bliss costs per frame and what it set up.
- **Picture upside down with sky or filter effects on:** change **Flip screen effects** under Configuration from Auto to Always or Never.

## License

MIT, see [LICENSE](LICENSE). Bundled fonts keep their own licences, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Bliss is not affiliated with Battlestate Games or the SPT team.
