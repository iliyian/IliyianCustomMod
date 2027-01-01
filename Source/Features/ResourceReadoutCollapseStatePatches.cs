using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace IliyianCustomMod
{
    // =====================================================================
    // Feature 14: remember resource readout category collapse/expand state
    // =====================================================================
    // The vanilla categorized resource readout (left side of the screen) keeps
    // its expand/collapse state in TreeNode.openBits (mask 32, see
    // ResourceReadout.DoReadoutCategorized). Those TreeNodes live on the
    // ThingCategoryDef instances and are rebuilt when defs reload (e.g. game
    // restart), so the state resets every time a save is opened.
    // We record the open/closed state for mask 32 in a GameComponent (saved
    // with the game) whenever the player clicks the open/close widget, and
    // re-apply it to the category TreeNodes on load.
    public static class ResourceReadoutCollapseStatePatches
    {
        // ResourceReadout.DoReadoutCategorized passes this openMask to
        // Listing_ResourceReadout.DoCategory -> Listing_Tree.OpenCloseWidget.
        internal const int ResourceReadoutOpenMask = 32;

        private static bool Enabled => IliyianCustomModMod.Settings?.RememberResourceReadoutState != false;

        // Listing_Tree.OpenCloseWidget(TreeNode node, int indentLevel, int openMask)
        public static void OpenCloseWidget_Postfix(TreeNode node, int openMask, bool __result)
        {
            if (!__result || !Enabled || openMask != ResourceReadoutOpenMask)
                return;
            if (!(node is TreeNode_ThingCategory categoryNode))
                return;
            ThingCategoryDef catDef = categoryNode.catDef;
            if (catDef == null)
                return;
            Game game = Current.Game;
            if (game == null)
                return;
            ResourceReadoutStateComponent comp = game.GetComponent<ResourceReadoutStateComponent>();
            if (comp != null)
                comp.SetExpanded(catDef.defName, node.IsOpen(openMask));
        }

        // Re-apply after defs/tree were rebuilt (e.g. hot reload) while a game
        // with our component is active.
        public static void FinalizeInit_Postfix()
        {
            if (!Enabled || Current.Game == null)
                return;
            ResourceReadoutStateComponent comp = Current.Game.GetComponent<ResourceReadoutStateComponent>();
            if (comp != null)
                ApplyState(comp);
        }

        internal static void ApplyState(ResourceReadoutStateComponent comp)
        {
            if (!Enabled || comp == null)
                return;
            HashSet<string> expanded = new HashSet<string>(comp.expandedCategories ?? new List<string>());
            foreach (ThingCategoryDef catDef in DefDatabase<ThingCategoryDef>.AllDefs)
            {
                TreeNode_ThingCategory treeNode = catDef?.treeNode;
                if (treeNode == null)
                    continue;
                treeNode.SetOpen(ResourceReadoutOpenMask, expanded.Contains(catDef.defName));
            }
        }
    }

    // Persisted with the save (GameComponent is auto-added to saves that
    // don't have it yet by Game.FillComponents).
    public class ResourceReadoutStateComponent : GameComponent
    {
        public List<string> expandedCategories = new List<string>();

        public ResourceReadoutStateComponent(Game game)
        {
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref expandedCategories, "expandedResourceCategories", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (expandedCategories == null)
                    expandedCategories = new List<string>();
                ResourceReadoutCollapseStatePatches.ApplyState(this);
            }
        }

        public override void FinalizeInit()
        {
            base.FinalizeInit();
            ResourceReadoutCollapseStatePatches.ApplyState(this);
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            ResourceReadoutCollapseStatePatches.ApplyState(this);
        }

        public bool IsExpanded(string defName)
        {
            return expandedCategories != null && expandedCategories.Contains(defName);
        }

        public void SetExpanded(string defName, bool expanded)
        {
            if (expandedCategories == null)
                expandedCategories = new List<string>();
            bool has = expandedCategories.Contains(defName);
            if (expanded && !has)
                expandedCategories.Add(defName);
            else if (!expanded && has)
                expandedCategories.Remove(defName);
        }
    }
}
