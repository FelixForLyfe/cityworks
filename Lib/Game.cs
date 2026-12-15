using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cityworks
{
    /// <summary>The game calendar and speed. A day is 2 s of game time at speed 1; a month is 30 days; speeds 2 and 3 run
    /// 1.8x and 2.6x. Main thread.</summary>
    public static class GameClock
    {
        /// <summary>Day of the month, 0-29.</summary>
        public static int Day => World._ != null ? World._.day : 0;
        /// <summary>Months since the city was founded.</summary>
        public static int TotalMonths => World._ != null ? World._.totalMonths : 0;
        /// <summary>Month of the year, 0-11.</summary>
        public static int Month => TotalMonths % 12;
        /// <summary>Years since the city was founded (what the city title shows).</summary>
        public static int Year => TotalMonths / 12;
        /// <summary>The speed button: 0 pause, 1, 2, 3. Setting it presses the button.</summary>
        public static int Speed { get => MainInterface._ != null ? MainInterface._.gameSpeed : 1; set => MainInterface._?.SetGameSpeed(Mathf.Clamp(value, 0, 3)); }
        /// <summary>True while the game is paused (button, key or a window).</summary>
        public static bool Paused => MainInterface._ != null && MainInterface._.paused;
    }

    /// <summary>Finding lots. There can be 10,000: never loop over <see cref="All"/> every frame; use events or spread the
    /// work (<see cref="Perf.Spread"/>). Main thread.</summary>
    public static class Lots
    {
        /// <summary>Every lot that exists (zoned, built, abandoned).</summary>
        public static IEnumerable<LotUnit> All()
        {
            var a = LotManager.lots; int n = LotManager._ != null ? Math.Min(LotManager._.nextAvailableIndex, a?.Length ?? 0) : 0;
            for (int i = 0; i < n; i++) if (a[i] != null && a[i].data != null) yield return a[i];
        }
        /// <summary>How many lots exist.</summary>
        public static int Count { get { int c = 0; foreach (var _ in All()) c++; return c; } }
        /// <summary>The lot with this index, or null.</summary>
        public static LotUnit ByIndex(int index) { var a = LotManager.lots; return a != null && index >= 0 && index < a.Length ? a[index] : null; }
        /// <summary>Lots whose centre is within <paramref name="radius"/> metres (the game's own spatial lookup).</summary>
        public static List<LotUnit> Near(Vector3 position, float radius) => LotManager._ != null ? LotManager._.GetGeoFilteredLots(position, radius) : new List<LotUnit>();
        /// <summary>The lot whose info panel is open, or null.</summary>
        public static LotUnit Selected => Census._ != null ? Census._.GetCurrentCensusLot() : null;
    }

    /// <summary>The city's numbers and money. Main thread.</summary>
    public static class City
    {
        /// <summary>Population.</summary>
        public static int Population => World._ != null ? World._.population : 0;
        /// <summary>Money in the bank.</summary>
        public static double Balance => Budget._ != null ? Budget._.balance : 0d;
        /// <summary>Demand for homes, shops and industry (the zoning bars).</summary>
        public static (float residential, float commercial, float industrial) Demand
        { get { var e = World._?.economy; return e == null ? (0f, 0f, 0f) : (e.residentialDemand, e.commercialDemand, e.industrialDemand); } }
        /// <summary>A city indicator (land value, noise, pollution, ...), as the overlays show it.</summary>
        public static float Indicator(Indicator which) => World.GetIndicator(which);
        /// <summary>Takes money from the city (the game's loan rules apply); with a position, the red money popup shows there.</summary>
        public static void Charge(double amount, Vector3? popupAt = null)
        {
            if (Budget._ == null) return;
            Budget._.Charge(amount);
            if (popupAt.HasValue) MoneyPopup._?.Show(-amount, popupAt.Value);
        }
        /// <summary>Gives the city money; with a position, the green money popup shows there.</summary>
        public static void Earn(double amount, Vector3? popupAt = null) { Charge(-amount); if (popupAt.HasValue) MoneyPopup._?.Show(amount, popupAt.Value); }
    }

    /// <summary>The camera. Main thread.</summary>
    public static class Cam
    {
        /// <summary>The game camera.</summary>
        public static Camera Main => Metropolis_Camera.cam;
        /// <summary>Glides the camera to look at a point.</summary>
        public static void FocusOn(Vector3 point, float distance = 225f, bool keepZoom = false) => Metropolis_Camera._?.MoveCameraTo(point, keepZoom, distance);
        /// <summary>Glides the camera to a lot.</summary>
        public static void FocusOn(LotUnit lot, float distance = 225f) { if (lot?.data != null) FocusOn(lot.data.center, distance); }
    }

    /// <summary>Telling the player something, the game's way. Main thread.</summary>
    public static class Say
    {
        /// <summary>The short message the game shows by the cursor.</summary>
        public static void Toast(string text, float seconds = 4f) => SGModAPI.Notify(text, seconds);
        /// <summary>A money popup (green for gains, red for costs) at a world position.</summary>
        public static void Money(double change, Vector3 where) => MoneyPopup._?.Show(change, where);
        /// <summary>A tooltip for any UI element, the game's own (follows reskins); the text is asked for each time it shows.</summary>
        public static void Tooltip(Component element, Func<string> text)
        {
            if (element == null) return;
            var t = element.GetComponent<ToolTipTrigger>() ?? element.gameObject.AddComponent<ToolTipTrigger>();
            t.detail = text;
        }
    }

    /// <summary>Translated text at runtime (on top of a mod's Loc folder). Main thread.</summary>
    public static class CwText
    {
        /// <summary>Adds texts for a language ("English", "German", ...): key to text.</summary>
        public static void Add(string language, IDictionary<string, string> texts) => Loc.AddModTexts(language, texts);
        /// <summary>The text for a key in the player's language (English when missing), with {0}-style arguments filled in.</summary>
        public static string Get(string key, params object[] args)
        {
            string s = Loc._ != null ? Loc._.Text(key) : key;
            return args == null || args.Length == 0 ? s : string.Format(s, args);
        }
    }
}
