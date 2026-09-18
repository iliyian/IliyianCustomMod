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

            Log.Message("[IliyianCustomMod] loaded: drill overlay, turrets vs predators, headgear modes, editable bandwidth, unlimited mech control range" +
                ", mortar idle cooldown" +
                ", pen door close fix" +
                (AccessTools.TypeByName("FacialAnimation.IFacialAnimationController") != null ? ", FacialAnimation snapshot fix" : "") +
                (oaQuestPart != null ? ", OA sale-request quest fix" : "") +
                (puaahDriver != null ? ", PUAaH reserve-spam mute" : "") + ".");
        }
    }

    // =====================================================================
    // Feature 1: deep drill overlay
    // =====================================================================
    public static class DeepDrillOverlayPatches
    {
        public static void DrawExtraSelectionOverlays_Postfix(ThingWithComps __instance)
        {
            if (__instance == null || !__instance.Spawned || __instance.Map != Find.CurrentMap)
                return;
            if (__instance.HasComp<CompDeepDrill>())
                __instance.Map.deepResourceGrid.MarkForDraw();
        }

        public static void DeepResourcesOnGUI_Postfix(DeepResourceGrid __instance)
        {
            Thing selected = Find.Selector.SingleSelectedThing;
            if (selected == null || !selected.Spawned || selected.TryGetComp<CompDeepDrill>() == null)
                return;
            if (__instance.AnyActiveDeepScannersOnMap())
                return; // vanilla already rendered the label this frame
            Bootstrap.RenderMouseAttachments?.Invoke(__instance, null);
        }
    }

    // =====================================================================
    // Feature 2: turrets shoot hunting predators
    // =====================================================================
    public static class TurretPredatorPatches
    {
        public static void TryFindNewTarget_Postfix(Building_TurretGun __instance, ref LocalTargetInfo __result)
        {
            if (__result.IsValid || __instance == null || !__instance.Spawned)
                return;

            Faction fac = __instance.Faction;
            if (fac == null)
                return;

            Verb verb = __instance.AttackVerb;
            if (verb == null)
                return;

            float range = verb.EffectiveRange;
            if (range <= 0f)
                return;

            bool fliesOverhead = verb.ProjectileFliesOverhead();
            Map map = __instance.Map;
            Pawn best = null;
            float bestDist = float.MaxValue;

            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
            {
                if (!p.RaceProps.predator || p.Faction == fac || p.Downed || p.Fogged())
                    continue;

                if (!IsHuntingFactionPawn(p, fac))
                    continue;

                float distSq = p.Position.DistanceToSquared(__instance.Position);
                if (distSq > range * range || distSq >= bestDist)
                    continue;

                if (!fliesOverhead && !GenSight.LineOfSight(__instance.Position, p.Position, map, skipFirstCell: true))
                    continue;

                best = p;
                bestDist = distSq;
            }

            if (best != null)
                __result = best;
        }

        private static bool IsHuntingFactionPawn(Pawn predator, Faction fac)
        {
            Job job = predator.CurJob;
            if (job == null || job.def != JobDefOf.PredatorHunt)
                return false;
            if (predator.jobs.curDriver == null || predator.jobs.curDriver.ended)
                return false;
            return job.GetTarget(TargetIndex.A).Thing is Pawn prey && !prey.Dead && prey.Faction == fac;
        }
    }

    // =====================================================================
    // Feature 3: headgear / hair visibility modes
    // =====================================================================
    public enum HeadgearMode
    {
        GearOnly,   // vanilla: headgear covers hair
        HideHeadgear, // headgear not drawn, hair shows normally
        ShowBoth    // headgear and hair drawn together
    }

    public static class HeadgearRenderPatches
    {
        // Hair is culled via parms.skipFlags computed in AdjustParms. Depending on
        // the mode, re-enable hair (and, when headgear is hidden entirely, the
        // beard/eyes flags that gear would also set).
        public static void AdjustParms_Postfix(PawnRenderTree __instance, ref PawnDrawParms parms)
        {
            HeadgearMode mode = IliyianCustomModMod.Settings?.HeadgearMode ?? HeadgearMode.GearOnly;
            if (mode == HeadgearMode.GearOnly)
                return;

            Pawn pawn = __instance.pawn;
            if (pawn?.apparel == null || !pawn.RaceProps.Humanlike)
                return;

            bool hasHeadGear = false;
            foreach (Apparel item in pawn.apparel.WornApparel)
            {
                if (item.def.apparel != null && (item.def.apparel.bodyPartGroups.Contains(BodyPartGroupDefOf.UpperHead)
                    || item.def.apparel.bodyPartGroups.Contains(BodyPartGroupDefOf.FullHead)
                    || (item.def.apparel.renderSkipFlags != null && item.def.apparel.renderSkipFlags.Count > 0)))
                {
                    hasHeadGear = true;
                    break;
                }
            }
            if (!hasHeadGear)
                return;

            parms.skipFlags &= ~(ulong)RenderSkipFlagDefOf.Hair;
            if (mode == HeadgearMode.HideHeadgear)
            {
                parms.skipFlags &= ~(ulong)RenderSkipFlagDefOf.Beard;
                parms.skipFlags &= ~(ulong)RenderSkipFlagDefOf.Eyes;
            }
        }

        // HideHeadgear mode: don't draw head-apparel graphics at all.
        public static void HeadCanDrawNow_Postfix(PawnRenderNode n, PawnDrawParms parms, ref bool __result)
        {
            if (__result && IliyianCustomModMod.Settings?.HeadgearMode == HeadgearMode.HideHeadgear)
                __result = false;
        }

        // Vanilla draws zoomed-out pawns from a texture atlas cache that only
        // re-bakes on state changes, so a mode change wouldn't show until then.
        // Mark every pawn's cached frame dirty to force immediate re-render.
        public static void RefreshAllPawnCaches()
        {
            if (Find.Maps == null)
                return;
            foreach (Map map in Find.Maps)
            {
                foreach (Pawn p in map.mapPawns.AllPawns)
                    GlobalTextureAtlasManager.TryMarkPawnFrameSetDirty(p);
            }
            // inspect pane / colonist bar portraits live in a separate cache
            PortraitsCache.Clear();
        }
    }

    // =====================================================================
    // Feature 4: editable mechanitor bandwidth
    // =====================================================================
    public static class BandwidthPatches
    {
        // Per-pawn override of TotalBandwidth.
        public static void TotalBandwidth_Postfix(Pawn_MechanitorTracker __instance, ref int __result)
        {
            int? bw = BandwidthOverridesComponent.GetOverride(__instance.Pawn);
            if (bw.HasValue)
                __result = bw.Value;
        }

        public static void GetGizmos_Postfix(Pawn_MechanitorTracker __instance, ref IEnumerable<Gizmo> __result)
        {
            Pawn pawn = __instance.Pawn;
            if (pawn == null || !pawn.Spawned || Find.GameInitData != null)
                return;

            var original = __result;
            __result = WithEditGizmo(original, pawn);
        }

        private static IEnumerable<Gizmo> WithEditGizmo(IEnumerable<Gizmo> original, Pawn pawn)
        {
            foreach (Gizmo g in original)
                yield return g;

            var cmd = new Command_Action
            {
                defaultLabel = "编辑机械带宽",
                defaultDesc = "打开窗口直接设置该机械师的机械带宽（会覆盖原版由插件/基因计算出的数值）。",
                icon = TexButton.Plus,
                action = delegate { Find.WindowStack.Add(new Dialog_EditBandwidth(pawn)); }
            };
            yield return cmd;
        }
    }

    public class BandwidthOverridesComponent : GameComponent
    {
        private static Dictionary<string, int> overrides = new Dictionary<string, int>();

        public BandwidthOverridesComponent(Game game) { }

        public static int? GetOverride(Pawn pawn)
        {
            if (pawn == null || overrides.Count == 0)
                return null;
            if (overrides.TryGetValue(pawn.ThingID, out int val))
                return val;
            return null;
        }

        public static void SetOverride(Pawn pawn, int? val)
        {
            if (pawn == null)
                return;
            if (val.HasValue)
                overrides[pawn.ThingID] = val.Value;
            else
                overrides.Remove(pawn.ThingID);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref overrides, "bandwidthOverrides", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && overrides == null)
                overrides = new Dictionary<string, int>();
        }
    }

    public class Dialog_EditBandwidth : Window
    {
        private readonly Pawn pawn;
        private readonly int vanillaValue;
        private int value;
        private string buffer;

        public override Vector2 InitialSize => new Vector2(430f, 200f);

        public Dialog_EditBandwidth(Pawn pawn)
        {
            this.pawn = pawn;
            vanillaValue = Mathf.RoundToInt(pawn.GetStatValue(StatDefOf.MechBandwidth));
            value = BandwidthOverridesComponent.GetOverride(pawn) ?? vanillaValue;
            doCloseX = true;
            forcePause = false;
            absorbInputAroundWindow = false;
        }

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 32f), "编辑机械带宽 - " + pawn.LabelShortCap);
            Text.Font = GameFont.Small;

            float y = 44f;
            Widgets.Label(new Rect(0f, y, 200f, 24f), "原版带宽: " + vanillaValue);
            Widgets.Label(new Rect(210f, y, inRect.width - 200f, 24f),
                BandwidthOverridesComponent.GetOverride(pawn).HasValue
                    ? "当前: 覆盖为 " + BandwidthOverridesComponent.GetOverride(pawn)
                    : "当前: 原版值");
            y += 32f;

            Widgets.Label(new Rect(0f, y, 90f, 24f), "带宽:");
            Widgets.TextFieldNumeric(new Rect(95f, y - 3f, 110f, 28f), ref value, ref buffer, 0f, 200f);

            Rect minusRect = new Rect(215f, y - 3f, 28f, 28f);
            Rect plusRect = new Rect(248f, y - 3f, 28f, 28f);
            if (Widgets.ButtonImage(minusRect, TexButton.Minus))
                value = Mathf.Max(0, value - 1);
            if (Widgets.ButtonImage(plusRect, TexButton.Plus))
                value = value + 1;

            y += 40f;
            float btnW = (inRect.width - 16f) / 3f;
            if (Widgets.ButtonText(new Rect(0f, y, btnW, 30f), "保存"))
            {
                BandwidthOverridesComponent.SetOverride(pawn, value == vanillaValue ? (int?)null : value);
                Close();
            }
            if (Widgets.ButtonText(new Rect(btnW + 8f, y, btnW, 30f), "恢复原版值"))
            {
                BandwidthOverridesComponent.SetOverride(pawn, null);
                Close();
            }
            if (Widgets.ButtonText(new Rect(btnW * 2f + 16f, y, btnW, 30f), "取消"))
                Close();
        }
    }

    // =====================================================================
    // Feature 5: no mech control range limit
    // =====================================================================
    public static class MechControlRangePatches
    {
        // Vanilla hardcodes the 24.9-cell command ring in
        // Pawn_MechanitorTracker.CanCommandTo (DistanceToSquared < 620.01f).
        // Every drafted-command gate on mechs (move / attack / multi-goto /
        // float menu, all via MechanitorUtility.InMechanitorCommandRange)
        // routes through this single method, so one postfix lifts them all.
        public static void CanCommandTo_Postfix(ref bool __result)
        {
            if (IliyianCustomModMod.Settings?.UnlimitedMechControlRange == true)
                __result = true;
        }
    }

    // =====================================================================
    // Feature 6: FacialAnimation statue-snapshot crash fix
    // =====================================================================
    // FacialAnimation patches CompStatue.CreateSnapshotOfPawn_HookForMods and
    // stores every IFacialAnimationController comp in a Dictionary via
    // Dictionary.Add, keyed by the comp's type full name. Pawns that carry the
    // same controller comp twice (e.g. Ratkin leaders get a second
    // HeadControllerComp from fxz.Ratkin.FacialAnimation) make the second Add
    // throw, which aborts trader-stock generation with
    // "An item with the same key has already been added".
    // We MUST run before FA's prefix (Priority.High; both are registered at
    // default priority and FA's mod ctor runs earlier, so FA would otherwise
    // execute first and throw before we get a chance): with unique controllers we do nothing; when a
    // duplicate exists we replicate FA's write using indexer overwrite (first
    // comp wins, matching how FA's restore hook reads the data back as
    // ExposableString) and skip FA's original prefix.
    public static class FacialAnimationSnapshotPatches
    {
        private static readonly Type FaControllerType = AccessTools.TypeByName("FacialAnimation.IFacialAnimationController");
        private static readonly PropertyInfo FaceTypeDefNameProp = FaControllerType?.GetProperty("FaceTypeDefName");
        private static readonly ConstructorInfo ExposableStringCtor =
            AccessTools.TypeByName("FacialAnimation.HarmonyPatches+ExposableString")?.GetConstructor(new[] { typeof(string) });

        [HarmonyPriority(Priority.High)]
        public static bool CreateSnapshotOfPawn_HookForMods_Prefix(Pawn p, Dictionary<string, object> dictToStoreDataIn)
        {
            if (p?.AllComps == null || dictToStoreDataIn == null || FaceTypeDefNameProp == null || ExposableStringCtor == null)
                return true;

            HashSet<string> seen = null;
            foreach (ThingComp comp in p.AllComps)
            {
                if (comp == null || !FaControllerType.IsInstanceOfType(comp))
                    continue;
                seen ??= new HashSet<string>();
                if (!seen.Add(comp.GetType().FullName))
                {
                    // duplicate controller comps: rewrite the same data FA's
                    // prefix would have written, minus the crashing Add
                    foreach (ThingComp c in p.AllComps)
                    {
                        if (c == null || !FaControllerType.IsInstanceOfType(c))
                            continue;
                        if (FaceTypeDefNameProp.GetValue(c) is string faceDef && !string.IsNullOrWhiteSpace(faceDef))
                            dictToStoreDataIn[c.GetType().FullName] = ExposableStringCtor.Invoke(new object[] { faceDef });
                    }
                    return false;
                }
            }
            return true;
        }
    }

    // =====================================================================
    // Feature 7: Oberonia Aurea sale-request quest crash fix
    // =====================================================================
    // OberoniaAurea_Frame.QuestPart_InitiateSaleRequest stores a Scribe_References
    // WorldObject that can fail to load (e.g. its faction/site was destroyed and
    // pruned), leaving worldObject null in old saves. Its InvolvedFactions getter
    // reads worldObject.Faction with no null check, so every frame the quests tab
    // redraws a quest containing this part it throws NullReferenceException.
    // (QuestLookTargets checks for null; InvolvedFactions simply forgot to.)
    // Same latent crash in Notify_QuestSignalReceived -> GetComponent.
    // Both are replaced with null-safe equivalents; the base QuestPart
    // implementations they delegate to are empty, so skipping them is safe.
    public static class OberoniaAureaSaleRequestPatches
    {
        private static readonly FieldInfo WorldObjectField =
            AccessTools.Field(AccessTools.TypeByName("OberoniaAurea_Frame.QuestPart_InitiateSaleRequest"), "worldObject");

        private static readonly FieldInfo InSignalField =
            AccessTools.Field(AccessTools.TypeByName("OberoniaAurea_Frame.QuestPart_InitiateSaleRequest"), "inSignal");

        private static readonly IEnumerable<Faction> NoFactions = new Faction[0];

        // High: our prefixes skip the original on the null-worldObject path, so
        // they must run before any other mod's prefix on the same methods.
        [HarmonyPriority(Priority.High)]
        public static bool InvolvedFactions_Prefix(object __instance, ref IEnumerable<Faction> __result)
        {
            Faction fac = (WorldObjectField?.GetValue(__instance) as WorldObject)?.Faction;
            __result = fac != null ? new Faction[1] { fac } : NoFactions;
            return false; // base InvolvedFactions yields nothing anyway
        }

        [HarmonyPriority(Priority.High)]
        public static bool Notify_QuestSignalReceived_Prefix(object __instance, Signal signal)
        {
            if ((WorldObjectField?.GetValue(__instance) as WorldObject) != null)
                return true; // worldObject intact, run the original
            // worldObject is gone: the original would NRE on GetComponent.
            if (signal.tag == (string)InSignalField?.GetValue(__instance))
                Log.Warning("[IliyianCustomMod] Skipped Oberonia Aurea sale request signal: its worldObject no longer exists in the save.");
            return false; // base Notify_QuestSignalReceived is empty anyway
        }
    }

    // =====================================================================
    // Feature 8: PickUpAndHaul "Could not reserve" spam mute
    // =====================================================================
    // PickUpAndHaul's JobDriver_HaulToInventory.TryMakePreToilReservations
    // reserves the target item and the drop cell with errorOnFailed=true. When
    // several haulers (pawns or mechs) race for the same stack or cell, the
    // loser fails CanReserve, and ReservationManager logs a full multi-line
    // "Could not reserve ... Existing reservers: ..." error per attempt. The
    // failed StartJob just makes the pawn pick another task, so the log is pure
    // spam. Mute the error only for pawns currently running PUAaH's driver;
    // vanilla failures still log.
    public static class PickUpAndHaulReserveSpamPatches
    {
        private static readonly Type PuaahDriverType =
            AccessTools.TypeByName("PickUpAndHaul.JobDriver_HaulToInventory");

        public static bool LogCouldNotReserveError_Prefix(Pawn claimant)
        {
            // prefix param name "claimant" matches the private target's signature
            return claimant?.jobs?.curDriver == null
                || PuaahDriverType == null
                || claimant.jobs.curDriver.GetType() != PuaahDriverType;
        }
    }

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

    // =====================================================================
    // Feature 10: mortars cool down while unmanned
    // =====================================================================
    // Vanilla Building_TurretGun.Tick only decrements burstCooldownTicksLeft
    // inside the Active && (mannableComp == null || MannedNow) branch
    // (Building_TurretGun.cs:298-335), so once the gunner walks away the
    // mortar's cooldown freezes at whatever it was. Postfix: when a mortar is
    // not manned, keep ticking the cooldown down at the vanilla rate (1 tick
    // per tick). Unmanned mortars can't fire anyway, so this only ever makes
    // the "CanFireIn" counter move; manned/auto turrets are left to vanilla.
    // burstCooldownTicksLeft is a protected field — Harmony injects it by name.
    public static class MortarIdleCooldownPatches
    {
        // protected field; the workshop 0Harmony build does NOT resolve target
        // fields by name in patch signatures ("Parameter not found"), so use a
        // compiled FieldRef instead of a `ref int` postfix parameter.
        private static readonly AccessTools.FieldRef<Building_TurretGun, int> CooldownRef =
            AccessTools.FieldRefAccess<Building_TurretGun, int>("burstCooldownTicksLeft");

        private static bool Enabled => IliyianCustomModMod.Settings?.MortarIdleCooldown != false;

        public static void Tick_Postfix(Building_TurretGun __instance)
        {
            if (!Enabled || __instance == null || !__instance.Spawned || !__instance.def.building.IsMortar)
                return;
            ref int cooldown = ref CooldownRef(__instance);
            if (cooldown <= 0)
                return;
            CompMannable mannable = __instance.GetComp<CompMannable>();
            if (mannable != null && mannable.MannedNow)
                return; // manned: vanilla Tick already decremented this tick
            cooldown--;
        }
    }

    // =====================================================================
    // Mod settings
    // =====================================================================
    public class IliyianCustomModMod : Mod
    {
        private IliyianCustomModSettings settings;

        public static IliyianCustomModSettings Settings =>
            LoadedModManager.GetMod<IliyianCustomModMod>()?.settings;

        public IliyianCustomModMod(ModContentPack content) : base(content)
        {
            settings = GetSettings<IliyianCustomModSettings>();
        }

        public override string SettingsCategory() => "Iliyian Custom Mod";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            var listing = new Listing_Standard();
            listing.Begin(inRect);

            HeadgearMode old = settings.HeadgearMode;
            listing.Label("鼠族头部装备显示模式 (对所有人形种族生效):");
            if (listing.RadioButton("只显示装备 (原版默认: 装备遮住头发)", settings.HeadgearMode == HeadgearMode.GearOnly))
                settings.HeadgearMode = HeadgearMode.GearOnly;
            if (listing.RadioButton("不显示装备, 正常显示头发", settings.HeadgearMode == HeadgearMode.HideHeadgear))
                settings.HeadgearMode = HeadgearMode.HideHeadgear;
            if (listing.RadioButton("装备和头发同时显示", settings.HeadgearMode == HeadgearMode.ShowBoth))
                settings.HeadgearMode = HeadgearMode.ShowBoth;
            if (settings.HeadgearMode != old)
                HeadgearRenderPatches.RefreshAllPawnCaches();

            listing.Gap(8f);
            listing.CheckboxLabeled("取消机械师对机械体的征召区域限制 (原版 24.9 格指挥圈)", ref settings.UnlimitedMechControlRange);

            listing.Gap(8f);
            listing.CheckboxLabeled("迫击炮自然冷却 (无人操作时冷却时间继续降低)", ref settings.MortarIdleCooldown);

            listing.Gap(8f);
            listing.CheckboxLabeled("畜栏门防堵 (睡觉/倒下的动物和畜栏内的物品尸体不再卡住关门)", ref settings.PenDoorCloseFix);

            listing.Gap(8f);
            listing.Label("提示: 机械师选中后可用「编辑机械带宽」gizmo 直接改带宽。");

            listing.End();
            base.DoSettingsWindowContents(inRect);
        }
    }

    public class IliyianCustomModSettings : ModSettings
    {
        public HeadgearMode HeadgearMode = HeadgearMode.GearOnly;
        public bool UnlimitedMechControlRange = false;
        public bool MortarIdleCooldown = true;
        public bool PenDoorCloseFix = true;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref HeadgearMode, "headgearMode", HeadgearMode.GearOnly);
            Scribe_Values.Look(ref UnlimitedMechControlRange, "unlimitedMechControlRange", false);
            Scribe_Values.Look(ref MortarIdleCooldown, "mortarIdleCooldown", true);
            Scribe_Values.Look(ref PenDoorCloseFix, "penDoorCloseFix", true);
        }
    }
}
