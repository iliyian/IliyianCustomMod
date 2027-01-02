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
            SafePatch(harmony, 
                AccessTools.Method(typeof(ThingWithComps), "DrawExtraSelectionOverlays"),
                postfix: new HarmonyMethod(typeof(DeepDrillOverlayPatches), nameof(DeepDrillOverlayPatches.DrawExtraSelectionOverlays_Postfix)));

            SafePatch(harmony, 
                AccessTools.Method(typeof(DeepResourceGrid), "DeepResourcesOnGUI"),
                postfix: new HarmonyMethod(typeof(DeepDrillOverlayPatches), nameof(DeepDrillOverlayPatches.DeepResourcesOnGUI_Postfix)));

            // Feature 2: turrets shoot predators that entered the hunting state
            // (JobDefOf.PredatorHunt) targeting a pawn of the turret's faction.
            // Vanilla never puts such predators into AttackTargetsCache.
            SafePatch(harmony, 
                AccessTools.Method(typeof(Building_TurretGun), "TryFindNewTarget"),
                postfix: new HarmonyMethod(typeof(TurretPredatorPatches), nameof(TurretPredatorPatches.TryFindNewTarget_Postfix)));

            // Feature 3: headgear / hair visibility modes (vanilla hides hair when
            // worn headgear covers UpperHead/FullHead; see PawnRenderTree.AdjustParms).
            SafePatch(harmony, 
                AccessTools.Method(typeof(PawnRenderTree), "AdjustParms"),
                postfix: new HarmonyMethod(typeof(HeadgearRenderPatches), nameof(HeadgearRenderPatches.AdjustParms_Postfix)));

            SafePatch(harmony, 
                AccessTools.Method(typeof(PawnRenderNodeWorker_Apparel_Head), "CanDrawNow"),
                postfix: new HarmonyMethod(typeof(HeadgearRenderPatches), nameof(HeadgearRenderPatches.HeadCanDrawNow_Postfix)));

            // Feature 4: editable mechanitor bandwidth.
            SafePatch(harmony, 
                AccessTools.PropertyGetter(typeof(Pawn_MechanitorTracker), "TotalBandwidth"),
                postfix: new HarmonyMethod(typeof(BandwidthPatches), nameof(BandwidthPatches.TotalBandwidth_Postfix)));

            SafePatch(harmony, 
                AccessTools.Method(typeof(Pawn_MechanitorTracker), "GetGizmos"),
                postfix: new HarmonyMethod(typeof(BandwidthPatches), nameof(BandwidthPatches.GetGizmos_Postfix)));

            // Feature 5: remove the mechanitor's 24.9-cell command range limit on mechs.
            SafePatch(harmony, 
                AccessTools.Method(typeof(Pawn_MechanitorTracker), "CanCommandTo"),
                postfix: new HarmonyMethod(typeof(MechControlRangePatches), nameof(MechControlRangePatches.CanCommandTo_Postfix)));

            // Feature 6: FacialAnimation snapshot crash fix (only patches when FA is loaded).
            if (AccessTools.TypeByName("FacialAnimation.IFacialAnimationController") != null)
            {
                SafePatch(harmony, 
                    AccessTools.Method(typeof(CompStatue), "CreateSnapshotOfPawn_HookForMods"),
                    prefix: new HarmonyMethod(typeof(FacialAnimationSnapshotPatches), nameof(FacialAnimationSnapshotPatches.CreateSnapshotOfPawn_HookForMods_Prefix)));
            }

            // Feature 7: Oberonia Aurea sale-request quest NRE fix (only patches when OA is loaded).
            Type oaQuestPart = AccessTools.TypeByName("OberoniaAurea_Frame.QuestPart_InitiateSaleRequest");
            if (oaQuestPart != null)
            {
                SafePatch(harmony, 
                    AccessTools.PropertyGetter(oaQuestPart, "InvolvedFactions"),
                    prefix: new HarmonyMethod(typeof(OberoniaAureaSaleRequestPatches), nameof(OberoniaAureaSaleRequestPatches.InvolvedFactions_Prefix)));

                SafePatch(harmony, 
                    AccessTools.Method(oaQuestPart, "Notify_QuestSignalReceived"),
                    prefix: new HarmonyMethod(typeof(OberoniaAureaSaleRequestPatches), nameof(OberoniaAureaSaleRequestPatches.Notify_QuestSignalReceived_Prefix)));
            }

            // Feature 8: mute PickUpAndHaul "Could not reserve" log spam (only patches when PUAaH is loaded).
            Type puaahDriver = AccessTools.TypeByName("PickUpAndHaul.JobDriver_HaulToInventory");
            if (puaahDriver != null)
            {
                SafePatch(harmony, 
                    AccessTools.Method(typeof(ReservationManager), "LogCouldNotReserveError"),
                    prefix: new HarmonyMethod(typeof(PickUpAndHaulReserveSpamPatches), nameof(PickUpAndHaulReserveSpamPatches.LogCouldNotReserveError_Prefix)));
            }

            // Feature 10: mortars keep cooling down while unmanned (vanilla
            // freezes burstCooldownTicksLeft in the manned branch of Tick).
            SafePatch(harmony, 
                AccessTools.Method(typeof(Building_TurretGun), "Tick"),
                postfix: new HarmonyMethod(typeof(MortarIdleCooldownPatches), nameof(MortarIdleCooldownPatches.Tick_Postfix)));

            // Feature 9: pen doors close despite sleeping animals / dropped items
            // jamming the doorway (animals can't open doors; closing on them is
            // safe — vanilla lets pawns path out of impassable cells).
            SafePatch(harmony, 
                AccessTools.Method(typeof(Building_Door), "Tick"),
                transpiler: new HarmonyMethod(typeof(PenDoorFixPatches), nameof(PenDoorFixPatches.Tick_Transpiler)));

            SafePatch(harmony, 
                AccessTools.PropertyGetter(typeof(Building_Door), "BlockedOpenMomentary"),
                postfix: new HarmonyMethod(typeof(PenDoorFixPatches), nameof(PenDoorFixPatches.BlockedOpenMomentary_Postfix)));

            // Feature 11: animals may sleep on the same ground cell (crowded pens
            // otherwise run out of reservable cells -> rest hits 0 -> collapse).
            SafePatch(harmony, 
                AccessTools.Method(typeof(JobGiver_GetRest), "IsValidCell"),
                prefix: new HarmonyMethod(typeof(AnimalShareSleepPatches), nameof(AnimalShareSleepPatches.IsValidCell_Prefix)));

            SafePatch(harmony, 
                AccessTools.Method(typeof(JobDriver_LayDown), nameof(JobDriver_LayDown.TryMakePreToilReservations)),
                prefix: new HarmonyMethod(typeof(AnimalShareSleepPatches), nameof(AnimalShareSleepPatches.TryMakePreToilReservations_Prefix)));

            // Feature 12: cancel NewRatkin shield/weapon grip incompatibility
            // (only patches when NewRatkin is loaded and exposes the method).
            Type newRatkinGripFilter = AccessTools.TypeByName("NewRatkin.CompGripTypeFilter");
            MethodBase newRatkinGripMethod = newRatkinGripFilter != null
                ? AccessTools.Method(newRatkinGripFilter, "TryIsWeaponAllowed")
                : null;
            if (newRatkinGripMethod != null)
            {
                SafePatch(harmony,
                    newRatkinGripMethod,
                    prefix: new HarmonyMethod(typeof(WeaponGripIncompatPatches), nameof(WeaponGripIncompatPatches.TryIsWeaponAllowed_Prefix)));
            }

            // Feature 13: Replace-Stuff-style in-place material swap for the
            // same building def (same-def blueprint over an existing building).
            SafePatch(harmony, 
                AccessTools.Method(typeof(GenConstruct), nameof(GenConstruct.CanReplace)),
                postfix: new HarmonyMethod(typeof(InPlaceMaterialReplacePatches), nameof(InPlaceMaterialReplacePatches.CanReplace_Postfix)));

            SafePatch(harmony, 
                AccessTools.Method(typeof(GenSpawn), nameof(GenSpawn.SpawningWipes)),
                postfix: new HarmonyMethod(typeof(InPlaceMaterialReplacePatches), nameof(InPlaceMaterialReplacePatches.SpawningWipes_Postfix)));

            SafePatch(harmony, 
                AccessTools.Method(typeof(GenConstruct), nameof(GenConstruct.BlocksConstruction)),
                postfix: new HarmonyMethod(typeof(InPlaceMaterialReplacePatches), nameof(InPlaceMaterialReplacePatches.BlocksConstruction_Postfix)));

            SafePatch(harmony, 
                AccessTools.Method(typeof(WorkGiver_DeconstructForBlueprint), nameof(WorkGiver_DeconstructForBlueprint.HasJobOnThing)),
                prefix: new HarmonyMethod(typeof(InPlaceMaterialReplacePatches), nameof(InPlaceMaterialReplacePatches.HasJobOnThing_Prefix)));

            SafePatch(harmony,
                AccessTools.Method(typeof(Frame), nameof(Frame.CompleteConstruction)),
                prefix: new HarmonyMethod(typeof(InPlaceMaterialReplacePatches), nameof(InPlaceMaterialReplacePatches.CompleteConstruction_Prefix)));

            // Keep the kept-alive old building in map.edificeGrid while its
            // replacement Frame overlaps it (frames are Buildings and would
            // otherwise overwrite/clear the edifice entries on spawn/despawn).
            SafePatch(harmony,
                AccessTools.Method(typeof(EdificeGrid), nameof(EdificeGrid.Register)),
                prefix: new HarmonyMethod(typeof(InPlaceMaterialReplacePatches), nameof(InPlaceMaterialReplacePatches.EdificeGridRegister_Prefix)));

            SafePatch(harmony,
                AccessTools.Method(typeof(EdificeGrid), nameof(EdificeGrid.DeRegister)),
                prefix: new HarmonyMethod(typeof(InPlaceMaterialReplacePatches), nameof(InPlaceMaterialReplacePatches.EdificeGridDeRegister_Prefix)));

            // Feature 14: remember the resource readout's collapsed/expanded
            // categories in the save (vanilla stores them in TreeNode.openBits
            // which reset when defs are rebuilt).
            SafePatch(harmony,
                AccessTools.Method(typeof(Listing_Tree), "OpenCloseWidget"),
                postfix: new HarmonyMethod(typeof(ResourceReadoutCollapseStatePatches), nameof(ResourceReadoutCollapseStatePatches.OpenCloseWidget_Postfix)));

            SafePatch(harmony,
                AccessTools.Method(typeof(ThingCategoryNodeDatabase), nameof(ThingCategoryNodeDatabase.FinalizeInit)),
                postfix: new HarmonyMethod(typeof(ResourceReadoutCollapseStatePatches), nameof(ResourceReadoutCollapseStatePatches.FinalizeInit_Postfix)));

            // Feature 15: one-click bulk allowed-area row above pawn tables
            // with an allowed-area column (Restrict / Mechs / Animals tabs).
            SafePatch(harmony,
                AccessTools.Method(typeof(PawnTable), "CalculateHeaderHeight"),
                postfix: new HarmonyMethod(typeof(BulkAllowedAreaPatches), nameof(BulkAllowedAreaPatches.CalculateHeaderHeight_Postfix)));

            SafePatch(harmony,
                AccessTools.Method(typeof(PawnTable), nameof(PawnTable.PawnTableOnGUI)),
                transpiler: new HarmonyMethod(typeof(BulkAllowedAreaPatches), nameof(BulkAllowedAreaPatches.PawnTableOnGUI_Transpiler)));

            Log.Message("[IliyianCustomMod] loaded: drill overlay, turrets vs predators, headgear modes, editable bandwidth, unlimited mech control range" +
                ", mortar idle cooldown" +
                ", pen door close fix" +
                ", animal shared sleep spots" +
                ", in-place material replace" +
                ", resource readout state persisted" +
                ", bulk allowed-area row" +
                (newRatkinGripMethod != null ? ", weapon grip incompatibility removed" : "") +
                (AccessTools.TypeByName("FacialAnimation.IFacialAnimationController") != null ? ", FacialAnimation snapshot fix" : "") +
                (oaQuestPart != null ? ", OA sale-request quest fix" : "") +
                (puaahDriver != null ? ", PUAaH reserve-spam mute" : "") + ".");
        }

        // Guarded Patch wrapper: if a target method/type doesn't exist
        // (e.g. a mod or game version changed its internals), skip that single
        // patch with a warning instead of throwing in the static constructor
        // and aborting all remaining patches.
        private static void SafePatch(Harmony harmony, MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod transpiler = null)
        {
            if (original == null)
            {
                Log.Warning("[IliyianCustomMod] patch target not found; skipped one patch.");
                return;
            }
            harmony.Patch(original, prefix, postfix, transpiler);
        }
    }
}
