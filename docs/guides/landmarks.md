---
title: Adding landmarks
---

# Adding landmarks

A landmark is a signature building the player asks for on purpose: a castle, a cathedral, a city gate. Cityworks gives landmarks their own toolbar button and panel. A landmark card opens the landmark's own tool. The player draws a lot and paints its tiles in the lot designer, and the landmark plans itself on those tiles. The lot needs no demand: approve it and it gets built at once. The game builds it like any lot, with scaffolds and a crane, block by block. When it stands, people from the town come to visit it, land round it gains value, and a quarter in its style can grow up around it.

You will add one landmark to a content mod: a kit of parts, a texture sheet and a small JSON file.

## 1. The kit

A planned landmark is built from parts on the lot the player draws. The building tiles mark out the castle's rectangle; when it reaches the street, the street row stays free as a forecourt. The castle closes in a ring inside that rectangle the way real castles stand: a gatehouse in the front wall where a painted walkway meets it (in the middle when there is none), a tower on every outer corner (round bastions in front, tall square towers or a round keep behind), the palace hall across the back with a bower or a hall at each end of a wide one, halls or curtain walls on the sides, a long wall or a long range of halls split evenly with a tower between, and a raised garden terrace in the court with a fountain inside the gate. Parts sit on their walls' ground footprint, and a part that stops short of the one beside it runs on into it, so the ring has no gap from the street into the court. When the player approves the lot, Cityworks paints its tiles the way the castle stands: building under it, walkway on its court and through its gate out to the street. The game's own trees, lot props and car park then keep out of the walls, and planning the new paint gives the same castle. The castle planner (`"planner": "castle"`) asks for these parts, by file name:

| Part | Files |
|---|---|
| Palace hall | `palas_L18_st5` to `palas_L42_st6`: lengths 18, 24, 30, 36, 42 m, 5 or 6 storeys, its stair tower spot at the +x end |
| Stair tower | `stair_tower_H34`, `stair_tower_H40` |
| Gatehouse | `gatehouse_W18`, and `gatehouse_W12` for a small gate |
| Side hall | `knights_house_L12` to `knights_house_L36`, in 6 m steps |
| Bower | `bower_st5` |
| Curtain wall | `curtain_wall_L6` to `curtain_wall_L36`, in 6 m steps. The planner stretches them a little to close a gap |
| Towers | `corner_tower`, `square_tower`, `round_tower_big`, and `keep_round_H32`, `keep_round_H38` |
| Gate passages | `passage_D9`, `passage_D9_gate` and `passage_D6` (arches through a wing or a wall, kept for your own planners). The passage runs along y, 6 m wide in x |
| Court | `fountain`, and garden courts `court_12x12` to `court_36x36` |

Banners: give the landmark file a `"sway"` rectangle `[u0, v0, u1, v1]` in UV. Cityworks lifts the cloth inside it out of the castle's mesh and waves it each frame, more the further along u, and turns each part's banner to fly along +x of the castle, so every flag flies the same way. Draw the cloth from its pole (u0) to its fly (u1) on the +x side of the pole.

Draw each part in its own frame: metres, Z up, centred on its origin, its long side along x and its court side facing -y. Save each one as `<part>.lmk2` in a folder inside `Cityworks/landmarks/`, for example `castle-kit/`. The file is plain binary, little-endian:

| Part | Content |
|---|---|
| 4 bytes | `LMK2` |
| int32 | vertex count |
| int32 | index count, a multiple of 3 |
| per vertex, 8 float32 | position x y z, normal x y z, uv u v |
| per index, int32 | the triangles |

A Blender script can write it from any mesh:

```python
import struct

def write_lmk2(obj, path):
    me = obj.data
    me.calc_loop_triangles()
    uv = me.uv_layers.active.data
    normals = me.corner_normals
    index, verts, tris = {}, [], []
    for tri in me.loop_triangles:
        for li in tri.loops:
            p = me.vertices[me.loops[li].vertex_index].co
            n = normals[li].vector
            u = uv[li].uv
            v = (p.x, p.y, p.z, n.x, n.y, n.z, u.x, u.y)
            if v not in index:
                index[v] = len(verts)
                verts.append(v)
            tris.append(index[v])
    with open(path, "wb") as f:
        f.write(b"LMK2" + struct.pack("<ii", len(verts), len(tris)))
        f.write(struct.pack("<%df" % (8 * len(verts)), *[c for v in verts for c in v]))
        f.write(struct.pack("<%di" % len(tris), *tris))
```

## 2. The texture sheet

Lay the UVs out over your own sheet, from 0 to 1, and put it in `Cityworks/landmarks/textures/<name>/`:

| File | Content |
|---|---|
| `albedo.png` | Colour |
| `normal.png` | Optional normal map |
| `mask.png` | Optional mask: R metallic, G ambient occlusion, B detail, A smoothness |

Cityworks compresses each sheet the first time it loads and keeps the result, so later loads are fast. 4096 px is plenty.

## 3. The landmark file

One JSON file per landmark in `Cityworks/landmarks/`:

```json
{
 "name": "Romanesque Revival Castle",
 "group": "Castles",
 "card": "castle.png",
 "planner": "castle",
 "kit": "castle-kit",
 "textures": "burg",
 "width": 72, "depth": 84,
 "minWidth": 30, "minDepth": 36,
 "minFloors": 5, "maxFloors": 7,
 "minFootprint": 40,
 "quarter": "kind:My Town Pack/Old Town|kind:My Town Pack/Townhouse",
 "quarterRadius": 350
}
```

| Field | Meaning |
|---|---|
| `name` | The card's tooltip and the name in the lot designer's Style box |
| `group` | The tab it sits in. Landmarks with the same group share a tab |
| `card` | A square picture for the card, in the landmarks folder. 256 px is enough |
| `planner` | `castle`: plan it from the painted tiles with the kit |
| `kit` | The folder holding the `.lmk2` parts |
| `textures` | The folder in `Cityworks/landmarks/textures/` |
| `width`, `depth` | The lot the tool starts with, in metres |
| `minWidth`, `minDepth` | The smallest lot it accepts, in metres. A smaller lot gets no landmark and is refused at approval |
| `minFloors`, `maxFloors` | The height range on the floors slider. The castle uses it for the palace's storeys |
| `minFootprint` | The least share of the lot the footprint slider allows, in percent |
| `quarter` | Optional. Zoning styles, written as the Style box's tokens joined by `\|` (`kind:<mod title>/<kind>` or `pack:<mod title>`). New homes and shops near the built landmark take these styles when the player picked none and their building family has them |
| `quarterRadius` | How far the quarter reaches from the landmark's lot, in metres. 350 by default |

The landmarks folder also switches the Landmarks panel on (see [Switching Cityworks features on](features.html)).

### Without a planner

A landmark without a planner comes as whole buildings, one per lot size: `"meshes": "castle"` names a folder of `<width>x<depth>.bin` files (format `LMK1`: the 4 bytes `LMK1`, an int32 vertex count, then 8 float32 per vertex, three vertices per triangle). Such a landmark grows in a zone (`"zone": "C"`, `R`, `O` or `I`). Cityworks draws the size closest to the lot and scales it by up to a quarter to fit.

## What the player sees

A castle button in the toolbar's free slot opens a bar with one tab per group. Each tab shows its landmarks as cards. A card opens the landmark's tool: the bar stays, and the lot designer opens at the landmark's lot size, with its sliders held to the minimums. The player draws and paints the lot like any other. Once approved, the landmark rises through the game's construction stages, planned from the painted tiles. When the lot or its painted castle is too small, the Style box says so in red.

Approve, and the lot is built at once. It counts under parks in the budget.

A built planned landmark is a sight:
- **Visitors.** A fifth of the car trips the game sends out shopping from homes within its 2 km shopping reach drive to the nearest landmark instead. They park in its forecourt and drive home after the usual stay. Walkers who go out to sit somewhere come to it from twice as far as they would walk to a bench.
- **Land value.** The landmark lifts land value round it, the way a fine neighbourhood does, but over a wider area. In a test town, lots 150 to 300 m away went from 6.8 to 22.6 in three minutes of game time, while a control area far away went from 3.5 to 4.5.
- **Quarter.** With a `quarter` in its file, new lots in reach grow in those styles (homes and shops rebuilt on upgrade too), so an old town fills in round a castle.

## Good to know

- The choice is saved with the city, and the landmark comes back when the city loads.
- Each lot gets its own plan, so two castles on the same size of lot still differ.
- A landmark lot's car park holds a dozen visitor places, on the ground left free in front of the castle. Inside the walls the lot keeps only garden props: benches, planters, shrubs, roses and lamps.
- Every part in a planned landmark's kit is also a prop in the decorations panel, drawn with the landmark's own textures. Players can set extra towers, walls, halls and gardens around a landmark by hand. The save keeps each one by the id `<landmark token>/<part>`.
- Bulldozing the lot removes the landmark with it.
- Without Cityworks the lot keeps the game's own building. List Cityworks as a dependency.
- Cityworks logs `Landmarks: ...` and `Landmark <id> on lot <n>: ...` in `Player.log`, with the plan it chose, and a warning when a part or texture is missing.
