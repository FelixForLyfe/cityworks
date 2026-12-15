using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

// Roof props on mod building styles come from mods. The game fills every SG_Roof anchor with a random roof prop of
// the lot's estate, its own antennas and units included, which clash with (and poke through) a pack's roofs. On a lot
// drawn in a mod style Cityworks swaps a game roof prop for a mod roof prop that fits the same slot (same estate, no
// bigger, house-only rules kept), picked from the prop's position so it stays the same on every load. With no mod roof
// prop that fits, the game's pick stays.
namespace Cityworks
{
    internal static class RoofProps
    {
        static readonly Dictionary<GameObject, PropDefinition> defs = new Dictionary<GameObject, PropDefinition>();
        static readonly HashSet<GameObject> modProps = new HashSet<GameObject>();
        static int seen = -1;

        static void Index()
        {
            var all = PropsLibrary._?.allProps;
            if (all == null || all.Count == seen) return;
            defs.Clear(); modProps.Clear(); seen = all.Count;
            foreach (PropDefinition d in all) if (d?.prefab != null) defs[d.prefab] = d;
            foreach (PropDefinition d in SGModManager.ProceduralProps) if (d?.prefab != null) modProps.Add(d.prefab);
        }

        static bool IsRoof(PropDefinition d) => d.propTypes != null && d.propTypes.Contains(PropType.Roof);
        // a game prop that only ever sits on roofs: one also used on walls or the ground could be placed as those here
        static bool RoofOnly(PropDefinition d) => IsRoof(d) && d.propTypes.TrueForAll(t => t == PropType.Roof);

        static bool ModStyle(LotUnit lu)
        {
            if (lu?.data?.set == null) return false;
            Set[] sets = Assets._.GetBuildingSets(lu)?.lod0Sets;
            return sets != null && lu.data.set[0] < sets.Length && sets[lu.data.set[0]] != null && !string.IsNullOrEmpty(sets[lu.data.set[0]].contentID);
        }

        public static void Swap(LotUnit lu, ref GameObject prop, ref Matrix4x4 matrix, int propSize)
        {
            if (prop == null || !ModStyle(lu)) return;
            Index();
            if (modProps.Contains(prop) || !defs.TryGetValue(prop, out PropDefinition had) || !RoofOnly(had)) return;
            var fits = new List<PropDefinition>();
            foreach (PropDefinition d in SGModManager.ProceduralProps)
                if (d?.prefab != null && IsRoof(d) && d.propSize <= Math.Max(propSize, had.propSize) && d.suitableEstates != null
                    && d.suitableEstates.Contains(lu.estate) && (lu.isHouse || !d.houseOnly)) fits.Add(d);
            if (fits.Count == 0) return;
            // undo the old prefab's own offset, then place the new one the way VPIGPropManager.Matrix does
            Transform t = prop.transform;
            Quaternion rot = matrix.rotation * Quaternion.Inverse(t.localRotation);
            Vector3 pos = (Vector3)matrix.GetColumn(3) - rot * t.localPosition;
            int pick = (int)((uint)(Mathf.RoundToInt(pos.x * 10f) * 73856093 ^ Mathf.RoundToInt(pos.z * 10f) * 19349663) % (uint)fits.Count);
            prop = fits[pick].prefab;
            matrix = VPIGPropManager.Matrix(prop, pos, rot);
        }
    }

    [HarmonyPatch(typeof(LotProping), "PlaceProp")]
    static class RoofPropsPlacePatch
    {
        static void Prefix(LotUnit lu, ref GameObject prop, ref Matrix4x4 matrix, int propSize)
        {
            try { RoofProps.Swap(lu, ref prop, ref matrix, propSize); }
            catch (Exception e) { CityworksMod.Instance.LogError("Roof props: " + e); }
        }
    }
}
