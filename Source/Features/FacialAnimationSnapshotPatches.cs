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
    // Feature 6: FacialAnimation statue-snapshot crash fix
    // =====================================================================
    // FacialAnimation patches CompStatue.CreateSnapshotOfPawn_HookForMods and
    // stores every IFacialAnimationController comp in a Dictionary via
    // Dictionary.Add, keyed by the comp's type full name. Pawns that carry the
    // same controller comp twice (e.g. Ratkin leaders get a second
    // HeadControllerComp from fxz.Ratkin.FacialAnimation) make the second Add
    // throw, which aborts trader-stock generation with
    // "An item with the same key has already been added".
    // We MUST run before FA's prefix (Priority.High; both are registered at
    // default priority and FA's mod ctor runs earlier, so FA would otherwise
    // execute first and throw before we get a chance): with unique controllers we do nothing; when a
    // duplicate exists we replicate FA's write using indexer overwrite (first
    // comp wins, matching how FA's restore hook reads the data back as
    // ExposableString) and skip FA's original prefix.
    public static class FacialAnimationSnapshotPatches
    {
        private static readonly Type FaControllerType = AccessTools.TypeByName("FacialAnimation.IFacialAnimationController");
        private static readonly PropertyInfo FaceTypeDefNameProp = FaControllerType?.GetProperty("FaceTypeDefName");
        private static readonly ConstructorInfo ExposableStringCtor =
            AccessTools.TypeByName("FacialAnimation.HarmonyPatches+ExposableString")?.GetConstructor(new[] { typeof(string) });

        [HarmonyPriority(Priority.High)]
        public static bool CreateSnapshotOfPawn_HookForMods_Prefix(Pawn p, Dictionary<string, object> dictToStoreDataIn)
        {
            if (p?.AllComps == null || dictToStoreDataIn == null || FaceTypeDefNameProp == null || ExposableStringCtor == null)
                return true;

            HashSet<string> seen = null;
            foreach (ThingComp comp in p.AllComps)
            {
                if (comp == null || !FaControllerType.IsInstanceOfType(comp))
                    continue;
                seen ??= new HashSet<string>();
                if (!seen.Add(comp.GetType().FullName))
                {
                    // duplicate controller comps: rewrite the same data FA's
                    // prefix would have written, minus the crashing Add
                    foreach (ThingComp c in p.AllComps)
                    {
                        if (c == null || !FaControllerType.IsInstanceOfType(c))
                            continue;
                        if (FaceTypeDefNameProp.GetValue(c) is string faceDef && !string.IsNullOrWhiteSpace(faceDef))
                            dictToStoreDataIn[c.GetType().FullName] = ExposableStringCtor.Invoke(new object[] { faceDef });
                    }
                    return false;
                }
            }
            return true;
        }
    }
}
