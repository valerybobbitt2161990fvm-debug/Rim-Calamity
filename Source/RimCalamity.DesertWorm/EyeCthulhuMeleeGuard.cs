using System;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimCalamity
{
    [StaticConstructorOnStartup]
    internal static class EyeCthulhuMeleeGuard
    {
        private static readonly Func<Pawn_PathFollower, bool> AtDestination =
            AccessTools.MethodDelegate<Func<Pawn_PathFollower, bool>>(
                AccessTools.Method(typeof(Pawn_PathFollower), "AtDestinationPosition"));
        private static readonly Action<Pawn_PathFollower> Arrived =
            AccessTools.MethodDelegate<Action<Pawn_PathFollower>>(
                AccessTools.Method(typeof(Pawn_PathFollower), "PatherArrived"));
        private static readonly Action<Pawn_PathFollower> RequestPath =
            AccessTools.MethodDelegate<Action<Pawn_PathFollower>>(
                AccessTools.Method(typeof(Pawn_PathFollower), "TrySetNewPathRequest"));
        private static readonly Action<Pawn_PathFollower> Failed =
            AccessTools.MethodDelegate<Action<Pawn_PathFollower>>(
                AccessTools.Method(typeof(Pawn_PathFollower), "PatherFailed"));

        static EyeCthulhuMeleeGuard()
        {
            var harmony = new Harmony("cross.rimcalamity.eye.nativecombat");
            harmony.Patch(AccessTools.Method(typeof(JobDriver_Wait), "CheckForAutoAttack"),
                prefix: new HarmonyMethod(typeof(EyeCthulhuMeleeGuard), nameof(AllowWaitingAutoAttack)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_MeleeVerbs), "TryMeleeAttack"),
                prefix: new HarmonyMethod(typeof(EyeCthulhuMeleeGuard), nameof(AllowMeleeAttack)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_MeleeVerbs), "TryGetMeleeVerb"),
                prefix: new HarmonyMethod(typeof(EyeCthulhuMeleeGuard), nameof(AllowMeleeVerb)));
            harmony.Patch(AccessTools.Method(typeof(Pawn_PathFollower), "SetupMoveIntoNextCell"),
                prefix: new HarmonyMethod(typeof(EyeCthulhuMeleeGuard), nameof(RefreshExhaustedEyePath)));
        }

        // These pawns deliberately have no native melee tools: damage belongs to their
        // swept charge/contact controller. Wait and Wait_MaintainPosture otherwise try
        // a second automatic melee attack whenever another pawn comes close.
        private static bool AllowWaitingAutoAttack(JobDriver_Wait __instance) =>
            __instance.pawn is not EyeBossPawn;

        private static bool AllowMeleeAttack(Pawn ___pawn, ref bool __result)
        {
            if (___pawn is not EyeBossPawn) return true;
            __result = false;
            return false;
        }

        private static bool AllowMeleeVerb(Pawn ___pawn, ref Verb __result)
        {
            if (___pawn is not EyeBossPawn) return true;
            __result = null;
            return false;
        }

        private static bool RefreshExhaustedEyePath(Pawn_PathFollower __instance, Pawn ___pawn,
            LocalTargetInfo ___destination, PawnPath ___curPath)
        {
            if (___destination.Thing is not EyeBossPawn eye || ___curPath == null ||
                ___curPath.NodesLeftCount > 1) return true;

            // An asynchronously calculated path can end at an eye's old cell after it
            // has flown away. The normal 30-tick refresh can miss this last-node window.
            // Resolve arrival against the live target, or request a fresh native path;
            // do not fail the chase merely because its previous route was consumed.
            if (!eye.Spawned || eye.Dead || eye.Map != ___pawn.Map) Failed(__instance);
            else if (AtDestination(__instance)) Arrived(__instance);
            else RequestPath(__instance); // Native method keeps an existing pending request.
            return false;
        }
    }
}
