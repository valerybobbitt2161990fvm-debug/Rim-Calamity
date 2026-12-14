using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimCalamity
{
    public sealed class GenStep_SunkenSea : GenStep
    {
        public override int SeedPart => 20261106;

        public override void Generate(Map map, GenStepParams parms)
        {
            int seed = Rand.Int;
            var layout = new SunkenSeaLayout(map.Size.x, seed);
            var oreLayout = new SunkenSeaOreLayout(layout, unchecked(seed ^ 0x35A7B19D));
            TerrainDef[] terrains = {
                DefDatabase<TerrainDef>.GetNamed("RC_SeaRockFloor"),
                DefDatabase<TerrainDef>.GetNamed("RC_SeaBed"),
                DefDatabase<TerrainDef>.GetNamed("RC_SeaSand"),
                DefDatabase<TerrainDef>.GetNamed("RC_SeaPool"),
                DefDatabase<TerrainDef>.GetNamed("RC_SeaShallows")
            };
            ThingDef rock = DefDatabase<ThingDef>.GetNamed("RC_SeaRock");
            ThingDef prismBlock = DefDatabase<ThingDef>.GetNamed("RC_SeaPrismBlock");
            var ores = new ThingDef[SunkenSeaOreLayout.DefNames.Length];
            for (int i = 1; i < ores.Length; i++)
                ores[i] = DefDatabase<ThingDef>.GetNamed(SunkenSeaOreLayout.DefNames[i]);
            foreach (IntVec3 cell in map.AllCells)
            {
                byte type = layout.Cells[cell.x, cell.z];
                map.terrainGrid.SetTerrain(cell, terrains[type >= 5 ? 2 : type]);
                if (type == 0)
                {
                    byte ore = oreLayout.Cells[cell.x, cell.z];
                    GenSpawn.Spawn(ore == 0 ? rock : ores[ore], cell, map);
                }
                else if (type == 5) GenSpawn.Spawn(rock, cell, map);
                else if (type == 6) GenSpawn.Spawn(prismBlock, cell, map);
            }

            IntVec3 entry = new(layout.EntryX, 0, layout.EntryZ);
            MapGenerator.PlayerStartSpot = entry;
            ThingDef exitDef = DefDatabase<ThingDef>.GetNamed("RC_SunkenSeaExit");
            Thing exit = GenSpawn.Spawn(exitDef, entry, map);
            exit.SetFaction(Faction.OfPlayer);
            SunkenSeaLabGeneration.Generate(map, layout.Laboratory);
            ThingDef crystal = DefDatabase<ThingDef>.GetNamed("RC_SeaCrystalCluster");
            ThingDef[] corals = {
                DefDatabase<ThingDef>.GetNamed("RC_SeaCoral"),
                DefDatabase<ThingDef>.GetNamed("RC_SeaCoralBranch"),
                DefDatabase<ThingDef>.GetNamed("RC_SeaCoralFan")
            };
            var occupied = new List<IntVec3>();

            // Scatter around chamber edges, with clear routes and a reserved entrance apron.
            foreach (var room in layout.Rooms)
            {
                int placed = 0;
                for (int attempt = 0; attempt < 240 && placed < 26; attempt++)
                {
                    float angle = Rand.Range(0f, Mathf.PI * 2f);
                    float radius = Rand.Range(room.radius * 0.45f, room.radius * 0.96f);
                    IntVec3 cell = new(room.x + Mathf.RoundToInt(Mathf.Cos(angle) * radius), 0,
                        room.z + Mathf.RoundToInt(Mathf.Sin(angle) * radius));
                    if (!cell.InBounds(map) || cell.DistanceToSquared(entry) < 100 ||
                        layout.Cells[cell.x, cell.z] is 0 or 3 or 5 or 6 || layout.InsideMonument(cell.x, cell.z) ||
                        layout.Laboratory.Contains(cell.x, cell.z, 3) ||
                        !cell.Standable(map) || occupied.Exists(c => c.DistanceToSquared(cell) < 13)) continue;
                    // Crystals are pass-through mineables, so their art cannot seal a passage.
                    GenSpawn.Spawn(placed % 5 == 0 ? crystal : corals[(placed + room.x) % corals.Length], cell, map);
                    occupied.Add(cell);
                    placed++;
                }
            }
            // A welcoming crystal grove is always visible near the diving bell.
            GenSpawn.Spawn(crystal, entry + new IntVec3(-5, 0, 4), map);
            GenSpawn.Spawn(corals[0], entry + new IntVec3(5, 0, 3), map);
            GenSpawn.Spawn(corals[1], entry + new IntVec3(7, 0, 7), map);
            GenSpawn.Spawn(corals[2], entry + new IntVec3(-7, 0, 8), map);
        }

        public override void PostMapInitialized(Map map, GenStepParams parms)
        {
            map.fogGrid.ClearAllFog();
        }
    }
}
