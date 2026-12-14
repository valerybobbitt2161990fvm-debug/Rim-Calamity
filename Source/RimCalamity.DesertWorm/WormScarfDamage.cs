using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class WormScarfDamage
    {
        private const int PatchErrorKey = 38110859;
        private const float DamageMultiplier = .83f;

        static WormScarfDamage()
        {
            try
            {
                var target = AccessTools.DeclaredMethod(typeof(DamageWorker_AddInjury), "ApplyDamageToPart",
                    new[] { typeof(DamageInfo), typeof(Pawn), typeof(DamageWorker.DamageResult) });
                if (target == null) throw new MissingMethodException("DamageWorker_AddInjury.ApplyDamageToPart");
                new Harmony("cross.rimcalamity.wormscarf").Patch(target,
                    transpiler: new HarmonyMethod(typeof(WormScarfDamage), nameof(ScalePostArmorDamage)));
            }
            catch (Exception error)
            {
                Log.ErrorOnce("[Rim Calamity] Worm Scarf could not install post-armor damage reduction: " +
                    error.GetBaseException().Message, PatchErrorKey);
            }
        }

        private static IEnumerable<CodeInstruction> ScalePostArmorDamage(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            var deflected = AccessTools.Field(typeof(DamageWorker.DamageResult), nameof(DamageWorker.DamageResult.deflected));
            int gate = -1;
            for (int i = 0; i + 3 < codes.Count; i++)
            {
                if (!codes[i].IsLdloc() || codes[i + 1].opcode != OpCodes.Ldc_R4 ||
                    codes[i + 1].operand is not float zero || zero != 0f ||
                    (codes[i + 2].opcode != OpCodes.Bgt_Un && codes[i + 2].opcode != OpCodes.Bgt_Un_S)) continue;

                // The zero-damage branch sets DamageResult.deflected and returns.
                // Find the shared damage gate without assuming which mod supplied the damage stat above it.
                bool isDeflection = false;
                for (int j = i + 3; j < Math.Min(i + 22, codes.Count); j++)
                {
                    if (codes[j].opcode == OpCodes.Ret) break;
                    if (codes[j].opcode != OpCodes.Stfld || !Equals(codes[j].operand, deflected)) continue;
                    isDeflection = true;
                    break;
                }
                if (!isDeflection) continue;
                if (gate != -1)
                {
                    gate = -1;
                    break;
                }
                gate = i;
            }
            if (gate < 0)
            {
                Log.ErrorOnce("[Rim Calamity] Worm Scarf: the expected post-armor damage check was not found exactly once. " +
                    "Damage reduction was skipped for this game or mod version.", PatchErrorKey);
                return codes;
            }

            // Keep branches targeting the existing load. Save one copy of the scaled damage for
            // injury propagation and leave the other on the stack for the native positive check.
            codes.InsertRange(gate + 1, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(WormScarfDamage), nameof(ReduceDamage))),
                new CodeInstruction(OpCodes.Dup),
                CodeInstruction.StoreLocal(codes[gate].LocalIndex())
            });
            return codes;
        }

        internal static float ReduceDamage(float amount, Pawn pawn)
        {
            if (!(amount > 0f) || pawn?.apparel == null) return amount;
            var worn = pawn.apparel.WornApparel;
            for (int i = 0; i < worn.Count; i++)
            {
                Apparel item = worn[i];
                if (!item.Destroyed && item.def?.defName == "RC_WormScarf" && item.Wearer == pawn)
                    return amount * DamageMultiplier;
            }
            return amount;
        }
    }
}
