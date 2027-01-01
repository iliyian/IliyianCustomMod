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
}
