# FMF item packs - format 1

An FMF pack adds clothing and accessories to Secret Flasher Manaka without code: a folder with a `pack.json`, models (`.glb`) and
textures (`.png`). FMF shows its items in the Wardrobe next to the game's own, puts them on through the game's costume system and
draws them on her. Saves never contain FMF's numbers: a save made with a pack loads without it.

Status: format 1, clothing only (2026-11-27). Toys, inventory items and props come in later formats.

## Where packs go

```
BepInEx/plugins/FMF/Packs/<any folder name>/
  pack.json
  items/*.json          optional: one item per file (or list them in pack.json)
  models/*.glb
  textures/*.png
  icons/*.png           optional
```

All paths in the json files are relative to the pack folder and must stay inside it.

## pack.json

```json
{
  "format": 1,
  "id": "author.collars",
  "name": "Author's Collars",
  "author": "Author",
  "version": "1.0.0",
  "license": "CC BY-NC 4.0",
  "description": "Three leather collars.",
  "items": [ { "id": "red", "name": "Red Collar", "slot": "Neck", "model": "models/red.glb" } ]
}
```

| Field | | |
|---|---|---|
| `format` | required | `1` |
| `id` | required | lower-case letters, digits, `.`, `_`, `-`. Every item's id starts with it (`author.collars/red`): **never change it** once players use the pack - saves and outfits keep item ids |
| `name` | recommended | shown as the item's set; text or `{"en": "...", "ja": "..."}` |
| `author`, `version`, `license`, `description` | recommended | `license`: how others may use the pack's files |
| `items` | optional | a list of items (see below); items may also be files in `items/` |

## An item

```json
{
  "id": "red",
  "kind": "clothing",
  "name": { "en": "Red Collar", "ja": "赤い首輪" },
  "description": "Soft leather.",
  "slot": "Neck",
  "series": "GeneralUpperBody",
  "covers": [],
  "bonuses": { "strange": 0, "rp": 0, "dokidoki": 0 },
  "price": 300,
  "rank": 2,
  "model": "models/red.glb",
  "material": {
    "shader": "Standard",
    "textures": { "_MainTex": "textures/red.png", "_BumpMap": "textures/red_normal.png" },
    "colors": { "_Color": [1, 1, 1, 1] },
    "floats": { "_Glossiness": 0.4 }
  },
  "icon": "icons/red.png"
}
```

| Field | | |
|---|---|---|
| `id` | required | letters, digits, `.`, `_`, `-`; unique in the pack. **Never change it** once released |
| `kind` | optional | `clothing` (the only kind in format 1) |
| `name` | recommended | text or per language; English for now (following the game's language comes with the Wardrobe) |
| `description` | optional | text or per language |
| `slot` | recommended | the Wardrobe category: `Head`, `Face`, `Neck`, `Top`, `Bottom`, `Underwear`, `Arms & hands`, `Legs`, `Feet`, `Piercings & body`, `Accessories`. Missing: guessed from the bones the model is skinned to. Only `Feet` holds one item at a time; the rest layer |
| `series` | optional | the game's costume series the item's record joins (`GeneralHead`, `GeneralUpperBody`, `GeneralLeg`, `GeneralGenital`, `Sweater`, ... 21 names, see below). Missing: `GeneralHead` for Head / Face, `GeneralLeg` for Legs / Feet, else `GeneralUpperBody` |
| `covers` | optional | what it hides from onlookers, like the game's clothes: `chest`, `hip`, `crotch`, `back`, `hipcrouch`, or `everything`. Covering clothes follow the game's rules (e.g. only near the coat) |
| `bonuses` | optional | the game's costume bonuses: `strange`, `rp`, `dokidoki` (whole numbers) |
| `price`, `rank` | optional | price in RP and the rank needed; 0 = owned from the start. Sold in the PC Online Shop next to the game's parts; bought items are kept per save. The config switch `Items.EverythingAvailable` makes every item owned |
| `model` | required | a `.glb` (see Models) |
| `material` | optional | how it looks (see Materials). Missing: plain white |
| `icon` | optional | a PNG / JPEG for the Wardrobe; missing: FMF renders one from the model (with the Wardrobe, not built yet) |
| `connectors` | optional | points FMF's links (chains, ropes, leashes) hook to while she wears it - see Connectors |

## Connectors

A collar's ring, a cuff's D-ring: while she wears the item, each connector is a point in FMF's Links tab (and the aiming mode) that
a link can be hooked to - to an anchor in the world (it then holds her) or to another point on her (for looks).

```json
"connectors": [
  { "id": "front", "name": "Collar ring", "bone": "Neck", "offset": [0, 0.02, 0.06], "pull": "body", "capacity": 2 }
]
```

| Field | | |
|---|---|---|
| `id` | required | letters, digits, `.`, `_`, `-`; unique in the item. Saves keep it (`cloth:<item id>#<id>`): never change it |
| `name` | recommended | shown in the Links tab; missing: the item's name and the id |
| `bone` | required | the bone it moves with - one of her bones (as for models), or `Nipple_L` / `Nipple_R` (the game's piercing points; their +z points out of the nipple) |
| `offset` | optional | `[x, y, z]` in the bone's own coordinates (its scale applies: her Neck bone is scaled about 1.3, so 0.05 is about 6.5 cm); default `[0, 0, 0]` |
| `pull` | optional | what a link to the world does: `body` (holds her - the default), `breast-left` / `breast-right` (draws that breast first, through BreastPhysics), `none` (for looks) |
| `capacity` | optional | how many links it takes, 1-8; default 1 |

An error in a connector leaves the item out (as other errors do). FMF's own measured points for the game's collars are in
`src/FMF/Links/GameConnectors.cs` - a guide for offsets on the Neck bone.

## Models

- **glTF 2.0 binary** (`.glb`). FMF draws the first node that has a mesh and a skin, and that mesh's first primitive (as Cosplay
  Loader does). Required attributes: `POSITION`, `JOINTS_0`, `WEIGHTS_0`; `TEXCOORD_0` for textures. Normals are recalculated.
- **Bind it to her skeleton by bone name.** Joints named like her bones follow them; any other joint (a chain, a leash, a bow)
  becomes an extra bone under its nearest parent that is one of hers, placed as in the file. At least one joint must be hers.
  Her bones: `Hips`, `Spine`, `Chest`, `Neck`, `Head`, `LeftEye`, `RightEye`, `Selestia_hair_root`, `Shoulder_L/R`, `UpperArm_L/R`,
  `LowerArm_L/R`, `Hand_L/R`, the finger bones (`ThumbProximal_L` ... `LittleDistal_R`), `UpperArm_twist_L/R`, `LowerArm_twist_L/R`,
  `Breast_L/R`, `Breast_L/R.001`, `UpperLeg_L/R`, `LowerLeg_L/R`, `Foot_L/R`, `Toe_L/R`, `Butt_L/R` (the full list:
  `src/FMF/Logic/Packs/HerSkeleton.cs`).
- **Use her bind pose.** The inverse bind matrices are what places the mesh on a bone: model the item on her own skeleton in
  its bind pose (as the Cosplay Loader samples do) and export with the skin's inverse bind matrices. FMF reports how far the
  file's skeleton is from hers (`bind spread` in the log; 0 = hers).
- **Scale:** her proportions in metres (her neck is about 6.6 cm wide, 1.07-1.11 m up in the bind pose).
- No animations, no morph targets in format 1 (they are read but not used yet). Dangling parts do not swing yet.

## Materials

The same fields as Cosplay Loader's material specs, inline: `shader`, `textures` (shader property -> file), `colors` (property ->
`[r, g, b, a]`), `floats`, `vectors`, `keywords`, `doubleSided`, `transparent`, `renderQueue`.
- `shader`: a shader the game has; default `Standard`. **The game has no lilToon** - lilToon specs fall back to Standard.
  `Standard` takes `_MainTex`, `_Color`, `_BumpMap` (+ `_BumpScale`), `_Glossiness`, `_Metallic`, `_EmissionMap`, `_EmissionColor`.
- Only properties the shader has are set. Texture keys also accept `baseColor` (`_MainTex`), `normal` (`_BumpMap`), `emission`.
- Textures are PNG or JPEG, any size; normal maps are read as linear.

## The game's series

`GeneralHead`, `GeneralUpperBody`, `GeneralLeg`, `GeneralGenital`, `SuccubusCosplay`, `TacticalMaid`, `Ninja`, `Cultist`,
`NekoFril`, `Bunny`, `LatexPonyGirl`, `JumpSuit`, `LzJailer`, `Cow`, `WildBeast`, `SuitChic`, `SuitLuxe`, `Sweater`, `Glossy`,
`SchoolHoodie`, `SchoolGal`.

## Checking a pack

FMF checks every pack when the game starts and writes each problem to `BepInEx/LogOutput.log` (`packs: <folder>: error: <file>
[<field>]: ...`). An item with an error is left out; the others load. Without the game, in the mod kit:

```
./tools/dev.ps1 fmf check <pack folder>
```

Errors: a missing or unreadable file, a model FMF cannot draw (with the glTF reason), no joint named like her bones, an unknown slot,
series or body part, a negative price, a path outside the pack, a texture that is not PNG / JPEG, an id used twice. Warnings: a
missing name, version, license or material, a guessed slot, a field FMF does not know (often a typo).

## Live reload

While the game runs, FMF looks at the pack folders once a second. When a pack's files change (saved, added, removed), it waits until
they have stayed the same for a second, reads the pack again and shows "FMF: pack '...' reloaded" in the game's message line, with
the problems in the log as at the start:

- **Applied at once:** an item's model, textures and material. If she wears it, it is rebuilt on her; its icon is made again.
- **After a restart:** new or removed items, a new pack folder, and changes to an item's name, description, slot, coverage, price,
  rank or bonuses (they are part of the game's costume record, which is made at the start). The message names them.

Turn it off with `Packs.LiveReload = false` in `BepInEx/config/FlanderDev.SFM.FMF.cfg`.
