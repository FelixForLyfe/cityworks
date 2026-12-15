using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

// Underground garage entrances for mod building styles. The game already has underground parking (the zoning panel's
// toggle, LotData.booleans[1]; automatic from 10 floors): cars drive to the first building tile of the entrance column
// and vanish, and come back out there. Its entrance block is drawn with the building's own texture sheet, which on a mod
// style paints it with the mod's facade texture, so for mod styles Cityworks skips it and puts a garage portal
// (garage.png, 4.4 x 3.0 m, 0.15 m proud) on that tile's street wall instead; the cars drive into its dark opening.
namespace Cityworks
{
    internal static class Garages
    {
        const float W = 4.4f, H = 3.0f, D = 0.15f;
        static readonly Dictionary<LotUnit, GameObject> shown = new();
        static Material material;

        public static void Reset() => shown.Clear();

        // The material the game gives mod props on ordinary renderers (SGModPropAtlas.PreviewMaterial, internal to the
        // game): a placeable prop's material with our maps. Building materials only draw through the building renderer.
        public static Material PropMaterial(string name, Texture2D albedo)
        {
            Material template = Assets._.Props0;
            foreach (PropDefinition p in PropsLibrary._ != null ? PropsLibrary._.allProps : Assets._.GetComponent<PropsLibrary>().allProps)
                if (p.playerBuildable && !p.prefab.scene.IsValid() && p.prefab.TryGetComponent<MeshRenderer>(out var mr)) { template = mr.sharedMaterial; break; }
            var m = new Material(template) { name = name };
            m.SetTexture("_AlbedoMap", albedo);
            m.SetTexture("_NormalMap", Texture2D.normalTexture);
            m.SetTexture("_MaskMap", SGModBuildingCategory.NeutralMask());
            foreach (string map in new[] { "_AlbedoMap", "_NormalMap", "_MaskMap" }) { m.SetTextureScale(map, Vector2.one); m.SetTextureOffset(map, Vector2.zero); }
            return m;
        }

        public static void Init(string folder)
        {
            if (material == null)
            {
                Texture2D tex = SGModAPI.LoadTexture(Path.Combine(folder, "garage.png"));
                if (tex == null) { CityworksMod.Instance.LogWarning("garage.png missing: game's own garage entrances."); return; }
                material = PropMaterial("Cityworks garage", tex);
            }
            foreach (LotUnit lu in LotManager.lots) Refresh(lu);
        }

        public static bool Ours(LotUnit lu)
        {
            if (material == null || lu == null || lu.data == null || lu.data.set == null) return false;
            Set[] sets = Assets._.GetBuildingSets(lu)?.lod0Sets;
            return sets != null && lu.data.set[0] < sets.Length && sets[lu.data.set[0]] != null && !string.IsNullOrEmpty(sets[lu.data.set[0]].contentID);
        }

        public static void Remove(LotUnit lu)
        {
            if (lu != null && shown.TryGetValue(lu, out GameObject go) && go != null) UnityEngine.Object.Destroy(go);
            if (lu != null) shown.Remove(lu);
        }

        // Draw (or redraw) a lot's portal: after its construction and on city load, once its height is final
        public static void Refresh(LotUnit lu)
        {
            Remove(lu);
            if (lu == null || lu.data == null || !lu.RequireUndergroundParking() || !Ours(lu)) return;
            LotTile tile = default; bool found = false;
            for (int z = 0; z < lu.data.zSize && !found; z++)
            {
                LotTile t = lu.GetTileAt(lu.data.entranceX.Item1, z);
                if (t.exists && t.type == 0) { tile = t; found = true; }
            }
            if (!found) return;
            Vector3 inward = lu.data.moveZ; inward.y = 0;
            if (inward.sqrMagnitude < 1e-6f) return;
            inward.Normalize();
            Vector3 f = -inward;                                                       // Out of the wall, to the street
            Vector3 r = Vector3.Cross(Vector3.up, -f);                                 // Right, seen from the street
            Vector3 c = new Vector3(tile.position.x, lu.data.height + LotBuilding.BLOCK_OFFSET, tile.position.z)
                        + f * (LotManager._.cellSize / 2f + 0.005f);                  // Bottom centre, on the wall face
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var tri = new List<int>();
            void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 dd, Vector3 normal, Vector2 u0, Vector2 u1)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(cc); v.Add(dd);
                uv.Add(new Vector2(u0.x, u0.y)); uv.Add(new Vector2(u0.x, u1.y)); uv.Add(new Vector2(u1.x, u1.y)); uv.Add(new Vector2(u1.x, u0.y));
                for (int k = 0; k < 4; k++) n.Add(normal);
                tri.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
            Vector3 L = -r * W / 2, R = r * W / 2, U = Vector3.up * H, F = f * D;
            Vector2 plain0 = new Vector2(0.01f, 0.9f), plain1 = new Vector2(0.02f, 0.95f);   // A patch of bare concrete
            Quad(c + L + F, c + L + U + F, c + R + U + F, c + R + F, f, Vector2.zero, Vector2.one);          // Front: the picture
            Quad(c + R + U + F, c + L + U + F, c + L + U, c + R + U, Vector3.up, plain0, plain1);            // Top
            Quad(c + L, c + L + U, c + L + U + F, c + L + F, -r, plain0, plain1);                            // Sides
            Quad(c + R + F, c + R + U + F, c + R + U, c + R, r, plain0, plain1);
            var mesh = new Mesh { name = "Garage L" + lu.data.lotIndex };
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetNormals(n); mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            var go = new GameObject("Cityworks garage L" + lu.data.lotIndex);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = material; mr.shadowCastingMode = ShadowCastingMode.On;
            var lod = go.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(0.004f, new Renderer[] { mr }) });
            lod.RecalculateBounds();
            shown[lu] = go;
        }
    }

    // The game's entrance block: skipped for mod styles (its barrier gate on the lot edge stays)
    [HarmonyPatch(typeof(LotParking), nameof(LotParking.InstantiateUndergroundEntranceBlock))]
    static class EntranceBlockPatch
    {
        static bool Prefix(LotUnit lu, LotTile lt)
        {
            try
            {
                if (!Garages.Ours(lu)) return true;
                if (lt.z != 0)
                {
                    GameObject gate = UnityEngine.Object.Instantiate(Assets._.GetParkingGate(), lu.data.grid[lt.x, 0].position, lu.data.lotRotation, lu.propParent.transform);
                    lu.propAtlas.Add(gate);
                }
                return false;
            }
            catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); return true; }
        }
    }

    // A lot's old visuals are cleared before every rebuild: its portal goes with them
    [HarmonyPatch(typeof(LotUnit), nameof(LotUnit.ClearPreviousLotVisuals))]
    static class ClearVisualsPatch
    {
        static void Postfix(LotUnit __instance)
        {
            try { Garages.Remove(__instance); } catch (Exception e) { CityworksMod.Instance.LogError(e.ToString()); }
        }
    }
}
