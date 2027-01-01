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
}
