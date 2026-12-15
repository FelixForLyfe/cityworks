using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cityworks
{
    /// <summary>
    /// Every game moment a mod wants to react to, in one place, with no Harmony of your own. Each handler runs in its own
    /// try/catch (a throwing handler is logged with its mod's name and the others still run). All are raised on the main
    /// thread. Subscribe from a <see cref="CwEntryAttribute"/> method (or any time later); the game's own SGModAPI events
    /// are repeated here so one class covers everything.
    /// <code>
    /// CwEvents.LotZoned += lot => CwLog.Info("zoned lot " + lot.data.lotIndex);
    /// CwEvents.YearStarted += year => Say.Toast("Happy new year " + year);
    /// </code>
    /// </summary>
    public static class CwEvents
    {
        // ---- lifecycle
        /// <summary>A scene (main menu, new map, a city) is ready; reset per-city state here. Before a saved city is rebuilt.</summary>
        public static event Action SceneReady;
        /// <summary>A city is ready to play: true when it came from a save, false for a new map.</summary>
        public static event Action<bool> CityReady;
        /// <summary>The city is closing (back to menu, another city, quit).</summary>
        public static event Action CityClosing;
        /// <summary>The game is saving; the argument is Cityworks' folder inside the save. Use <see cref="CityData"/> rather than files.</summary>
        public static event Action<string> BeforeSave;
        /// <summary>A save finished: true when it worked.</summary>
        public static event Action<bool> AfterSave;
        /// <summary>A save finished loading: true when it worked.</summary>
        public static event Action<bool> LoadCompleted;
        /// <summary>The application is quitting.</summary>
        public static event Action Quitting;
        /// <summary>The player changed the language.</summary>
        public static event Action LanguageChanged;

        // ---- time
        /// <summary>A game day passed (every 2 s of game time while the city runs; not while warming up).</summary>
        public static event Action DayPassed;
        /// <summary>A month started (30 days).</summary>
        public static event Action MonthStarted;
        /// <summary>A year started; the argument is the year number (1 is the second year).</summary>
        public static event Action<int> YearStarted;
        /// <summary>The game speed button changed: 0 pause, 1, 2, 3.</summary>
        public static event Action<int> SpeedChanged;
        /// <summary>The game paused (true) or resumed (false), by button, key or a window.</summary>
        public static event Action<bool> PauseChanged;
        /// <summary>The monthly budget ran (taxes in, upkeep out); the argument is the balance after it.</summary>
        public static event Action<double> MonthlyBudget;
        /// <summary>The simulation finished a pass over the lots (several per day).</summary>
        public static event Action PassCompleted;

        // ---- lots
        /// <summary>The player zoned a lot with the zoning tool (it is still empty).</summary>
        public static event Action<LotUnit> LotZoned;
        /// <summary>A lot's building was (re)built.</summary>
        public static event Action<LotUnit> LotBuilt;
        /// <summary>A lot is about to be removed (also when it is only redesigned: check <c>lot.data.state</c> afterwards).</summary>
        public static event Action<LotUnit> LotRemoved;
        /// <summary>The player opened a lot's info panel; null when it closed.</summary>
        public static event Action<LotUnit> LotSelected;

        // ---- roads, props, terrain, tools
        /// <summary>A road was added (built or loaded).</summary>
        public static event Action<SplineComputer> RoadAdded;
        /// <summary>Roads are about to be removed (still intact when raised).</summary>
        public static event Action<IList<SplineComputer>> RoadsRemoving;
        /// <summary>The road network changed (after building or removing; not during a city load).</summary>
        public static event Action RoadNetworkChanged;
        /// <summary>A prop (bench, tree pot, statue...) was placed or loaded.</summary>
        public static event Action<GameObject> PropAdded;
        /// <summary>A prop is about to be removed.</summary>
        public static event Action<GameObject> PropRemoving;
        /// <summary>The terrain was edited (raised once per frame however many tiles changed).</summary>
        public static event Action TerrainEdited;
        /// <summary>A main tool opened (its name, e.g. "roads", "zoning") or "" when tools closed.</summary>
        public static event Action<string> ToolChanged;

        // ------------------------------------------------------------------ raising

        static void Raise(Action ev, string name) { if (ev != null) foreach (Action h in ev.GetInvocationList()) Cw.Guard(name, h); }
        static void Raise<T>(Action<T> ev, T arg, string name) { if (ev != null) foreach (Action<T> h in ev.GetInvocationList()) Cw.Guard(name, () => h(arg)); }

        internal static void OnQuit() => Raise(Quitting, "Quitting");
        internal static void OnSceneReady()
        {
            Raise(SceneReady, "SceneReady");
            if (DataManager._ != null && DataManager._ != hookedData)
            {
                hookedData = DataManager._;
                hookedData.SaveCompleted += ok => Raise(AfterSave, ok, "AfterSave");
                hookedData.LoadCompleted += ok => Raise(LoadCompleted, ok, "LoadCompleted");
            }
        }
        internal static void OnCityReady(bool fromSave) { Raise(CityReady, fromSave, "CityReady"); lastPaused = null; }
        internal static void OnClosing() => Raise(CityClosing, "CityClosing");
        internal static void OnSave(string folder) => Raise(BeforeSave, folder, "BeforeSave");
        internal static void OnZoned(LotUnit lot) => Raise(LotZoned, lot, "LotZoned");

        static DataManager hookedData;
        static bool? lastPaused;
        static bool terrainDirty;

        // once per frame from the runner
        internal static void Tick()
        {
            if (terrainDirty) { terrainDirty = false; Raise(TerrainEdited, "TerrainEdited"); }
            var mi = MainInterface._;
            if (mi != null && (lastPaused == null || lastPaused.Value != mi.paused))
            {
                bool first = lastPaused == null; lastPaused = mi.paused;
                if (!first) Raise(PauseChanged, mi.paused, "PauseChanged");
            }
        }

        internal static void Install()
        {
            SGModAPI.DayPassed += () => Raise(DayPassed, "DayPassed");
            SGModAPI.MonthStarted += () =>
            {
                Raise(MonthStarted, "MonthStarted");
                if (World._ != null && World._.totalMonths > 0 && World._.totalMonths % 12 == 0) Raise(YearStarted, World._.totalMonths / 12, "YearStarted");
            };
            SGModAPI.PassCompleted += () => Raise(PassCompleted, "PassCompleted");
            SGModAPI.LotBuilt += l => Raise(LotBuilt, l, "LotBuilt");
            SGModAPI.LotRemoved += l => Raise(LotRemoved, l, "LotRemoved");
            SGModAPI.RoadNetworkChanged += () => Raise(RoadNetworkChanged, "RoadNetworkChanged");
            Loc.OnLanguageChanged += () => Raise(LanguageChanged, "LanguageChanged");

            Cw.Feature("events.speed", Patches.Postfix(typeof(MainInterface), nameof(MainInterface.SetGameSpeed), c => Raise(SpeedChanged, (int)c.Args[0], "SpeedChanged")), "MainInterface.SetGameSpeed missing");
            Cw.Feature("events.budget", Patches.Postfix(typeof(Budget), nameof(Budget.CashIn), c => Raise(MonthlyBudget, Budget._ != null ? Budget._.balance : 0d, "MonthlyBudget")), "Budget.CashIn missing");
            bool sel = Patches.Postfix(typeof(Census), nameof(Census.ShowLotData), c => Raise(LotSelected, c.Args[0] as LotUnit, "LotSelected"))
                     & Patches.Postfix(typeof(Census), nameof(Census.ClosePanel), c => Raise(LotSelected, (LotUnit)null, "LotSelected"));
            Cw.Feature("events.select", sel, "Census.ShowLotData / ClosePanel missing");
            bool roads = Patches.Postfix(typeof(RoadManager), nameof(RoadManager.AddRoad), c => Raise(RoadAdded, c.Args[0] as SplineComputer, "RoadAdded"))
                       & Patches.Prefix(typeof(RoadManager), nameof(RoadManager.DestroyRoads), c => { Raise(RoadsRemoving, c.Args[0] as IList<SplineComputer>, "RoadsRemoving"); return true; });
            Cw.Feature("events.roads", roads, "RoadManager.AddRoad / DestroyRoads missing");
            bool props = Patches.Postfix(typeof(DataManager), nameof(DataManager.RegisterProp), c => Raise(PropAdded, c.Args[1] as GameObject, "PropAdded"))
                       & Patches.Prefix(typeof(DataManager), nameof(DataManager.UnregisterProp), c => { Raise(PropRemoving, c.Args[0] as GameObject, "PropRemoving"); return true; });
            Cw.Feature("events.props", props, "DataManager.RegisterProp / UnregisterProp missing");
            Cw.Feature("events.terrain", Patches.Postfix(typeof(TerrainID), nameof(TerrainID.MarkModified), c => terrainDirty = true), "TerrainID.MarkModified missing");
            bool tools = Patches.Postfix(typeof(ToolManager), nameof(ToolManager.SwitchTool), c => Raise(ToolChanged, ToolManager._?.openMainTool ?? "", "ToolChanged"))
                       & Patches.Postfix(typeof(ToolManager), nameof(ToolManager.CloseTools), c => Raise(ToolChanged, "", "ToolChanged"));
            Cw.Feature("events.tool", tools, "ToolManager.SwitchTool / CloseTools missing");
        }
    }
}
