using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Cityworks
{
    /// <summary>
    /// Every part of a planned landmark's kit is a prop as well: towers, walls, halls and gardens for the player to set
    /// round the landmark by hand. The game draws placed props from the shared Prop_0 sheet only, so these draw
    /// themselves with the landmark's own textures (in the world, as the placing ghost and on the menu card).
    /// </summary>
    internal static class LandmarkProps
    {
        static readonly Dictionary<GameObject, Material> prefabs = new();
        static readonly Dictionary<Mesh, Material> meshes = new();

        internal static bool Ours(GameObject prefab) => prefab != null && prefabs.ContainsKey(prefab);
        internal static Material MaterialOf(GameObject prefab) => prefab != null && prefabs.TryGetValue(prefab, out Material m) ? m : null;
        internal static Material MaterialOf(Mesh mesh) => mesh != null && meshes.TryGetValue(mesh, out Material m) ? m : null;

        internal static void Install(SGModScene scene)
        {
            prefabs.Clear(); meshes.Clear();
            int n = 0;
            foreach (Landmarks.Entry e in Landmarks.All)
            {
                if (!e.Planned) continue;
                Material mat = Landmarks.Material(e); if (mat == null) continue;
                foreach (string f in Directory.GetFiles(e.KitDir, "*.lmk2").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string part = Path.GetFileNameWithoutExtension(f);
                    var plan = new CastlePlanner.Plan();
                    plan.pieces.Add(new CastlePlanner.Piece { name = part, sx = 1f });
                    Mesh mesh = Landmarks.Build(e, plan); mesh.name = e.file.id + " " + part;
                    var go = new GameObject(Label(e, part));
                    go.transform.SetParent(scene.templates, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    var def = new PropDefinition { prefab = go, propSize = 6, playerBuildable = true, suitableEstates = new List<EstateType>(), propTypes = new List<PropType>() };
                    SGModManager.AddProp(e.Token + "/" + part, def, scene);      // the save keeps this id
                    prefabs[go] = mat; meshes[mesh] = mat; n++;
                }
            }
            if (n > 0) CityworksMod.Instance.Log($"Landmark props: {n} kit parts placeable");
        }

        // "round_tower_big" -> "Romanesque Revival Castle: round tower big", "palas_L30_st5" -> "...: palas, 30 m, 5 storeys"
        static string Label(Landmarks.Entry e, string part)
        {
            string s = Regex.Replace(part, @"_(L|W|H)(\d+)", ", $2 m");
            s = Regex.Replace(s, @"_st(\d+)", ", $1 storeys");
            s = Regex.Replace(s, @"_(\d+)x(\d+)", ", $1 x $2 m");
            return (e.file.name ?? e.file.id) + ": " + s.Replace('_', ' ');
        }
    }

    [HarmonyPatch(typeof(SGModCategory), nameof(SGModCategory.EndScene))]
    static class LandmarkPropsInstallPatch
    {
        static void Postfix(SGModCategory __instance, SGModScene scene)
        {
            if (!(__instance is SGModPropCategory)) return;
            try { LandmarkProps.Install(scene); } catch (Exception e) { CityworksMod.Instance.LogError("Landmark props: " + e); }
        }
    }

    // drawn by their own renderer, not as Prop_0 instances
    [HarmonyPatch(typeof(VPIGPropManager), nameof(VPIGPropManager.Register))]
    static class LandmarkPropsDrawPatch
    {
        static bool Prefix(GameObject prefab) => !LandmarkProps.Ours(prefab);
    }

    [HarmonyPatch(typeof(PropTool), nameof(PropTool.SpawnProp))]
    static class LandmarkPropsSpawnPatch
    {
        static void Postfix(GameObject __result)
        {
            Mesh mesh = __result == null ? null : __result.GetComponent<MeshFilter>()?.sharedMesh;
            Material mat = LandmarkProps.MaterialOf(mesh); if (mat == null) return;
            // The game puts placed props on layer 11, which the camera drops past 1000 m; the prop stays there for picking
            // and bulldozing, and a child on the default layer draws it as far as the landmark itself.
            var go = new GameObject("Drawn (Cityworks)", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(__result.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On;
        }
    }

    // the placing ghost wears Prop_0; ours keep their own sheet
    [HarmonyPatch(typeof(PropTool), "PlanProps")]
    static class LandmarkPropsGhostPatch
    {
        static readonly AccessTools.FieldRef<PropTool, List<MeshRenderer>> ghosts = AccessTools.FieldRefAccess<PropTool, List<MeshRenderer>>("ghostRenderers");
        static void Postfix(PropTool __instance)
        {
            foreach (MeshRenderer r in ghosts(__instance))
            {
                Material m = r == null ? null : LandmarkProps.MaterialOf(r.GetComponent<MeshFilter>()?.sharedMesh);
                if (m != null && r.sharedMaterial != m) r.sharedMaterial = m;
            }
        }
    }

    [HarmonyPatch(typeof(UIPreviewGenerator), nameof(UIPreviewGenerator.CapturePreviewCoroutine))]
    static class LandmarkPropsCardPatch
    {
        static void Prefix(Mesh mesh, ref Material material) { Material m = LandmarkProps.MaterialOf(mesh); if (m != null) material = m; }
    }
}
