using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

// Roof and wall props on mod building styles come from mods. The game fills every SG_Roof and SG_Facade anchor with a
// random prop of the lot's estate, its own antennas, air-conditioning units and tanks included, which clash with (and
// poke through) a pack's roofs and walls. On a lot drawn in a mod style Cityworks swaps such a game prop for a mod prop
// of the same kind that fits the same slot (same estate, no bigger, house-only rules kept), picked from the prop's
// position so it stays the same on every load. With no mod prop that fits, the spot stays empty. A spot the game has
// no prop for at all (it would place its cardboard placeholder box) stays empty on every lot.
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

        // the kind of spot a game prop fills here: up on the building (above the lot's ground) a prop that may go on roofs
        // is a roof prop, else one that may go on walls a wall prop (air-conditioning units list several kinds); on the
        // ground, and on balconies, the game's props stay
        static PropType? KindAt(PropDefinition d, bool up)
        {
            if (d.propTypes == null) return null;
            if (d.propTypes.Contains(PropType.Roof) && (up || d.propTypes.TrueForAll(t => t == PropType.Roof))) return PropType.Roof;
            if (d.propTypes.Contains(PropType.Facade) && (up || d.propTypes.TrueForAll(t => t == PropType.Facade))) return PropType.Facade;
            return null;
        }

        static bool ModStyle(LotUnit lu)
        {
            if (lu?.data?.set == null) return false;
            Set[] sets = Assets._.GetBuildingSets(lu)?.lod0Sets;
            return sets != null && lu.data.set[0] < sets.Length && sets[lu.data.set[0]] != null && !string.IsNullOrEmpty(sets[lu.data.set[0]].contentID);
        }

        // false: leave the spot empty
        public static bool Swap(LotUnit lu, ref GameObject prop, ref Matrix4x4 matrix, int propSize)
        {
            if (prop != null && prop == PropsLibrary._?.PropMissing) return false;   // the game found no prop for the spot (pack houses have roof spots its small homes lack): no cardboard box
            if (prop == null || !ModStyle(lu)) return true;
            Index();
            if (modProps.Contains(prop) || !defs.TryGetValue(prop, out PropDefinition had)) return true;
            PropType? kind = KindAt(had, matrix.m13 > lu.data.height + 2.5f);
            if (kind == null) return true;
            if (!had.propTypes.TrueForAll(t => t == kind.Value)) return false;     // it may stand on a balcony as well: a swap could put a roof prop there
            var fits = new List<PropDefinition>();
            foreach (PropDefinition d in SGModManager.ProceduralProps)
                if (d?.prefab != null && d.propTypes != null && d.propTypes.Contains(kind.Value) && d.propSize <= Math.Max(propSize, had.propSize)
                    && d.suitableEstates != null && d.suitableEstates.Contains(lu.estate) && (lu.isHouse || !d.houseOnly)) fits.Add(d);
            if (fits.Count == 0) return false;
            // undo the old prefab's own offset, then place the new one the way VPIGPropManager.Matrix does
            Transform t = prop.transform;
            Quaternion rot = matrix.rotation * Quaternion.Inverse(t.localRotation);
            Vector3 pos = (Vector3)matrix.GetColumn(3) - rot * t.localPosition;
            int pick = (int)((uint)(Mathf.RoundToInt(pos.x * 10f) * 73856093 ^ Mathf.RoundToInt(pos.z * 10f) * 19349663) % (uint)fits.Count);
            prop = fits[pick].prefab;
            matrix = VPIGPropManager.Matrix(prop, pos, rot);
            return true;
        }
    }

    [HarmonyPatch(typeof(LotProping), "PlaceProp")]
    static class RoofPropsPlacePatch
    {
        static bool Prefix(LotUnit lu, ref GameObject prop, ref Matrix4x4 matrix, int propSize)
        {
            try { return RoofProps.Swap(lu, ref prop, ref matrix, propSize); }
            catch (Exception e) { CityworksMod.Instance.LogError("Roof props: " + e); return true; }
        }
    }
}
