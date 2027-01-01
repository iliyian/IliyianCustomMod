using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace IliyianCustomMod
{
    // =====================================================================
    // Feature 11: multiple animals can sleep on the same ground cell
    // =====================================================================
    // Vanilla ground sleeping reserves the target cell (max 1 reserver per
    // cell — ReservationManager counts a cell as stackCount 1, so even a
    // larger maxPawns doesn't help). In a crowded pen every standable cell is
    // held by a sleeping animal, so tired animals in JobGiver_GetRest fail to
    // find a sleep spot, stay awake, and eventually hit Rest == 0. There the
    // involuntary-sleep MTB fires MessageInvoluntarySleep ("collapsed due to
    // extreme exhaustion") and tries a LayDown job at the animal's own cell —
    // whose pre-toil reservation ALSO fails (another animal sleeps on that
    // cell), so the job is dropped immediately and the message repeats.
    //
    // Fix: for animals only, skip the cell reservation for ground sleeping
    // (beds keep vanilla reservation). Nothing else needs the cell reserved:
    // pawns already share cells when standing, and sleeping on the same cell
    // as another sleeper is harmless (each pawn ticks its own rest need).
    public static class AnimalShareSleepPatches
    {
        private static bool Enabled => IliyianCustomModMod.Settings?.AnimalShareSleepSpots != false;

        // JobGiver_GetRest.IsValidCell(Pawn, IntVec3), private static:
        // vanilla returns !forbidden && !avoidWander && pawn.CanReserve(cell).
        // For animals drop the CanReserve requirement.
        public static bool IsValidCell_Prefix(Pawn pawn, IntVec3 cell, ref bool __result)
        {
            if (!Enabled || pawn == null || !pawn.RaceProps.Animal)
                return true;
            __result = !cell.IsForbidden(pawn) && !cell.GetTerrain(pawn.Map).avoidWander;
            return false;
        }

        // JobDriver_LayDown.TryMakePreToilReservations(bool):
        // animals sleeping on the ground skip the cell reservation; bed targets
        // (Bed != null) and humanlikes/mechanoids keep vanilla behaviour.
        public static bool TryMakePreToilReservations_Prefix(JobDriver_LayDown __instance, ref bool __result)
        {
            if (!Enabled || __instance?.pawn == null || !__instance.pawn.RaceProps.Animal)
                return true;
            if (__instance.Bed != null)
                return true;
            __result = true;
            return false;
        }
    }
}
