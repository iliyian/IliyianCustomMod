using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace IliyianCustomMod
{
    // =====================================================================
    // Feature 15: one-click bulk allowed-area row above the pawn list
    // =====================================================================
    // Pawn tables that have an allowed-area column (管制 tab
    // PawnTableDefOf.Restrict, 机械族 tab PawnTableDefOf.Mechs, 动物 tab
    // PawnTableDefOf.Animals via AllowedAreaWide) draw one colored selector
    // per area on every pawn row (AreaAllowedGUI.DoAllowedAreaSelectors). This
    // adds a synthetic "全部" row directly below the header containing the
    // same style buttons; clicking or dragging a button assigns that area to
    // every eligible pawn in the table at once.
    //
    // Layout: PawnTable.RecacheIfDirty caches cachedHeaderHeight =
    // CalculateHeaderHeight() (max GetMinHeaderHeight across columns).
    // PawnTableOnGUI paints each column header with a rect of that height and
    // then starts the scroll view at position.y + cachedHeaderHeight.
    //  1) CalculateHeaderHeight postfix adds BulkRowHeight to the cached
    //     header height when the table has an allowed-area column; table
    //     size / scroll viewport follow automatically.
    //  2) PawnTableOnGUI transpiler shrinks the per-column header rect height
    //     back by BulkRowHeight (so every PawnColumnWorker.DoHeader override
    //     paints exactly as vanilla) and inserts DrawBulkRow right before
    //     Widgets.BeginScrollView, filling the reserved band between the
    //     header and the scrolling pawn rows.
    public static class BulkAllowedAreaPatches
    {
        private const int BulkRowHeight = 30;

        private static bool Enabled => IliyianCustomModMod.Settings?.BulkAllowedAreaRow != false;

        private static readonly AccessTools.FieldRef<PawnTable, List<float>> CachedColumnWidthsRef =
            AccessTools.FieldRefAccess<PawnTable, List<float>>("cachedColumnWidths");

        private static bool dragging;

        private static bool HasAreaColumn(PawnTable table)
        {
            if (table == null)
                return false;
            List<PawnColumnDef> columns = table.Columns;
            for (int i = 0; i < columns.Count; i++)
            {
                if (columns[i].Worker is PawnColumnWorker_AllowedArea)
                    return true;
            }
            return false;
        }

        // 1) Reserve BulkRowHeight in the table's cached header height.
        public static void CalculateHeaderHeight_Postfix(PawnTable __instance, ref float __result)
        {
            if (Enabled && HasAreaColumn(__instance))
                __result += BulkRowHeight;
        }

        // Used by the PawnTableOnGUI transpiler for the per-column header rect
        // height: keep the vanilla header height so DoHeader output is unchanged.
        public static int ColumnHeaderHeight(PawnTable table, float cachedHeaderHeight)
        {
            int height = (int)cachedHeaderHeight;
            if (Enabled && HasAreaColumn(table))
                height -= BulkRowHeight;
            return height;
        }

        // 2) PawnTableOnGUI: shrink header rects back and draw the bulk row
        // between the header and the scroll view.
        public static IEnumerable<CodeInstruction> PawnTableOnGUI_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = instructions.ToList();
            FieldInfo cachedHeaderHeightField = AccessTools.Field(typeof(PawnTable), "cachedHeaderHeight");
            MethodInfo columnHeaderHeight = AccessTools.Method(typeof(BulkAllowedAreaPatches), nameof(ColumnHeaderHeight));
            MethodInfo drawBulkRow = AccessTools.Method(typeof(BulkAllowedAreaPatches), nameof(DrawBulkRow));
            MethodInfo beginScrollView = AccessTools.Method(typeof(Widgets), "BeginScrollView");

            // Header rect: new Rect((int)position.x + num2, (int)position.y, num3, (int)cachedHeaderHeight)
            // -> 4th argument becomes ColumnHeaderHeight(this, cachedHeaderHeight).
            List<CodeInstruction> result = new List<CodeInstruction>(list.Count + 8);
            int headerRectPatches = 0;
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction ci = list[i];
                if (ci.opcode == OpCodes.Ldarg_0
                    && i + 4 < list.Count
                    && list[i + 1].opcode == OpCodes.Ldfld && Equals(list[i + 1].operand, cachedHeaderHeightField)
                    && list[i + 2].opcode == OpCodes.Conv_I4
                    && list[i + 3].opcode == OpCodes.Conv_R4
                    && list[i + 4].opcode == OpCodes.Call && IsRectCtor(list[i + 4].operand))
                {
                    CodeInstruction loadTable = new CodeInstruction(OpCodes.Ldarg_0);
                    loadTable.labels.AddRange(ci.labels);
                    loadTable.blocks.AddRange(ci.blocks);
                    result.Add(loadTable);
                    result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                    result.Add(new CodeInstruction(OpCodes.Ldfld, cachedHeaderHeightField));
                    result.Add(new CodeInstruction(OpCodes.Call, columnHeaderHeight));
                    i += 2; // skip original ldarg.0 / ldfld / conv.i4 (conv.r4 + Rect..ctor kept)
                    headerRectPatches++;
                    continue;
                }
                result.Add(ci);
            }
            if (headerRectPatches == 0)
                Log.Warning("[IliyianCustomMod] PawnTableOnGUI transpiler: header rect pattern not found; bulk area row header may overlap.");

            // DrawBulkRow(table, position) right after the viewRect constructor,
            // i.e. immediately before Widgets.BeginScrollView's argument pushes.
            int scrollIndex = result.FindIndex(ci => ci.opcode == OpCodes.Call && Equals(ci.operand, beginScrollView));
            int rectCtorIndex = -1;
            for (int i = scrollIndex - 1; i >= 0; i--)
            {
                if (result[i].opcode == OpCodes.Call && IsRectCtor(result[i].operand))
                {
                    rectCtorIndex = i;
                    break;
                }
            }
            if (scrollIndex >= 0 && rectCtorIndex >= 0)
            {
                result.InsertRange(rectCtorIndex + 1, new[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldarg_1),
                    new CodeInstruction(OpCodes.Call, drawBulkRow),
                });
            }
            else
            {
                Log.Warning("[IliyianCustomMod] PawnTableOnGUI transpiler: BeginScrollView anchor not found; bulk area row not drawn.");
            }
            return result;
        }

        private static bool IsRectCtor(object operand)
        {
            return operand is ConstructorInfo ctor && ctor.DeclaringType == typeof(Rect);
        }

        public static void DrawBulkRow(PawnTable table, Vector2 position)
        {
            if (!Enabled || table == null || Event.current.type == EventType.Layout)
                return;
            List<PawnColumnDef> columns = table.Columns;
            int areaColumnIndex = -1;
            for (int i = 0; i < columns.Count; i++)
            {
                if (columns[i].Worker is PawnColumnWorker_AllowedArea)
                {
                    areaColumnIndex = i;
                    break;
                }
            }
            if (areaColumnIndex < 0)
                return;

            Vector2 size = table.Size;
            float headerHeight = table.HeaderHeight;
            float contentWidth = size.x - 16f;
            float bandY = (int)position.y + (int)headerHeight - BulkRowHeight;
            Rect bandRect = new Rect((int)position.x, bandY, (int)size.x, BulkRowHeight);

            Widgets.DrawLightHighlight(bandRect);
            Color border = new Color(1f, 1f, 1f, 0.2f);
            Widgets.DrawLineHorizontal(bandRect.x, bandRect.y, bandRect.width, border);
            Widgets.DrawLineHorizontal(bandRect.x, bandRect.yMax - 1f, bandRect.width, border);

            List<Pawn> pawns = table.PawnsListForReading;
            List<float> widths = CachedColumnWidthsRef(table);
            int num2 = 0;
            for (int i = 0; i < columns.Count; i++)
            {
                int width = (i == columns.Count - 1)
                    ? (int)(contentWidth - num2)
                    : (i < widths.Count ? (int)widths[i] : 0);
                Rect cell = new Rect((int)position.x + num2, bandY, width, BulkRowHeight);
                if (i == areaColumnIndex)
                    DoMassAreaSelectors(cell, pawns);
                else if (i == 0)
                    DrawBulkRowLabel(cell);
                num2 += width;
            }
        }

        private static void DrawBulkRowLabel(Rect cell)
        {
            Text.Anchor = TextAnchor.MiddleLeft;
            Text.Font = GameFont.Small;
            GUI.color = Color.white;
            Widgets.Label(cell.ContractedBy(6f, 0f), "全部");
            Text.Anchor = TextAnchor.UpperLeft;
            TooltipHandler.TipRegion(cell, "点击或拖动右侧的区域按钮，一键设置列表中全部可分配单位的管制区域。");
        }

        private static bool IsAreaEditable(Pawn pawn)
        {
            if (pawn == null || pawn.Faction != Faction.OfPlayer)
                return false;
            if (pawn.IsMutant && !pawn.mutant.Def.respectsAllowedArea)
                return false;
            if (pawn.RaceProps.IsMechanoid && pawn.GetOverseer() == null)
                return false;
            return pawn.playerSettings != null && pawn.playerSettings.SupportsAllowedAreas;
        }

        // Same layout as AreaAllowedGUI.DoAllowedAreaSelectors(rect, pawn).
        private static void DoMassAreaSelectors(Rect rect, List<Pawn> pawns)
        {
            if (Find.CurrentMap == null)
                return;
            List<Area> allAreas = Find.CurrentMap.areaManager.AllAreas;
            int count = 1;
            for (int i = 0; i < allAreas.Count; i++)
            {
                if (allAreas[i].AssignableAsAllowed())
                    count++;
            }
            float width = rect.width / (float)count;
            Text.WordWrap = false;
            Text.Font = GameFont.Tiny;
            DoMassAreaSelector(new Rect(rect.x, rect.y, width, rect.height), pawns, null);
            int index = 1;
            for (int j = 0; j < allAreas.Count; j++)
            {
                if (allAreas[j].AssignableAsAllowed())
                {
                    DoMassAreaSelector(new Rect(rect.x + index * width, rect.y, width, rect.height), pawns, allAreas[j]);
                    index++;
                }
            }
            Text.WordWrap = true;
            Text.Font = GameFont.Small;
        }

        private static void DoMassAreaSelector(Rect rect, List<Pawn> pawns, Area area)
        {
            MouseoverSounds.DoRegion(rect);
            rect = rect.ContractedBy(1f);
            GUI.DrawTexture(rect, area != null ? area.ColorTexture : BaseContent.GreyTex);
            Text.Anchor = TextAnchor.MiddleLeft;
            string text = AreaUtility.AreaAllowedLabel_Area(area);
            Rect labelRect = rect;
            labelRect.xMin += 3f;
            labelRect.yMin += 2f;
            Widgets.Label(labelRect, text);

            // Highlight when every editable pawn in the table already uses this area.
            bool any = false;
            bool allSame = true;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (!IsAreaEditable(p))
                    continue;
                any = true;
                if (p.playerSettings.AreaRestrictionInPawnCurrentMap != area)
                {
                    allSame = false;
                    break;
                }
            }
            if (any && allSame)
                Widgets.DrawBox(rect, 2);

            if (Event.current.rawType == EventType.MouseUp && Event.current.button == 0)
                dragging = false;
            if (!Input.GetMouseButton(0) && Event.current.type != EventType.MouseDown)
                dragging = false;
            if (Mouse.IsOver(rect))
            {
                area?.MarkForDraw();
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0)
                    dragging = true;
                if (dragging)
                {
                    bool changed = false;
                    for (int i = 0; i < pawns.Count; i++)
                    {
                        Pawn p = pawns[i];
                        if (!IsAreaEditable(p))
                            continue;
                        if (p.playerSettings.AreaRestrictionInPawnCurrentMap != area)
                        {
                            p.playerSettings.AreaRestrictionInPawnCurrentMap = area;
                            changed = true;
                        }
                    }
                    if (changed)
                        SoundDefOf.Designate_DragStandard_Changed_NoCam.PlayOneShotOnCamera();
                }
            }
            Text.Anchor = TextAnchor.UpperLeft;
            TooltipHandler.TipRegion(rect, text + "\n设为列表中全部可分配单位的管制区域");
        }
    }
}
