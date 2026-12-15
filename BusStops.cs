using System;
using UnityEngine;

// Bus stops with a content pack's shelter. The game builds every stop of a road from one prefab (Assets._.busStop,
// SplineComputer.UpdateBusStops). When a loaded mod has a prop named "Bus Shelter", Cityworks hands the game a copy of
// its stop with that shelter in it (the stop's own models hidden), and rebuilds the stops already in the city.
namespace Cityworks
{
    internal static class BusStops
    {
        static GameObject vanilla, wrapped;
        static PropDefinition used;
        // The stop runs along the road (TransitTool.SetBusStopPosition). Found in game (2026-12-14): +90 put the
        // glass back to the road, so -90 turns the open front and the bench to the kerb.
        const float Yaw = -90f;

        static PropDefinition FindShelter()
        {
            if (PropsLibrary._ == null) return null;
            foreach (PropDefinition p in PropsLibrary._.allProps)
                if (p?.prefab != null && p.prefab.name.IndexOf("Bus Shelter", StringComparison.OrdinalIgnoreCase) >= 0) return p;
            return null;
        }

        public static void Init()
        {
            if (Assets._ == null) return;
            if (vanilla == null) vanilla = Assets._.busStop;
            PropDefinition shelter = FindShelter();
            if (shelter == null) CityworksMod.Instance.Log("Bus stops: no \"Bus Shelter\" prop loaded (" + PropsLibrary._?.allProps.Count + " props)");
            if (shelter == null) { if (Assets._.busStop != vanilla) { Assets._.busStop = vanilla; Rebuild(); } return; }
            if (wrapped == null || used != shelter)
            {
                if (wrapped != null) UnityEngine.Object.Destroy(wrapped.transform.parent.gameObject);
                var holder = new GameObject("Cityworks bus stop");
                holder.SetActive(false);                                   // the copy stays out of sight; its clones are active
                UnityEngine.Object.DontDestroyOnLoad(holder);
                wrapped = UnityEngine.Object.Instantiate(vanilla, holder.transform, false);
                wrapped.name = vanilla.name;
                foreach (Renderer r in wrapped.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                GameObject s = UnityEngine.Object.Instantiate(shelter.prefab, wrapped.transform, false);
                s.name = "Cityworks shelter"; s.SetActive(true);
                s.transform.localPosition = Vector3.zero; s.transform.localRotation = Quaternion.Euler(0f, Yaw, 0f); s.transform.localScale = Vector3.one;
                used = shelter;
                var b = vanilla.GetComponentInChildren<Renderer>(true);
                CityworksMod.Instance.Log("Bus stops: shelter " + shelter.prefab.name + " in " + vanilla.name + (b != null ? ", stop bounds " + b.bounds.size : ""));
            }
            Assets._.busStop = wrapped;
            Rebuild();
        }

        static void Rebuild()
        {
            foreach (SplineComputer road in UnityEngine.Object.FindObjectsOfType<SplineComputer>())
                if (road != null && road.busStops != null && road.busStops.Count > 0) road.UpdateBusStops();
        }
    }
}
