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
    // Mod settings
    // =====================================================================
    public class IliyianCustomModMod : Mod
    {
        private IliyianCustomModSettings settings;

        public static IliyianCustomModSettings Settings =>
            LoadedModManager.GetMod<IliyianCustomModMod>()?.settings;

        public IliyianCustomModMod(ModContentPack content) : base(content)
        {
            settings = GetSettings<IliyianCustomModSettings>();
        }

        public override string SettingsCategory() => "Iliyian Custom Mod";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            var listing = new Listing_Standard();
            listing.Begin(inRect);

            HeadgearMode old = settings.HeadgearMode;
            listing.Label("鼠族头部装备显示模式 (对所有人形种族生效):");
            if (listing.RadioButton("只显示装备 (原版默认: 装备遮住头发)", settings.HeadgearMode == HeadgearMode.GearOnly))
                settings.HeadgearMode = HeadgearMode.GearOnly;
            if (listing.RadioButton("不显示装备, 正常显示头发", settings.HeadgearMode == HeadgearMode.HideHeadgear))
                settings.HeadgearMode = HeadgearMode.HideHeadgear;
            if (listing.RadioButton("装备和头发同时显示", settings.HeadgearMode == HeadgearMode.ShowBoth))
                settings.HeadgearMode = HeadgearMode.ShowBoth;
            if (settings.HeadgearMode != old)
                HeadgearRenderPatches.RefreshAllPawnCaches();

            listing.Gap(8f);
            listing.CheckboxLabeled("取消机械师对机械体的征召区域限制 (原版 24.9 格指挥圈)", ref settings.UnlimitedMechControlRange);

            listing.Gap(8f);
            listing.CheckboxLabeled("迫击炮自然冷却 (无人操作时冷却时间继续降低)", ref settings.MortarIdleCooldown);

            listing.Gap(8f);
            listing.CheckboxLabeled("畜栏门防堵 (睡觉/倒下的动物和畜栏内的物品尸体不再卡住关门)", ref settings.PenDoorCloseFix);

            listing.Gap(8f);
            listing.CheckboxLabeled("动物可同格睡觉 (多只动物可睡在同一格, 避免拥挤畜栏找不到休息位置而精疲力竭)", ref settings.AnimalShareSleepSpots);

            listing.Gap(8f);
            listing.CheckboxLabeled("取消武器/盾牌握持不兼容 (如鼠族塔盾可同时装备双手武器; 需 NewRatkin)", ref settings.CancelWeaponGripIncompatibility);

            listing.Gap(8f);
            listing.CheckboxLabeled("原地替换建筑材料 (同种建筑换材料时直接原地改造, 不拆毁重建, 保留内部状态)", ref settings.InPlaceMaterialReplace);

            listing.Gap(8f);
            listing.CheckboxLabeled("记住资源栏分类展开/折叠状态 (按存档保存, 重开游戏不再重置)", ref settings.RememberResourceReadoutState);

            listing.Gap(8f);
            listing.CheckboxLabeled("管制区域一键全体设置 (在管制/机械族/动物列表上方加一行全体区域按钮)", ref settings.BulkAllowedAreaRow);

            listing.Gap(8f);
            listing.Label("提示: 机械师选中后可用「编辑机械带宽」gizmo 直接改带宽。");

            listing.End();
            base.DoSettingsWindowContents(inRect);
        }
    }

    public class IliyianCustomModSettings : ModSettings
    {
        public HeadgearMode HeadgearMode = HeadgearMode.GearOnly;
        public bool UnlimitedMechControlRange = false;
        public bool MortarIdleCooldown = true;
        public bool PenDoorCloseFix = true;
        public bool AnimalShareSleepSpots = true;
        public bool CancelWeaponGripIncompatibility = true;
        public bool InPlaceMaterialReplace = true;
        public bool RememberResourceReadoutState = true;
        public bool BulkAllowedAreaRow = true;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref HeadgearMode, "headgearMode", HeadgearMode.GearOnly);
            Scribe_Values.Look(ref UnlimitedMechControlRange, "unlimitedMechControlRange", false);
            Scribe_Values.Look(ref MortarIdleCooldown, "mortarIdleCooldown", true);
            Scribe_Values.Look(ref PenDoorCloseFix, "penDoorCloseFix", true);
            Scribe_Values.Look(ref AnimalShareSleepSpots, "animalShareSleepSpots", true);
            Scribe_Values.Look(ref CancelWeaponGripIncompatibility, "cancelWeaponGripIncompatibility", true);
            Scribe_Values.Look(ref InPlaceMaterialReplace, "inPlaceMaterialReplace", true);
            Scribe_Values.Look(ref RememberResourceReadoutState, "rememberResourceReadoutState", true);
            Scribe_Values.Look(ref BulkAllowedAreaRow, "bulkAllowedAreaRow", true);
        }
    }
}
