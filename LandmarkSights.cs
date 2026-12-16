using System;
using HarmonyLib;
using UnityEngine;

namespace Cityworks
{
    // A built landmark is a sight. Residents going for a walk or a drive would always take the nearest bench (the game's
    // rule), so a castle among parks saw no one; now some households make a day trip to the nearest landmark in reach
    // instead, and the landmark lifts land value round it the way a fine neighbourhood does, over a wider area.
    internal static class LandmarkSights
    {
        internal const int CarShare = 20;             // percent of car outings (shopping trips) that go to a sight in reach instead
        internal const int TripShare = 30;            // percent of households (fixed per home: the game keeps a home's route)
        internal const float DriveReach = 3f, WalkReach = 2f;   // times the bench radii
        internal const float ValueRadius = 160f, Value = 1.0f;  // splat radius (m); land value term (a top lot gives 0.875)
        internal static readonly int[] searches = new int[8]; internal static int quarterLots, trips, carTrips, benchCalls, homesInShare, nearestSeen = int.MaxValue;

        internal static bool on = true;      // off: the castle stands without its sight effects (for a side-by-side test)
        static readonly System.Reflection.FieldInfo dirtyF = AccessTools.Field(typeof(Activities), "networkDirty");
        // AddLotPlace leaves the walking network as it was, so every home kept its cached bench route (up to 96,000 ticks)
        // and nobody ever looked again: the new benches join the network and the routes are searched afresh
        internal static void NetworkChanged() { try { dirtyF.SetValue(Activities._, true); } catch (Exception e) { CityworksMod.Instance.LogWarning("Landmark places: " + e.Message); } }

        // The quarter a new lot at this spot grows in: the style token of the nearest built landmark that reaches it
        internal static string QuarterAt(LotUnit lot)
        {
            if (!on || lot?.data == null || !LandmarkLots.Any || lot.rci == RCI.S) return null;
            string token = null; float best = float.MaxValue;
            foreach (LotUnit s in LandmarkLots.Lots)
            {
                if (s?.data == null || s == lot || s.data.state == LotState.Provisional) continue;
                string q = LandmarkLots.EntryOf(s, false)?.file.quarter; if (string.IsNullOrEmpty(q)) continue;
                float d = Utils.Distance2D(s.data.center, lot.data.center);
                if (d < LandmarkLots.EntryOf(s, false).file.quarterRadius && d < best) { best = d; token = q; }
            }
            return token;
        }

        internal static bool IsSight(int lot)
        {
            LotUnit lu = LotManager._.GetLot(lot);
            return lu?.data != null && lu.rci == RCI.S && lu.data.state == LotState.Built && LandmarkLots.EntryOf(lu, false)?.Planned == true;
        }
    }

    [HarmonyPatch(typeof(Activities), "Destination")]
    static class LandmarkDayTripPatch
    {
        static void Postfix(Activities __instance, LotUnit home, Activity activity, bool drives, ref int __result)
        {
            try
            {
                if ((int)activity < 8) LandmarkSights.searches[(int)activity]++;
                if (!LandmarkSights.on || home?.data == null || !LandmarkLots.Any) return;
                if (activity == Activity.Shopping && drives)
                {   // a drive out to see the castle: parks in its visitor car park, stays as long as a shopping trip, drives home.
                    // The route is searched again next time (the game keeps routes only to shops), so each trip draws anew.
                    if (UnityEngine.Random.value * 100f >= LandmarkSights.CarShare) return;
                    float far = __instance.rules[(int)Activity.Shopping].driveRadius; float bd = far * far; int lot = -1;
                    foreach (LotUnit s in LandmarkLots.Lots)
                        if (s?.data != null && LandmarkSights.IsSight(s.data.lotIndex) && s.data.accessAllRoadsIndex >= 0)
                        { float d = Utils.FastDistance2D(s.data.center, home.data.center); if (d < bd) { bd = d; lot = s.data.lotIndex; } }
                    if (lot >= 0) { __result = lot; LandmarkSights.carTrips++; }
                    return;
                }
                if (activity != Activity.Bench) return;
                LandmarkSights.benchCalls++;
                if ((uint)home.data.lotIndex * 2654435761u % 100u >= LandmarkSights.TripShare) return;
                LandmarkSights.homesInShare++;
                var rule = __instance.rules[(int)Activity.Bench];
                float reach = drives ? rule.driveRadius * LandmarkSights.DriveReach : rule.walkRadius * LandmarkSights.WalkReach;
                float best = reach * reach; int pick = -1;
                var places = __instance.places;
                for (int i = 0; i < places.Count; i++)
                {
                    var p = places[i];
                    if (p == null || p.lot < 0 || p.path != null || !LandmarkSights.IsSight(p.lot)) continue;
                    float d = Utils.FastDistance2D(p.position, home.data.center);
                    LandmarkSights.nearestSeen = Math.Min(LandmarkSights.nearestSeen, (int)Mathf.Sqrt(d));
                    if (d < best) { best = d; pick = i; }
                }
                if (pick >= 0 && pick != __result) { __result = pick; LandmarkSights.trips++; }
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Landmark day trip: " + e); }
        }
    }

    [HarmonyPatch(typeof(LotUtils), nameof(LotUtils.ComputeAreaEffect))]
    static class LandmarkLandValuePatch
    {
        static void Postfix(LotUnit lu)
        {
            try
            {
                if (!LandmarkSights.on || lu?.data == null || !LandmarkLots.Any || !LandmarkSights.IsSight(lu.data.lotIndex)) return;
                BuildingData bd = LotManager.areaData[lu.data.lotIndex];
                float r = Mathf.Max(bd.radius, LandmarkSights.ValueRadius);
                float k = Overlays._.GetSplatWeight(bd.radius) / Overlays._.GetSplatWeight(r);   // the other effects keep their total
                bd.values = new Vector4(Mathf.Max(bd.values.x, LandmarkSights.Value), bd.values.y * k, bd.values.z * k, bd.values.w * k);
                bd.radius = r;
                LotManager.areaData[lu.data.lotIndex] = bd;
            }
            catch (Exception e) { CityworksMod.Instance.LogError("Landmark land value: " + e); }
        }
    }
}
