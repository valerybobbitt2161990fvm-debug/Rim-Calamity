# Rim Calamity

An unofficial fan port of *Terraria*'s Calamity Mod into RimWorld — 13 pre-hardmode bosses with three difficulty tiers, Rogue stealth, Summoner & sentry systems, biomes, and exploration content.

[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3855609531) ｜ [Music Pack](https://steamcommunity.com/sharedfiles/filedetails/?id=3855613592) ｜ [中文](README.md)

- Game version: RimWorld 1.7 (Waylith)
- Mod version: 0.1 (full pre-hardmode)
- Required: [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077), Biotech

## Features

Version 0.1 covers the full **Pre-Hardmode** progression:

- **13 Pre-Hardmode Bosses**: King Slime, Desert Scourge, Eye of Cthulhu, Crabulon, Brain of Cthulhu, Eater of Worlds, Queen Bee, Hive Mind, The Perforators, Giant Clam, Skeletron, Slime God, and Wall of Flesh
- **Three Difficulty Modes**: Switch between **Normal / Revengeance / Death** (locked during boss fights), with both stat scaling and distinct boss AI patterns; Boss Relics drop only in Revengeance and Death
- **Classes & Gear**: Full **Summoner** (whips, minions, sentries) and **Rogue** (stealth buildup and stealth strikes) playstyles, along with pre-hardmode armor sets, accessories (4 accessory slots), weapons, and Draedon's Arsenal gear
- **World & Exploration**: Dedicated sub-maps and biomes including the Sulphurous Sea, Abyss, Sunken Sea, Dungeon, Corruption & Crimson Caverns, Glowing Mushroom biome, Underground Jungle & Temple, Sky Islands, Underworld, and Brimstone Crag, complete with native enemies, Pylons, events, and Lore items
- **Boss Music**: Provided separately via the [Music Pack](https://steamcommunity.com/sharedfiles/filedetails/?id=3855613592) (audio files are not included in this repository)

## Installation

### Steam Workshop (recommended)

1. Subscribe to [Rim Calamity](https://steamcommunity.com/sharedfiles/filedetails/?id=3855609531)
2. Subscribe to [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) and enable the Biotech DLC
3. For boss music, also subscribe to the [Music Pack](https://steamcommunity.com/sharedfiles/filedetails/?id=3855613592)

### Manual

Download this repository (or a Release archive) and extract it into RimWorld's `Mods` folder. Make sure `About/`, `1.7/`, and `LoadFolders.xml` are at the same level, then enable the mod. `Source/` is not loaded by the game and can be kept or removed.

## Building

Requires the .NET SDK (project targets `net10.0`), a RimWorld 1.7 install containing `Assembly-CSharp.dll`, `UnityStubs.dll`, and `Waylith.dll`, and Harmony's `0Harmony.dll`.

```bash
dotnet build Source/RimCalamity.Core/RimCalamity.Core.csproj -c Release \
  -p:GameDir="<RimWorld install dir>" \
  -p:HarmonyDir="<Harmony 1.7/Assemblies dir>"

dotnet build Source/RimCalamity.DesertWorm/RimCalamity.DesertWorm.csproj -c Release \
  -p:GameDir="<RimWorld install dir>" \
  -p:HarmonyDir="<Harmony 1.7/Assemblies dir>"
```

Then copy the output DLLs into `1.7/Assemblies/`:

- `Source/RimCalamity.Core/bin/Release/RimCalamity.Core.dll`
- `Source/RimCalamity.DesertWorm/bin/Release/RimCalamity.DesertWorm.dll`

The default paths in the `.csproj` files point to the author's machine; override them with `-p:`. Prebuilt DLLs matching the 0.1 release are included in `1.7/Assemblies/` so the repository is playable as-is after cloning.

## Repository Layout

```text
About/                         Mod metadata, icon, preview image
1.7/
  Assemblies/                  Prebuilt DLLs (matching the 0.1 release)
  Defs/                        XML content definitions
  Languages/                   Simplified Chinese / English text
  Patches/                     XML patches
  Shaders/                     GLSL shaders
  Sounds/                      UI sound effects
  Textures/                    Textures
Source/
  RimCalamity.Core/            RC Framework (Core assembly)
  RimCalamity.DesertWorm/      Content assembly (bosses, biomes, gear, etc.)
  AssetGen/                    Texture generation scripts
LoadFolders.xml                RimWorld 1.7 load rules
```

See [DISCLAIMER.md](DISCLAIMER.md) for the full AI-use and non-affiliation statement, and [CONTRIBUTING.md](CONTRIBUTING.md) for development guidelines.

## Disclaimer & Credits

- This is a **third-party, unofficial mod** made entirely by one person with AI assistance. It has no affiliation, partnership, authorization, or endorsement from the official Terraria or Calamity Mod teams or anyone associated with them.
- Almost all textures are AI-generated and about 50% of the code was written with AI assistance (Codex, Claude, Gemini). The author does not hide or apologize for this. See [DISCLAIMER.md](DISCLAIMER.md) for the full statement.
- Thanks to Re-Logic, the Calamity Mod team, Ludeon Studios, the Harmony author, and everyone who provided feedback and testing.

## License

Code and original content in this repository are licensed under [CC BY-NC-SA 4.0](LICENSE) (Attribution-NonCommercial-ShareAlike 4.0 International).

You may freely use, modify, and redistribute this work, including in other mods or derivative works, provided that you:

- give appropriate credit (cross / Rim Calamity),
- do not use the material for commercial purposes,
- distribute adaptations under the same CC BY-NC-SA 4.0 license.

Third-party intellectual property such as Terraria and the Calamity Mod, and the Music Pack tracks, are not covered — see [DISCLAIMER.md](DISCLAIMER.md).
