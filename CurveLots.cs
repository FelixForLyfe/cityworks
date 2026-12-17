using System;
using Dreamteck.Splines;
using HarmonyLib;
using UnityEngine;

// Square buildings on the outside of a bend. The game lays a lot's grid along the line between its two outermost
// frontage points, so on the outside of a curved road each lot turns a little further and the buildings fan out at odd
// angles with wedges between them. When the access road turns by MinTurn or more around the lot, Cityworks turns the grid
// of a lot on the outside of that bend to the nearer of the two straight roads before and after it (or square to them),
// so the buildings line up with the straight streets and a lot across the corner builds an L with both fronts at 90
// degrees. The lot keeps the outline the player drew; where the road curves away from the square front, the ground
// between is the lot's forecourt. Only lots drawn from now on: a built lot keeps its grid. A setting turns it off.
namespace Cityworks
{
    internal static class CurveLots
    {
        const float Reach = 25f;        // metres along the road past each end of the lot: where the straight legs are read
        const float MinTurn = 25f;      // degrees the road turns over that stretch before a lot counts as on a bend
        public static int Squared;      // lots squared since the game started

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        public static void Square(LotUnit lu, ref Vector3 a, ref Vector3 b)
        {
            var roads = RoadManager.allRoads;
            int ri = lu?.data?.accessAllRoadsIndex ?? -1;
            if (roads == null || ri < 0 || ri >= roads.Length || roads[ri] == null) return;
            SplineComputer road = roads[ri];
            Vector3 chord = Flat(b - a);
            float len = chord.magnitude;
            if (len < 1f) return;
            double ta = road.Project(a).percent, tb = road.Project(b).percent, t0 = Math.Min(ta, tb), t1 = Math.Max(ta, tb);
            Vector3 legIn = Flat(road.Evaluate(road.Travel(t0, Reach, Spline.Direction.Backward)).forward).normalized;
            Vector3 legOut = Flat(road.Evaluate(road.Travel(t1, Reach, Spline.Direction.Forward)).forward).normalized;
            float turn = Vector3.SignedAngle(legIn, legOut, Vector3.up);
            if (Mathf.Abs(turn) < MinTurn) return;
            SplineSample mid = road.Evaluate((t0 + t1) * 0.5);
            float side = Vector3.SignedAngle(Flat(mid.forward), Flat(lu.data.center - mid.position), Vector3.up);
            if (Mathf.Sign(side) == Mathf.Sign(turn)) return;           // the bend's centre is on this side: the inside
            Vector3 dir = chord / len, best = dir;
            float bestDot = -1f;
            foreach (Vector3 leg in new[] { legIn, legOut })
                foreach (Vector3 c in new[] { leg, new Vector3(-leg.z, 0f, leg.x) })
                {
                    float d = Mathf.Abs(Vector3.Dot(dir, c));
                    if (d > bestDot) { bestDot = d; best = Vector3.Dot(dir, c) < 0f ? -c : c; }
                }
            // turn the frontage line about its middle, same length: the game finds its start cell and front row from it
            Vector3 m = (a + b) * 0.5f;
            a = new Vector3(m.x - best.x * len * 0.5f, a.y, m.z - best.z * len * 0.5f);
            b = new Vector3(m.x + best.x * len * 0.5f, b.y, m.z + best.z * len * 0.5f);
            Squared++;
        }
    }

    [HarmonyPatch(typeof(LotGrid), "FloodGrid")]
    static class CurveLotsPatch
    {
        static void Prefix(LotGrid __instance, ref Vector3 pointA, ref Vector3 pointB)
        {
            if (!CityworksMod.settings.squareOnCurves) return;
            try { CurveLots.Square(__instance.lu, ref pointA, ref pointB); }
            catch (Exception e) { CityworksMod.Instance.LogError("Curve lots: " + e); }
        }
    }
}
