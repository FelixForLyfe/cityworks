---
title: Adding landmarks
---

# Adding landmarks

A landmark is a signature building the player asks for on purpose: a castle, a cathedral, a city gate. Cityworks gives landmarks their own toolbar button and panel. A landmark card opens the landmark's own tool. The player draws a lot, paints its tiles in the lot designer, and watches the landmark plan itself on those tiles. The lot needs no demand: approve it and it gets built at once. The game builds it like any lot, with scaffolds and a crane, block by block. When it stands, people from the town come to visit it.

You will add one landmark to a content mod: a kit of parts, a texture sheet and a small JSON file.

## 1. The kit

A planned landmark is built from parts, and only on the tiles the player painted as building. Walkway, vegetation and empty tiles stay the game's: paving, trees and grass. The planner cuts the building tiles into strips and gives each the part that fits it. A big painted area gets a ring of halls around a court terrace with towers on its corners, a two-tile strip a hall, a one-tile line a wall with towers. A walkway path painted through a wing gets a gate passage over it, and through a wall a gate tower. Tall square towers take the back corners and round bastions the front ones, so the castle rises toward its back. The castle planner (`"planner": "castle"`) asks for these parts, by file name:

| Part | Files |
|---|---|
| Palace hall | `palas_L18_st5` to `palas_L42_st6`: lengths 18, 24, 30, 36, 42 m, 5 or 6 storeys, its stair tower spot at the +x end |
| Stair tower | `stair_tower_H34`, `stair_tower_H40` |
| Gatehouse | `gatehouse_W18`, and `gatehouse_W12` for a small gate |
| Side hall | `knights_house_L12` to `knights_house_L36`, in 6 m steps |
| Bower | `bower_st5` |
| Curtain wall | `curtain_wall_L6` to `curtain_wall_L36`, in 6 m steps. The planner stretches them a little to close a gap |
| Towers | `corner_tower`, `square_tower`, `round_tower_big`, and `keep_round_H32`, `keep_round_H38` |
| Gate passages | `passage_D9` (an arch two tiles deep under a hall roof), `passage_D6` (a gate tower one tile deep). The passage runs along y, 6 m wide in x |
| Court | `fountain`, and garden courts `court_12x12` to `court_36x36` |

Banners: give the landmark file a `"sway"` rectangle `[u0, v0, u1, v1]` in UV. Vertices inside it sway in the game's wind, more the further along u, and Cityworks turns each part's banner to fly along +x of the castle, so every flag flies the same way. Draw the cloth from its pole (u0) to its fly (u1) on the +x side of the pole.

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
 "name": "Neuschwanstein Castle",
 "group": "Castles",
 "card": "castle.png",
 "planner": "castle",
 "kit": "castle-kit",
 "textures": "burg",
 "width": 48, "depth": 60,
 "minWidth": 24, "minDepth": 30,
 "minFloors": 5, "maxFloors": 7,
 "minFootprint": 40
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
| `minFootprint` | The least share of the lot built, in percent, so the ring of buildings closes |

The landmarks folder also switches the Landmarks panel on (see [Switching Cityworks features on](features.html)).

### Without a planner

A landmark without a planner comes as whole buildings, one per lot size: `"meshes": "castle"` names a folder of `<width>x<depth>.bin` files (format `LMK1`: the 4 bytes `LMK1`, an int32 vertex count, then 8 float32 per vertex, three vertices per triangle). Such a landmark grows in a zone (`"zone": "C"`, `R`, `O` or `I`). Cityworks draws the size closest to the lot and scales it by up to a quarter to fit.

## What the player sees

A castle button in the toolbar's free slot opens a bar with one tab per group. Each tab shows its landmarks as cards. A card opens the landmark's tool: the bar stays, and the lot designer opens at the landmark's lot size, with its sliders held to the minimums. The landmark appears on the lot while the player draws it. Painting tiles plans it again: the castle stands on the building tiles and nowhere else, so you shape it by painting. When the lot is too small, the Style box says so in red.

Approve, and the lot is built at once. It counts under parks in the budget. People who go out to sit somewhere come to it from three times as far as they would walk to a bench.

## Good to know

- The choice is saved with the city, and the landmark comes back when the city loads.
- Each lot gets its own plan, so two castles on the same size of lot still differ.
- Bulldozing the lot removes the landmark with it.
- Without Cityworks the lot keeps the game's own building. List Cityworks as a dependency.
- Cityworks logs `Landmarks: ...` and `Landmark <id> on lot <n>: ...` in `Player.log`, with the plan it chose, and a warning when a part or texture is missing.
