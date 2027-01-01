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
}
