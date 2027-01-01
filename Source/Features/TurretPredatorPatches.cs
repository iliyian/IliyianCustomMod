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
}
