using System.Linq;
using Cityworks;
using UnityEngine;

// Example client of the Cityworks library.
// - It counts how often each lot gets rebuilt and keeps the counts in the city's save (CityData.Lots).
// - Every new year it shows a short message.
// - Ctrl+B flies the camera to the lot rebuilt most often.
// It needs no Harmony, Update loop, save files or load-order care of its own.
namespace HelloCityworks
{
    // The game wants one SGCodeMod class per code mod. Keep Cityworks types out of it: a mod that loads before Cityworks
    // could not even be read then. It only keeps the instance for Hotkeys.Register.
    public class HelloMod : SGCodeMod
    {
        public static HelloMod Instance;
        public override void OnLoad() => Instance = this;
    }

    public static class Hello
    {
        const string Ns = "hello.cityworks";   // your namespace in CityData: use something unique, like your mod id

        // Cityworks calls this once, when every mod is loaded
        [CwEntry]
        public static void Start()
        {
            CwEvents.LotBuilt += lot =>
            {
                var rebuilds = CityData.Lots<int>(Ns);   // ask each time: per-city data is replaced when another city loads
                rebuilds[lot] = rebuilds[lot] + 1;
            };
            CwEvents.YearStarted += year => Say.Toast($"Year {year}: {City.Population:N0} people live here");
            Hotkeys.Register(HelloMod.Instance, "busiest", "Show the lot rebuilt most often", KeyCode.B, KeyMods.Ctrl).Pressed += () =>
            {
                var top = CityData.Lots<int>(Ns).All().OrderByDescending(e => e.value).FirstOrDefault();
                if (top.lot == null) { Say.Toast("No lot was rebuilt yet"); return; }
                Cam.FocusOn(top.lot);
                Say.Toast($"Rebuilt {top.value} times");
            };
        }
    }
}
