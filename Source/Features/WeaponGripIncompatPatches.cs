using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace IliyianCustomMod
{
    // =====================================================================
    // Feature 12: cancel NewRatkin shield/weapon grip incompatibility
    // =====================================================================
    // NewRatkin adds weapon grip types (OneHand/TwoHand/Special) and shield
    // apparel comps (CompGripTypeFilter, e.g. the Ratkin tower shield only
    // allows OneHand). Both the EquipmentUtility.CanEquip postfix and
    // CompGripTypeFilter.Notify_Equipped (drops the incompatible weapon) call
    // CompGripTypeFilter.TryIsWeaponAllowed(ThingDef, out string). Forcing
    // that single method to return true lifts every grip incompatibility at
    // once (e.g. Ratkin charge rifle + tower shield), while grip types still
    // show in the info card. Only patched when NewRatkin is loaded.
    public static class WeaponGripIncompatPatches
    {
        private static bool Enabled => IliyianCustomModMod.Settings?.CancelWeaponGripIncompatibility != false;

        // CompGripTypeFilter.TryIsWeaponAllowed(ThingDef weaponDef, out string reason)
        // Callers only inspect "reason" when the result is false, and .NET
        // zero-initializes the out local, so skipping the original is safe.
        public static bool TryIsWeaponAllowed_Prefix(ref bool __result)
        {
            if (!Enabled)
                return true;
            __result = true;
            return false;
        }
    }
}
