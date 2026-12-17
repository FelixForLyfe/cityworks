---
title: Making a building pack work with Cityworks
---

# Making a building pack work with Cityworks

Cityworks adds features on top of building packs: house numbers and street signs, shop signs, valleys on inner roof corners, Mixed zoning (shops below, homes above), varied upper floors, garage entrances and bus shelters. It reads a few names and plain files from your pack, and your pack needs no code and no reference to `Cityworks.dll`. This guide lists what each feature looks for.

House numbers, garages, Mixed zones and the calmer chimney smoke don't read a file of their own, so your pack switches them on by listing them in `Cityworks/features.txt`. See [Switching Cityworks features on](features.html).

Cityworks acts on **mod styles**. The game's own buildings stay as they are.

## Where the files go

Your pack's mod folder holds the building packages (one `.csmpkg` per item) and `mod.json`. Cityworks files sit in the same folder:

```text
My Building Pack\
  mod.json
  Altbau Brick.csmpkg
  Mixed Altbau Brick.csmpkg
  Bus Shelter.csmpkg
  roof-corners.txt        roof corner list
  roofcorners\            roof corner meshes (*.bin)
  signage.txt             shop sign list
  signage\                shop sign spots (*.txt)
  upper-rows.txt          upper floor rows
  eras.txt                style eras for the Style list
  floors.txt              how tall each style gets
  block-variants.txt      block variant list
  variants\               block variant meshes (*.bin)
  Cityworks\
    streetnames.json      street names (see Streets and house numbers)
    mapthemes\            map themes (see Map themes and terrain)
```

The **item name** is the name of the package, the part before `.csmpkg` ("Altbau Brick"). Every list below uses item names. Each list file is plain text: one `item=value` per line, and a line that starts with `#` is a comment.

## House numbers and street signs

Cityworks draws the lot's number on a number plate that your model marks with an empty object:

1. Add an empty named `SG_BrandSign_0` at the **bottom centre** of each plate, facing out of the wall.
2. Make the plate's inner area **0.216 m wide and 0.156 m high**.

Homes never get signs from the game, so it ignores the empty. Cityworks covers the plate with enamel blue and writes the number in white. Numbers show on residential lots of mod styles, on every block that carries a plate.

For a **street name plate**, add an empty named `SG_BrandSign_1` at the bottom centre of a plate, facing out, with an inner area of **0.616 m by 0.116 m**. Cityworks writes the street's name there, squeezed to fit, and rewrites it when the player renames the street.

Check it in game with a small mod (see [Hotkeys, settings pages and messages](hotkeys-settings-messages.html) for the setup):

```csharp
using Cityworks;

namespace MyCityMod
{
    public static class NumberCheck
    {
        [CwEntry]
        public static void Run()
        {
            CwEvents.LotBuilt += lot =>
            {
                if (lot.rci != RCI.R) return;
                int number = CityworksApi.GetHouseNumber(lot);
                CwLog.Info($"Lot {lot.data.lotIndex}: number {number} on {CityworksApi.GetStreetName(lot)}");
            };
        }
    }
}
```

`GetHouseNumber` returns 0 for a lot without plates. A 0 on a mod-style home means the empty is missing, misnamed or in a block that Cityworks skips (a shape `O` block that is not a roof block).

## Shop signs

Cityworks draws signs where your style marks room for them: a shop's name board (fascia), a poster low in a shop window, an opening-hours sticker on a shop door, and brass plates beside an office door. The artwork is Cityworks' own. You provide **where** the signs go.

**1. `signage.txt`** maps each item to a sign family:

```text
# <item>=<family file in signage/>
Mixed Altbau Brick=LC_MidRise_MixAlt
Mixed Block Brick=MC_MidRise_MixAlt
```

Items that share a facade share a family.

**2. `signage\<family>.txt`** lists the spots, one per line:

```text
s0_U plate -3.0040 0.3025 1.3200 270.0 0.300 0.210
s0_U poster -3.0040 -1.2000 1.1000 270.0 0.600 0.800
s0_L plate -3.0040 0.3025 1.3200 270.0 0.300 0.210
```

Each line has eight values separated by spaces:

| Position | Value |
|---|---|
| 1 | The block slot: `s`, the sub-set digit, `_`, then the shape letter `U`, `L`, `H`, `I` or `O` (`s0_U` is sub-set 0, shape U) |
| 2 | The kind: `fascia_alt`, `fascia_mod`, `poster`, `sticker` or `plate` |
| 3, 4, 5 | The sign's centre in the block's modelling space (X, Y, Z in your 3D tool, in metres) |
| 6 | Rotation around the vertical axis in degrees (your tool's Z rotation) |
| 7, 8 | Width and height in metres |

Points to know:

- The sign faces out of the wall, as a prop anchor does. The centre sits in the middle of the sign.
- Cityworks converts your tool's axes to the game's: a point `(x, y, z)` becomes `(-x, z, -y)`, and the game's rotation is the negative of your Z rotation.
- Each block (each shop) gets one name for all its `fascia` signs. Posters, stickers and plates vary spot by spot, and some are left out at random (about half of the posters, a third of the stickers and some plates), so shop fronts differ.
- A line of kind `cal` marks a spot that sits on an `SG_BrandSign_0` anchor. Cityworks compares it to the game's own reading of the anchor and logs the error in millimetres. Use it once to prove your axis conversion.

## Roof corners

A block knows nothing beyond its own walls. Where a building turns an **inside corner**, the corner cell's roof stays high while both neighbours slope down to it, and a stepped notch shows. A pack can supply roof blocks that have a valley at each possible inner corner. Cityworks swaps in the matching block when a roof block has an open diagonal neighbour and built cells on both sides of it, and it removes roof props that would float over the valley.

**1. `roof-corners.txt`** maps items to a family file:

```text
# <item>=<family file in roofcorners/>
Cottage Brick=LC_House
Townhouse Brick=MC_House
```

**2. `roofcorners\<family>.bin`** holds the meshes. Your pack's build script writes it, in little-endian binary:

| Data | Type |
|---|---|
| Magic text `RCV1` | 4 characters |
| Entry count `n` | int32 |
| Per entry: sub-set, shape, corner mask, LOD | 4 x int32 |
| Per entry: drop point count, then the points | int32, then 3 x float32 each |
| Per entry: triangle count `t`, then `t * 24` floats | int32, then float32 |

- The shape is a number: `U` 0, `L` 1, `H` 2, `I` 3, `O` 4. Valleys apply to `L` (one corner), `I` (two corners) and `O` (four corners) blocks.
- The corner mask is a bit set for the inner corners the block replaces: 1, 2, 4 and 8.
- Each triangle is 3 vertices of 8 floats: position (3), normal (3), UV (2).
- LOD 0 is the near mesh and LOD 1 the far one. An entry without a LOD 1 reuses its LOD 0 mesh.
- **Drop points** mark where roof props would float over the valley. Cityworks removes a roof prop within 0.3 m in height and 0.1 m sideways of a point.
- Include a **mask 0 entry**, the plain block, for each family. Cityworks matches it against the game's own mesh to find the axes and whether V is flipped, so nothing in your file has to assume the game's axes. It must be the same block as the pack's own.

## Mixed styles

A **Mixed** zone has shops on the ground floor and homes (R+C) or offices (C+O) above. Cityworks gives a Mixed lot the styles whose **item name starts with `Mixed `** and keeps those styles off ordinary lots. Name them like this:

- `Mixed Altbau Brick` (shops below, homes above, in a residential family)
- `Mixed Kontor Slate` (shops below, offices above, in an office family)

Rules:

- The word `Mixed` and a space start the item name. `Mixed-Use Brick` does not count.
- A family needs both Mixed items and plain items. A family that holds Mixed items or plain items, but not both, gets no rule, so every lot there uses all of its styles.
- Cityworks counts one shop (3 jobs) for each building cell of a Mixed lot, so give every ground-floor cell a shop front.
- Add the sign spots for these items in `signage.txt`, so the shop fronts carry fascia boards and posters.

## Eras and heights

List in **`eras.txt`** the era of each style, oldest era first. The Style list then groups your styles under one heading per era. Each heading folds open, and ticking it ticks every style of that era:

```text
# <style>=<era>
Fachwerk=Before 1900
Altbau=1900-1930
Glass Tower=1990 to today
```

List in **`floors.txt`** the most floors each style reaches:

```text
# <style>=<most floors>
Fachwerk=4
Altbau=6
```

A lot keeps its style while it grows up to that height. A lot that grows taller rebuilds in a style that fits: first from the same mod, from the earliest era no older than the lot's own. A style you leave out has no limit. The Style box turns orange and shows the limit when the zoning's max floors is above every ticked style.

In both files, `<style>` is the item name with or without its last word, so `Fachwerk` covers `Fachwerk Brick` and `Fachwerk Slate`.

## Varied upper floors

The game gives every middle floor of a building the same row of the style's templates. A five-level block then repeats one facade four times. List in **`upper-rows.txt`** the items whose rows 2 to 5 are interchangeable floors:

```text
# <item>=<rows its middle floors step through>
Altbau Brick=2,3,4,5
Block Brick=2,3,4,5
```

Middle floors then step through those rows, starting from the game's pick, so neighbouring floors differ. The ground row, the top floor and the roof stay the game's. Rules:

- Give at least two numbers, separated by commas.
- It applies to residential buildings above the ground floor, and not to single houses or to Mixed lots (they keep their own rows).
- Design the listed rows to look right under and over each other. Cityworks may put any of them on any middle floor.

## Block variants

A style has eight rows of blocks, so every building of that style on one footprint looks the same. Block variants give the wall blocks other looks: other window frames, surrounds, sills, shutters, doors or timber figures, in the same openings. List in **`block-variants.txt`** the items that have them, and the family file in `variants\` that holds their meshes:

```text
# <item>=<file in variants\, without .bin>
Altbau Brick=Altbau
Altbau Slate=Altbau
```

Several items (the palettes of one style) can share one file. Each entry in the file is one block: its row, its shape, a **dress** and a **fit**, and its mesh. Cityworks gives each building one dress (dress 0 is the style as drawn) and each storey of it a fit, both picked from the lot, so a building keeps its look through saves and growth while two neighbours of one style differ. Rules:

- Keep the outline of the block and the openings where they are. Props, signs and glass of the original still sit on the variant.
- Variants share the weathering of the block they vary, so they cost the game's dirt pass nothing.
- Roof rows of mid-rise styles keep their own pieces. House blocks (walls and roof in one) can vary whole.
- The first entry of a file is the plain block of its first slot. Cityworks matches the import axes with it, as for roof corners.

The file format is in the Cityworks source (`BlockVariants.cs`, `ReadMesh`).

## Garages

The game's underground parking (the zoning panel's toggle, and automatic from 10 floors) works on any building that is not a house. For mod styles, Cityworks replaces the game's entrance block, which would be painted with your facade texture, by a garage portal on the street wall. Your pack needs nothing. Leave the street wall of an entrance tile plain enough for a 4.4 m by 3.0 m portal.

## Bus shelters

The game builds every bus stop from one prefab. When a loaded mod has a **prop whose prefab name contains `Bus Shelter`** (any capitals), Cityworks puts a copy of that shelter in every stop and hides the stop's own models. Stops that exist already are rebuilt. The first matching prop wins.

Cityworks turns your prefab by 90 degrees around the vertical axis inside the stop, so the stop's axis runs along the road. After you add a shelter, look at it in game: the open front and the bench should face the kerb. If they face the road, turn the model in your pack.

## Check the result

Start a city with your pack and read the log (F7, or `Player.log`). Cityworks writes one line per feature: "Roof corners: N families, M meshes, K styles", "Signage: N lots, M signs", "Bus stops: shelter ...". A line with fewer than you expect points at the list or the file name that did not match. Names must match the item name letter for letter, including capitals and spaces.

## Good to know

- **Item names are the key.** `signage.txt`, `roof-corners.txt`, `upper-rows.txt` and `block-variants.txt` use the name of the package. A typo drops that item without an error.
- **Files must sit in the mod folder root.** Cityworks looks beside `mod.json`, in the folder of the mod that holds the item.
- **A pack without these files still works.** Every feature checks for its file and skips what it does not find.
- **Features appear after the city loads.** Roof corners load when the game builds its building catalog. Signs and numbers come at `CityReady` and after each rebuild.
- **Keep sign spots on real walls.** Cityworks draws a flat quad at each spot. A spot inside a wall shows nothing.
- **Plates and signs hide from far away.** They switch off when the building is smaller than about 1 percent of the screen.
- **Cityworks reads your list files once per session.** Restart the game after you change one.
