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
}
