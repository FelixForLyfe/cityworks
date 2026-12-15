---
title: Adding landmarks
---

# Adding landmarks

A landmark is a signature building the player asks for on purpose: a castle, a cathedral, a city gate. Cityworks gives landmarks their own toolbar button and panel. A landmark card opens the zoning tool on the landmark's zone, and the player zones a lot for it like any other building. The lot works like any lot of that zone, with jobs, workers and visitors. When its building is finished, Cityworks draws your landmark on the lot instead, in the size that fits the lot best.

You will add one landmark to a content mod: a set of meshes in a few lot sizes, a texture sheet and a small JSON file.

## 1. The meshes

Make the landmark in several sizes, one mesh per size, so a small lot gets a small castle and a big lot a big one. A generator script that plans the building for any width and depth is the easy way. Cityworks picks the size closest to the lot and scales it by up to a quarter to fit.

Save each size as `<width>x<depth>.bin` (metres) in a folder inside `Cityworks/landmarks/`, for example `castle/24x30.bin`, `castle/60x80.bin`. Width runs along the street, depth away from it.

The file is plain binary, little-endian:

| Part | Content |
|---|---|
| 4 bytes | `LMK1` |
| int32 | vertex count, a multiple of 3 |
| per vertex, 8 float32 | position x y z, normal x y z, uv u v |

Write it in Blender's space: metres, Z up, the origin at the middle of the ground, the front (the entrance) facing -Y. Every three vertices make a triangle. A Blender script can write it from any mesh:

```python
import struct

def write_bin(obj, path):
    me = obj.data
    me.calc_loop_triangles()
    uv = me.uv_layers.active.data
    normals = me.corner_normals
    buf = []
    for tri in me.loop_triangles:
        for li in tri.loops:
            p = me.vertices[me.loops[li].vertex_index].co
            n = normals[li].vector
            u = uv[li].uv
            buf += (p.x, p.y, p.z, n.x, n.y, n.z, u.x, u.y)
    with open(path, "wb") as f:
        f.write(b"LMK1" + struct.pack("<i", len(buf) // 8))
        f.write(struct.pack("<%df" % len(buf), *buf))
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
 "zone": "C",
 "meshes": "castle",
 "textures": "burg"
}
```

| Field | Meaning |
|---|---|
| `name` | The card's tooltip and the name in the zoning panel's Style box |
| `group` | The tab it sits in. Landmarks with the same group share a tab |
| `card` | A square picture for the card, in the landmarks folder. 256 px is enough |
| `zone` | The zone it grows in: `C` commercial (the default), `R` homes, `O` offices, `I` industry |
| `meshes` | The folder holding the `<width>x<depth>.bin` files |
| `textures` | The folder in `Cityworks/landmarks/textures/` |

The landmarks folder also switches the Landmarks panel on (see [Switching Cityworks features on](features.html)).

## What the player sees

A castle button in the toolbar's free slot opens a bar with one tab per group. Each tab shows its landmarks as cards in the decorations box. A card opens the zoning tool on the landmark's zone, with the landmark's name in the Style box. The player draws lots as usual. Each lot grows like any other, and once its building is done the landmark stands there.

## Good to know

- The choice is saved with the city. The picker copies it too: pick a landmark lot and the next lots you draw become that landmark.
- Leaving the zoning tool, or ticking a style in the Style box, ends the landmark brush.
- Bulldozing the lot removes the landmark with it.
- Without Cityworks the lot keeps the ordinary building of its zone. List Cityworks as a dependency.
- Cityworks logs `Landmarks: ...` and `Landmark <id> on lot <n>: ...` in `Player.log`, with a warning when the meshes or textures are missing.
