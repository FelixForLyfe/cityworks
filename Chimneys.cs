using System;
using HarmonyLib;
using UnityEngine;

// Chimney smoke. The game's Smoke draws a full plume from every Smoke marker of a lived-in lot, so every home chimney
// smokes all day and a quiet town reads as an industrial estate. A modern European home chimney is mostly cold; when
// it is used it is a small wood fire. So on homes, shops, offices and civic buildings only about one chimney in six
// smokes (picked from the lot and the chimney's position, so it stays the same chimney across reloads), with the game's
// small grey smoke plume, a wood fire, instead of white vapor. Industry and utilities keep their plumes.
namespace Cityworks
{
    internal static class Chimneys
    {
        internal const int KeepOneIn = 6;
        internal const int FireSpace = 4;   // the game's "4 Small smoke": thin grey wood smoke. A plume added to Smoke.plumes is not drawn (tested 2026-12-14).
        internal static int Kept, Dropped;
        internal static bool Off;                        // the game's own smoke, for comparing
        internal static readonly System.Collections.Generic.List<Vector3> Smoking = new System.Collections.Generic.List<Vector3>();   // where smoke was kept, for checks

        static Smoke tuned;
        /// <summary>Thins the game's small smoke plume once per Smoke instance: as drawn it is a heavy brown plume that sags
        /// onto the street; a living-room fire gives a faint wisp that rises and is gone in a few metres. (Plumes cannot be
        /// added: one past the sixth is not drawn, tested 2026-12-14.)</summary>
        internal static void Tune(Smoke s)
        {
            if (tuned == s || s.plumes.Length < FireSpace) return;
            tuned = s;
            ref var p = ref s.plumes[FireSpace - 1];
            p.color = new Color(0.66f, 0.66f, 0.67f); p.opacity = 0.45f; p.startSize = 0.7f; p.endSize = 4f;
            p.riseSpeed = 1.6f; p.buoyancy = 0.6f; p.lifetime = 8f; p.fadeStart = 0.2f; p.puffs = 14; p.outletPuffs = 0;
            Traverse.Create(s).Method("UploadPlumes").GetValue();
        }

        internal static bool Domestic(LotUnit lu)
        {
            var e = (EstateType)lu.data.estate;
            if (e == EstateType.EDU || e == EstateType.HOS || e == EstateType.POL || e == EstateType.FIR || e == EstateType.REL) return true;
            var rci = EstateUtils.GetRCI(e);
            return rci == RCI.R || rci == RCI.C;
        }

        static uint Hash(int lot, Vector3 p)
        {
            uint h = (uint)lot * 2654435761u ^ (uint)Mathf.RoundToInt(p.x * 4f) * 2246822519u ^ (uint)Mathf.RoundToInt(p.z * 4f) * 3266489917u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return h;
        }

        internal static bool Keep(LotUnit lu, Vector3 position) => Hash(lu.data.lotIndex, position) % KeepOneIn == 0;
    }

    [HarmonyPatch(typeof(Smoke), nameof(Smoke.Register))]
    static class ChimneysRegisterPatch
    {
        static bool Prefix(object owner, Vector3 position, ref int space)
        {
            if (!(owner is LotUnit lu) || lu.data == null || Smoke._ == null || Chimneys.Off || !CwFeatures.On(CwFeatures.Chimneys)) return true;
            try
            {
                if (!Chimneys.Domestic(lu)) return true;
                if (!Chimneys.Keep(lu, position)) { Chimneys.Dropped++; return false; }
                Chimneys.Tune(Smoke._); space = Chimneys.FireSpace; Chimneys.Kept++; Chimneys.Smoking.Add(position);
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Chimneys: " + e); }
            return true;
        }
    }
}
