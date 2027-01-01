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
}
