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
}
