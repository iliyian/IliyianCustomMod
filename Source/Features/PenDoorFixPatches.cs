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
    // Feature 9: pen door close fix
    // =====================================================================
    // Vanilla Building_Door refuses to close while any Pawn/Item/Corpse stands
    // in the door cells: Tick resets ticksUntilClose every tick a pawn occupies
    // the door (Building_Door.cs:363-370), and DoorTryClose aborts on
    // BlockedOpenMomentary (Building_Door.cs:169-183). A herd animal that rests
    // in the pen doorway (or an item/corpse dropped there) therefore holds the
    // door open forever -> ContainmentBreached after 600 ticks -> the pen reads
    // as unenclosed and every animal wanders out through the hole.
    // Closing on an animal is safe: Reachability.DetermineStartRegions
    // (Verse/Reachability.cs:219) falls back to adjacent regions when the start
    // cell is not walkable, so a creature shut inside a closed door still paths
    // out once it wakes up. Humanlike pawns keep vanilla behaviour everywhere,
    // and items/corpses only stop blocking when the door belongs to an animal
    // pen (item-doorstop tactics outside pens are untouched).
    public static class PenDoorFixPatches
    {
        private static readonly PropertyInfo StuckOpenProp = AccessTools.Property(typeof(Building_Door), "StuckOpen");

        // BlockedOpenMomentary -> IsPenDoor -> PenState.Calc -> RoamerCanPass ->
        // FreePassage -> WillCloseSoon -> BlockedOpenMomentary recursion guard.
        private static bool inCheck;

        private static bool Enabled => IliyianCustomModMod.Settings?.PenDoorCloseFix != false;

        // Tick's close-timer reset calls
        // Map.thingGrid.CellContains(cell, ThingCategory.Pawn) — stack at the
        // call site is [cell, ThingCategory]; we append the door instance and
        // swap in our helper (animals don't reset the close timer).
        public static IEnumerable<CodeInstruction> Tick_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo cellContains = AccessTools.Method(typeof(ThingGrid), nameof(ThingGrid.CellContains),
                new[] { typeof(IntVec3), typeof(ThingCategory) });
            MethodInfo helper = AccessTools.Method(typeof(PenDoorFixPatches), nameof(OccupiedByResetPawn));
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.Calls(cellContains))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, helper);
                }
                else
                {
                    yield return ci;
                }
            }
        }

        // Awake animals still hold the door open (so herds passing through are
        // never caught by a slamming door); only resting/downed animals — the
        // ones that jam a door permanently — are ignored.
        private static bool IsSleepingAnimal(Pawn p)
        {
            return p.RaceProps.Animal && (p.Downed || (p.needs?.rest?.Resting ?? false));
        }

        public static bool OccupiedByResetPawn(IntVec3 c, ThingCategory cat, Building_Door door)
        {
            Map map = door?.Map;
            if (map == null)
                return false;
            if (cat != ThingCategory.Pawn || !Enabled)
                return map.thingGrid.CellContains(c, cat);
            List<Thing> things = map.thingGrid.ThingsListAt(c);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Pawn p && !(p.RaceProps.Animal && (p.Downed || (p.needs?.rest?.Resting ?? false))))
                    return true; // humanlike/mechanoid/awake pawns still hold the door open
            }
            return false;
        }

        // Last: this postfix has final say on __result; run after any other
        // mod's postfixes on the same getter.
        [HarmonyPriority(Priority.Last)]
        public static void BlockedOpenMomentary_Postfix(Building_Door __instance, ref bool __result)
        {
            if (!__result || inCheck || !Enabled || __instance.Map == null)
                return;

            inCheck = true;
            try
            {
                Map map = __instance.Map;
                bool anyIgnorable = false;
                foreach (IntVec3 cell in GenAdj.CellsOccupiedBy(__instance))
                {
                    List<Thing> things = cell.GetThingList(map);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing t = things[i];
                        if (t is Pawn p)
                        {
                            if (!IsSleepingAnimal(p))
                                return; // humanlike/mechanoid/awake pawns keep vanilla behaviour
                            anyIgnorable = true;
                        }
                        else if (t.def.category == ThingCategory.Item || t is Corpse)
                        {
                            if (!IsPenDoor(__instance, map))
                                return; // items/corpses elsewhere are deliberate doorstops
                            anyIgnorable = true;
                        }
                    }
                }
                if (!anyIgnorable)
                    return;
                // multi-cell doors: a missing surrounding wall (StuckOpen) must
                // still force the door open; 1x1 doors can never be StuckOpen.
                if (__instance.def.size != IntVec2.One && StuckOpen(__instance))
                    return;
                __result = false;
            }
            finally
            {
                inCheck = false;
            }
        }

        private static bool StuckOpen(Building_Door door)
        {
            try
            {
                return StuckOpenProp != null && (bool)StuckOpenProp.GetValue(door);
            }
            catch
            {
                return true; // reflect failure: stay conservative (vanilla behaviour)
            }
        }

        // A door belongs to a pen when its doorway region is one of the
        // connected regions of any pen marker on the map.
        private static bool IsPenDoor(Building_Door door, Map map)
        {
            HashSet<Building> markers = map.listerBuildings.allBuildingsAnimalPenMarkers;
            if (markers == null || markers.Count == 0)
                return false;
            Region doorRegion = door.Position.GetRegion(map);
            if (doorRegion == null)
                return false;
            foreach (Building marker in markers)
            {
                CompAnimalPenMarker comp = marker.TryGetComp<CompAnimalPenMarker>();
                if (comp != null && comp.PenState.ContainsConnectedRegion(doorRegion))
                    return true;
            }
            return false;
        }
    }
}
