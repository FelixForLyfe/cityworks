using System.Collections.Generic;
using System.Linq;

namespace Cityworks
{
    /// <summary>
    /// Cityworks for other mods. Reference Cityworks.dll (Private=false) and list Cityworks in your mod.json
    /// "dependencies". Everything here is safe to call from OnCityReady on; before that the lists are empty.
    /// </summary>
    public static class CityworksApi
    {
        // ------------------------------------------------------------------ zoning styles

        /// <summary>Style token: all styles, the game's own random pick (no change).</summary>
        public const string AllStyles = "";
        /// <summary>Style token: the game's own styles only.</summary>
        public const string VanillaOnly = "vanilla";
        /// <summary>Style token for every style of one mod, by its title (as in mod.json).</summary>
        public static string PackStyles(string modTitle) => "pack:" + modTitle;
        /// <summary>Style token for one kind of a mod's styles: the item name without its last word when items share
        /// that start ("Fachwerk Slate" and "Fachwerk Red" are kind "Fachwerk"), else the whole item name.</summary>
        public static string KindStyles(string modTitle, string kind) => "kind:" + modTitle + "/" + kind;

        /// <summary>The choices the Style dropdown offers, in its order: (label as shown, token).</summary>
        public static IReadOnlyList<(string label, string token)> StyleChoices
        {
            get
            {
                var list = new List<(string, string)>();
                for (int i = 0; i < ZoneStyles.Tokens.Count && i < ZoneStyles.names.Count; i++)
                    list.Add((ZoneStyles.names[i].Trim(), ZoneStyles.Tokens[i]));
                return list;
            }
        }

        /// <summary>The style choice new zones get (the Style checklist). Setting it ticks the checklist to match;
        /// several tokens joined by "|" mean any of them.</summary>
        public static string ZoningStyle { get => ZoneStyles.brush; set => ZoneStyles.SetBrush(value); }

        /// <summary>A lot's style choice, by LotUnit.data.lotIndex; AllStyles when it has none.</summary>
        public static string GetLotStyle(int lotIndex) => ZoneStyles.Choice(lotIndex);

        /// <summary>Give a lot a style choice (AllStyles or null clears it). It is saved with the city and applies
        /// from the lot's next rebuild (more floors, a richer class); a kind the lot's family lacks falls back to its
        /// mod's styles.</summary>
        public static void SetLotStyle(int lotIndex, string token) => ZoneStyles.SetChoice(lotIndex, token);

        /// <summary>Whether a building style (an entry of BuildingSets.lod0Sets) fits a style token.</summary>
        public static bool StyleFits(Set style, string token) =>
            style != null && ZoneStyles.Matches(token ?? "", ZoneStyles.Describe(style, ZoneStyles.SharedStarts()));

        // ------------------------------------------------------------------ house numbers

        /// <summary>A lot's house number (odd on the left of its road, even on the right, counted from the road's
        /// start); 0 when it shows none (not residential, or a style without number plates).</summary>
        public static int GetHouseNumber(LotUnit lot) => HouseNumbers.Number(lot);

        /// <summary>Show or hide every house number. Kept across city loads until the game closes.</summary>
        public static bool HouseNumbersVisible { get => HouseNumbers.Visible; set => HouseNumbers.Visible = value; }

        // ------------------------------------------------------------------ streets

        /// <summary>The name of the street a road segment (an index into RoadManager.allRoads) belongs to; null when
        /// it has none (paths). Road segments that carry on straight through a junction form one street.</summary>
        public static string GetStreetName(int roadIndex) => Streets.Of(roadIndex)?.name;

        /// <summary>The name of a lot's street (its access road's).</summary>
        public static string GetStreetName(LotUnit lot) => lot?.data == null ? null : GetStreetName(lot.data.accessAllRoadsIndex);

        /// <summary>Rename the street a road belongs to (saved with the city); null or "" brings back the automatic
        /// name. Labels and house signs update at once. False when the road has no street (a walkway).</summary>
        public static bool SetStreetName(int roadIndex, string name)
        {
            Streets.Street st = Streets.Of(roadIndex);
            if (st == null) return false;
            CityworksMod.Rename(st, name);
            return true;
        }

        /// <summary>Show or hide the street names over the roads. Kept across city loads until the game closes.</summary>
        public static bool StreetNamesVisible { get => RoadLabels.Visible; set => RoadLabels.Visible = value; }

        /// <summary>Count every road again (Cityworks does it itself when lots are built or removed and roads change).</summary>
        public static void RenumberHouses() => HouseNumbers.NumberAll();

        // ------------------------------------------------------------------ map themes

        /// <summary>Every map theme the active mods give (their Cityworks/mapthemes/*.json), as (id, name) pairs.</summary>
        public static IReadOnlyList<(string id, string name)> MapThemes => MapTheme.Themes.Select(t => (t.id, t.name)).ToList();

        /// <summary>The theme of the city or new map: its id, or "" for the game's own nature. Saved with the city.</summary>
        public static string CurrentMapTheme => MapTheme.Current;

        /// <summary>Use a theme (an id from MapThemes, or "" for none) as the "Nature" picker does: the ground and sea change
        /// at once, and on the new-map screen the map's flora grows again. In a running city only the look changes: the
        /// trees were picked when the map was made.</summary>
        public static void ChooseMapTheme(string id) => MapTheme.Choose(id ?? "");
    }
}
