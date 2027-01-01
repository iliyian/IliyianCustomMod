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
    [StaticConstructorOnStartup]
    public static class Bootstrap
    {
        internal static readonly MethodInfo RenderMouseAttachments =
            AccessTools.Method(typeof(DeepResourceGrid), "RenderMouseAttachments");

        static Bootstrap()
        {
            var harmony = new Harmony("iliyian.custommod");

            // Feature 1: deep drill selection shows the deep resource overlay
            // (vanilla 1.6 gates this behind AnyActiveDeepScannersOnMap).
            harmony.Patch(
                AccessTools.Method(typeof(ThingWithComps), "DrawExtraSelectionOverlays"),
                postfix: new HarmonyMethod(typeof(DeepDrillOverlayPatches), nameof(DeepDrillOverlayPatches.DrawExtraSelectionOverlays_Postfix)));

            harmony.Patch(
                AccessTools.Method(typeof(DeepResourceGrid), "DeepResourcesOnGUI"),
                postfix: new HarmonyMethod(typeof(DeepDrillOverlayPatches), nameof(DeepDrillOverlayPatches.DeepResourcesOnGUI_Postfix)));

            // Feature 2: turrets shoot predators that entered the hunting state
            // (JobDefOf.PredatorHunt) targeting a pawn of the turret's faction.
            // Vanilla never puts such predators into AttackTargetsCache.
            harmony.Patch(
                AccessTools.Method(typeof(Building_TurretGun), "TryFindNewTarget"),
                postfix: new HarmonyMethod(typeof(TurretPredatorPatches), nameof(TurretPredatorPatches.TryFindNewTarget_Postfix)));

            // Feature 3: headgear / hair visibility modes (vanilla hides hair when
            // worn headgear covers UpperHead/FullHead; see PawnRenderTree.AdjustParms).
            harmony.Patch(
                AccessTools.Method(typeof(PawnRenderTree), "AdjustParms"),
                postfix: new HarmonyMethod(typeof(HeadgearRenderPatches), nameof(HeadgearRenderPatches.AdjustParms_Postfix)));

            harmony.Patch(
                AccessTools.Method(typeof(PawnRenderNodeWorker_Apparel_Head), "CanDrawNow"),
                postfix: new HarmonyMethod(typeof(HeadgearRenderPatches), nameof(HeadgearRenderPatches.HeadCanDrawNow_Postfix)));

            // Feature 4: editable mechanitor bandwidth.
            harmony.Patch(
                AccessTools.PropertyGetter(typeof(Pawn_MechanitorTracker), "TotalBandwidth"),
                postfix: new HarmonyMethod(typeof(BandwidthPatches), nameof(BandwidthPatches.TotalBandwidth_Postfix)));

            harmony.Patch(
                AccessTools.Method(typeof(Pawn_MechanitorTracker), "GetGizmos"),
                postfix: new HarmonyMethod(typeof(BandwidthPatches), nameof(BandwidthPatches.GetGizmos_Postfix)));

            // Feature 5: remove the mechanitor's 24.9-cell command range limit on mechs.
            harmony.Patch(
                AccessTools.Method(typeof(Pawn_MechanitorTracker), "CanCommandTo"),
                postfix: new HarmonyMethod(typeof(MechControlRangePatches), nameof(MechControlRangePatches.CanCommandTo_Postfix)));

            // Feature 6: FacialAnimation snapshot crash fix (only patches when FA is loaded).
            if (AccessTools.TypeByName("FacialAnimation.IFacialAnimationController") != null)
            {
                harmony.Patch(
                    AccessTools.Method(typeof(CompStatue), "CreateSnapshotOfPawn_HookForMods"),
                    prefix: new HarmonyMethod(typeof(FacialAnimationSnapshotPatches), nameof(FacialAnimationSnapshotPatches.CreateSnapshotOfPawn_HookForMods_Prefix)));
            }

            // Feature 7: Oberonia Aurea sale-request quest NRE fix (only patches when OA is loaded).
            Type oaQuestPart = AccessTools.TypeByName("OberoniaAurea_Frame.QuestPart_InitiateSaleRequest");
            if (oaQuestPart != null)
            {
                harmony.Patch(
                    AccessTools.PropertyGetter(oaQuestPart, "InvolvedFactions"),
                    prefix: new HarmonyMethod(typeof(OberoniaAureaSaleRequestPatches), nameof(OberoniaAureaSaleRequestPatches.InvolvedFactions_Prefix)));

                harmony.Patch(
                    AccessTools.Method(oaQuestPart, "Notify_QuestSignalReceived"),
                    prefix: new HarmonyMethod(typeof(OberoniaAureaSaleRequestPatches), nameof(OberoniaAureaSaleRequestPatches.Notify_QuestSignalReceived_Prefix)));
            }

            // Feature 8: mute PickUpAndHaul "Could not reserve" log spam (only patches when PUAaH is loaded).
            Type puaahDriver = AccessTools.TypeByName("PickUpAndHaul.JobDriver_HaulToInventory");
            if (puaahDriver != null)
            {
                harmony.Patch(
                    AccessTools.Method(typeof(ReservationManager), "LogCouldNotReserveError"),
                    prefix: new HarmonyMethod(typeof(PickUpAndHaulReserveSpamPatches), nameof(PickUpAndHaulReserveSpamPatches.LogCouldNotReserveError_Prefix)));
            }

            // Feature 10: mortars keep cooling down while unmanned (vanilla
            // freezes burstCooldownTicksLeft in the manned branch of Tick).
            harmony.Patch(
                AccessTools.Method(typeof(Building_TurretGun), "Tick"),
                postfix: new HarmonyMethod(typeof(MortarIdleCooldownPatches), nameof(MortarIdleCooldownPatches.Tick_Postfix)));

            // Feature 9: pen doors close despite sleeping animals / dropped items
            // jamming the doorway (animals can't open doors; closing on them is
            // safe — vanilla lets pawns path out of impassable cells).
            harmony.Patch(
                AccessTools.Method(typeof(Building_Door), "Tick"),
                transpiler: new HarmonyMethod(typeof(PenDoorFixPatches), nameof(PenDoorFixPatches.Tick_Transpiler)));

            harmony.Patch(
                AccessTools.PropertyGetter(typeof(Building_Door), "BlockedOpenMomentary"),
                postfix: new HarmonyMethod(typeof(PenDoorFixPatches), nameof(PenDoorFixPatches.BlockedOpenMomentary_Postfix)));

            // Feature 11: animals may sleep on the same ground cell (crowded pens
            // otherwise run out of reservable cells -> rest hits 0 -> collapse).
            harmony.Patch(
                AccessTools.Method(typeof(JobGiver_GetRest), "IsValidCell"),
                prefix: new HarmonyMethod(typeof(AnimalShareSleepPatches), nameof(AnimalShareSleepPatches.IsValidCell_Prefix)));

            harmony.Patch(
                AccessTools.Method(typeof(JobDriver_LayDown), nameof(JobDriver_LayDown.TryMakePreToilReservations)),
                prefix: new HarmonyMethod(typeof(AnimalShareSleepPatches), nameof(AnimalShareSleepPatches.TryMakePreToilReservations_Prefix)));

            Log.Message("[IliyianCustomMod] loaded: drill overlay, turrets vs predators, headgear modes, editable bandwidth, unlimited mech control range" +
                ", mortar idle cooldown" +
                ", pen door close fix" +
                ", animal shared sleep spots" +
                (AccessTools.TypeByName("FacialAnimation.IFacialAnimationController") != null ? ", FacialAnimation snapshot fix" : "") +
                (oaQuestPart != null ? ", OA sale-request quest fix" : "") +
                (puaahDriver != null ? ", PUAaH reserve-spam mute" : "") + ".");
        }
    }
}
