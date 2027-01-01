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
}
