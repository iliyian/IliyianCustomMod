using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace IliyianCustomMod
{
    // =====================================================================
    // Feature 13: in-place material replacement for the same building
    // =====================================================================
    // Replace-Stuff-style: placing a blueprint of the same building def with a
    // different stuff (e.g. wooden wall -> stone wall) on top of an existing
    // building now works and, on completion, swaps the existing building's
    // stuff in place instead of deconstructing and rebuilding:
    //  - the old building stays spawned the whole time (walls keep rooms
    //    enclosed and freezers cold, workbenches keep bills/settings/storage)
    //  - a normal blueprint/frame runs on the same cells (so new material is
    //    hauled and construction work is done as usual)
    //  - at Frame.CompleteConstruction the frame materials are consumed, the
    //    old building gets SetStuffDirect(newStuff), stat caches are cleared,
    //    HP is refreshed, quality is rerolled, and part of the old material is
    //    refunded (same fraction as a deconstruct, usually 75%).
    // Vanilla 1.7 only allows such replacement when both defs share a
    // replaceTags entry and deconstructs the old building first via
    // WorkGiver_DeconstructForBlueprint. We extend it to same-def different-
    // stuff swaps and keep the old building alive until completion.
    public static class InPlaceMaterialReplacePatches
    {
        private static bool Enabled => IliyianCustomModMod.Settings?.InPlaceMaterialReplace != false;

        private static readonly FieldInfo StatWorkerIntField = AccessTools.Field(typeof(StatDef), "workerInt");
        private static readonly FieldInfo TempStatCacheField = AccessTools.Field(typeof(StatWorker), "temporaryStatCache");
        private static readonly FieldInfo ImmutableStatCacheField = AccessTools.Field(typeof(StatWorker), "immutableStatCache");

        private static ThingDef TargetBuildingDef(Thing constructible)
        {
            return constructible?.def?.entityDefToBuild as ThingDef;
        }

        private static ThingDef TargetStuff(Thing constructible)
        {
            if (constructible is Blueprint bp)
                return bp.EntityToBuildStuff();
            if (constructible is Frame frame)
                return frame.Stuff;
            return null;
        }

        // True when "constructible" is a blueprint/frame building the same def
        // as the already-spawned building "other", but with a different stuff.
        private static bool IsSameDefStuffReplacement(Thing constructible, Thing other)
        {
            if (!(constructible is Blueprint) && !(constructible is Frame))
                return false;
            if (!(other is Building))
                return false;
            ThingDef target = TargetBuildingDef(constructible);
            if (target == null || other.def != target)
                return false;
            ThingDef stuff = TargetStuff(constructible);
            return stuff != null && other.Stuff != stuff;
        }

        // 1) Allow placing the blueprint over the existing building.
        // GenConstruct.CanReplace(placing, existing, placingStuff, existingStuff)
        public static void CanReplace_Postfix(BuildableDef placing, BuildableDef existing, ThingDef placingStuff, ThingDef existingStuff, ref bool __result)
        {
            if (__result || !Enabled)
                return;
            if (!(placing is ThingDef p) || !(existing is ThingDef e))
                return;
            // Only the "real building def vs real building def" pair. Do not
            // extend vanilla logic for blueprint/frame defs (their Stuff is not
            // the material to compare and overlapping blueprints/frames would
            // otherwise be allowed in edge cases).
            if (p.IsBlueprint || p.IsFrame || e.IsBlueprint || e.IsFrame)
                return;
            if (placingStuff == null || existingStuff == null || placingStuff == existingStuff)
                return;
            if (GenConstruct.BuiltDefOf(p) != GenConstruct.BuiltDefOf(e))
                return;
            if (!p.MadeFromStuff)
                return;
            __result = true;
        }

        // 2) When the blueprint turns into a Frame (Blueprint.TryReplaceWithSolidThing
        // and GenSpawn.Spawn), vanilla wipes the old same-def building; keep it.
        public static void SpawningWipes_Postfix(BuildableDef newEntDef, BuildableDef oldEntDef, ref bool __result)
        {
            if (!__result || !Enabled)
                return;
            if (!(newEntDef is ThingDef nd) || !nd.IsFrame)
                return;
            if (!(oldEntDef is ThingDef od) || od.IsBlueprint || od.IsFrame)
                return;
            if (GenConstruct.BuiltDefOf(nd) != od)
                return;
            __result = false;
        }

        // 3) The old building must not count as blocking the blueprint/frame
        // (delivery, finish-frame, FirstBlockingThing all go through here).
        public static void BlocksConstruction_Postfix(Thing constructible, Thing t, ref bool __result)
        {
            if (!__result || !Enabled)
                return;
            if (IsSameDefStuffReplacement(constructible, t))
                __result = false;
        }

        // 4) Stop vanilla replacement deconstruction: WorkGiver_DeconstructForBlueprint
        // would otherwise tear down the old building while our blueprint exists.
        public static bool HasJobOnThing_Prefix(Pawn pawn, Thing t, bool forced, ref bool __result)
        {
            if (!Enabled || pawn == null || !(t is Building b))
                return true;
            Map map = pawn.Map;
            if (map == null)
                return true;
            List<Blueprint> blueprints = map.blueprintGrid[b.Position];
            if (blueprints == null)
                return true;
            for (int i = 0; i < blueprints.Count; i++)
            {
                if (blueprints[i] is Blueprint_Build bp
                    && bp.Faction == pawn.Faction
                    && bp.EntityToBuild() == b.def
                    && bp.EntityToBuildStuff() != b.Stuff)
                {
                    __result = false;
                    return false;
                }
            }
            return true;
        }

        // 5) On completion, swap stuff on the old building instead of spawning
        // a new building (and wiping the old one).
        public static bool CompleteConstruction_Prefix(Frame __instance, Pawn worker)
        {
            if (!Enabled || __instance == null || __instance.Stuff == null)
                return true;
            ThingDef target = __instance.def.entityDefToBuild as ThingDef;
            if (target == null)
                return true;
            Building old = FindReplaceTarget(__instance, target);
            if (old == null)
                return true; // old building gone: fall back to vanilla behaviour
            FinishInPlaceReplace(__instance, old, worker);
            return false;
        }

        private static Building FindReplaceTarget(Frame frame, ThingDef target)
        {
            Map map = frame.Map;
            if (map == null)
                return null;
            foreach (IntVec3 cell in frame.OccupiedRect())
            {
                List<Thing> things = map.thingGrid.ThingsListAt(cell);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is Building b && b != frame && b.def == target
                        && b.Spawned && !b.Destroyed)
                    {
                        return b;
                    }
                }
            }
            return null;
        }

        private static void FinishInPlaceReplace(Frame frame, Building old, Pawn worker)
        {
            Map map = frame.Map;
            ThingDef newStuff = frame.Stuff;
            bool wasSelected = Find.Selector.IsSelected(frame);

            // Refund part of the old material the same way a deconstruct would
            // (resourcesFractionWhenDeconstructed, 75% by default).
            if (old.Stuff != newStuff)
            {
                DropOldStuffRefund(old);

                // Mutate the existing building: def is unchanged, so bills, storage
                // settings, comps, room enclosure and faction are all preserved.
                old.SetStuffDirect(newStuff);
                RemoveFromStatWorkerCaches(old);
                old.HitPoints = old.MaxHitPoints;
                old.Notify_ColorChanged();

                CompQuality quality = old.TryGetComp<CompQuality>();
                if (quality != null && worker != null)
                {
                    quality.SetQuality(QualityUtility.GenerateQualityCreatedByPawn(worker, SkillDefOf.Construction), ArtGenerationContext.Colony);
                    QualityUtility.SendCraftNotification(old, worker);
                }
            }

            frame.resourceContainer?.ClearAndDestroyContents();
            frame.Destroy(DestroyMode.Vanish);

            if (worker != null)
            {
                worker.records.Increment(RecordDefOf.ThingsConstructed);
                worker.records.Increment(RecordDefOf.ThingsDeconstructed);
            }
            if (map != null && SoundDefOf.Building_Complete != null)
                SoundDefOf.Building_Complete.PlayOneShot(new TargetInfo(old.Position, map));
            if (wasSelected)
                Find.Selector.Select(old, playSound: false, forceDesignatorDeselect: false);
        }

        private static void DropOldStuffRefund(Thing old)
        {
            if (Current.ProgramState != ProgramState.Playing || old.Stuff == null)
                return;
            if (!GenLeaving.CanBuildingLeaveResources(old, DestroyMode.Deconstruct))
                return;
            int total = 0;
            List<ThingDefCountClass> cost = old.def.CostListAdjusted(old.Stuff);
            if (cost != null)
            {
                for (int i = 0; i < cost.Count; i++)
                {
                    if (cost[i].thingDef == old.Stuff)
                        total += cost[i].count;
                }
            }
            if (total <= 0)
                total = Mathf.Max(1, Mathf.RoundToInt((float)old.def.costStuffCount / old.Stuff.VolumePerUnit));
            int refund = Mathf.Min(GenMath.RoundRandom((float)total * old.def.resourcesFractionWhenDeconstructed), total);
            if (refund <= 0)
                return;
            Thing mat = ThingMaker.MakeThing(old.Stuff, null);
            mat.stackCount = refund;
            GenDrop.TryDropSpawn(mat, old.Position, old.Map, ThingPlaceMode.Near, out Thing _);
        }

        private static void RemoveFromStatWorkerCaches(Thing thing)
        {
            if (StatWorkerIntField == null || TempStatCacheField == null)
                return;
            foreach (StatDef def in DefDatabase<StatDef>.AllDefsListForReading)
            {
                StatWorker sw = StatWorkerIntField.GetValue(def) as StatWorker;
                if (sw == null)
                    continue;
                TryRemove(TempStatCacheField.GetValue(sw), thing);
                TryRemove(ImmutableStatCacheField?.GetValue(sw), thing);
            }
        }

        private static void TryRemove(object cache, Thing thing)
        {
            if (cache is IDictionary dict)
                dict.Remove(thing);
        }
    }
}
