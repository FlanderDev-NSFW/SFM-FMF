# Clothing in Custom Missions v2 missions

With FMF installed next to **Custom Missions v2** (made for and tested with 2.4.0), mission scripts (`.code`) can list, check,
equip and unequip every piece of clothing FMF knows - the game's own costume parts and the items of FMF packs and Cosplay Loader
packs - and react when something is equipped or unequipped. The restraints keep their own functions, `RtHub_*`
([RestraintHub's mission reference](../../RestraintHub/docs/Missions.md)), which FMF provides as well.

Without FMF these functions do not exist, so check first:

```
if FunctionExists("FMF_Equip")
	...
```

## Item ids

An item's id never changes, whatever else is installed:

- the game's parts: `game/<series>/<number>` - e.g. `game/Cow/1` (Bell Collar), `game/SuitChic/0` (Suit A's shirt);
- FMF pack items: `<pack>/<item>` - e.g. `fmf.test/ring`;
- Cosplay Loader outfits: `cl/<folder>/<outfit>` - e.g. `cl/PetCollar/PetCollar`.

`FMF_Clothing()` lists them all, `FMF_Clothing("Neck")` those of one slot. `FMF_Name(id)` gives the name the player sees.

## Functions

Arguments can be passed by position or by name (`FMF_Equip(id="game/Cow/1")`). Functions that can fail return `false` (or
`null`) and keep the reason for `FMF_LastError()` in plain words, e.g. `Bell Collar is equipped already`,
`Test Ring is not owned (120 RP in the PC Online Shop)`, `You need to be near the coat to wear casual clothes.`.

| Function | Returns | Does |
|---|---|---|
| `FMF_ApiVersion()` | Number | the version of these functions (1); raised when functions are added or changed |
| `FMF_Clothing([slot])` | List | ids of all clothing, or of one slot: `Head`, `Face`, `Neck`, `Top`, `Bottom`, `Underwear`, `Arms & hands`, `Legs`, `Feet`, `Piercings & body`, `Accessories` |
| `FMF_Equipped()` | List | ids of what she has equipped now |
| `FMF_IsEquipped(id)` | Boolean | whether it is equipped |
| `FMF_IsOwned(id)` | Boolean | whether the player owns it (bought, or free) |
| `FMF_Name(id)` | String / null | its name |
| `FMF_Slot(id)` | String / null | its slot |
| `FMF_CanEquip(id)` | Boolean | whether `FMF_Equip` would work right now |
| `FMF_Equip(id)` | Boolean | equip it now |
| `FMF_Unequip(id)` | Boolean | unequip it now |
| `FMF_LastError()` | String | why this mission's last call with an id failed (`""` after a success) |

**The rules are the game's and the Wardrobe's:** only owned items can be equipped (a mission can't hand out what the player did not
buy), and a piece that covers part of her body goes on only within 1 m of her coat when the coat lies dropped nearby (the game's
coat rule). Unequipping always works. Equipping does not take anything else off - one item per call.

## Events

| Event | `_eventdata` | When |
|---|---|---|
| `FMF_OnEquip` | `id`, `name`, `by` | something was equipped |
| `FMF_OnUnequip` | `id`, `name`, `by` | something was unequipped |

`by` is the name of the mission that called `FMF_Equip` / `FMF_Unequip`, or `"player"` (the Wardrobe, an outfit, the game's own
menu). No events while the game loads a save or enters a stage (it dresses her from the save), and none for previews in FMF's
screen: what the player equips there counts when the screen closes.

```
listener = CreateEventListener("on_equip", "FMF_OnEquip")

on_equip:
	if _eventdata.id == "game/Cow/1"
		Log("She put the bell on: " + _eventdata.by)
```

## Links (RestraintHub 2.7, `RtHub_ApiVersion()` 2)

FMF's links - chains, ropes and leashes between connection points (README, "Links") - have `RtHub_*` functions too. A point is
named by its **key**, the same in the Links tab's log lines, the events and saves:

- on her: `cloth:<item id>#<point>` (`cloth:game/SuitLuxe/0#ring`, `cloth:fmf/nipple-rings#left`) or `worn:<restraint>#<point>`
  (`worn:ShockCollar#front`, `worn:SpreaderBar#left`);
- in the world: `placed:<placeable>@<stage>@<x,y,z in cm>#<point>` (FMF's floor ring, wall eye, post) or `map:<stage>@<x,y,z>`
  (a pole or railing of the map).

`RtHub_Connectors()` lists the points there now - so a mission does not build keys itself.

| Function | Returns | Does |
|---|---|---|
| `RtHub_Connectors([where])` | List | the points there now, each with `key`, `name`, `body` (on her: true), `free` (how many more links it takes); `where`: `"body"` or `"world"` for one kind only. Map poles and railings are not listed (they are found by aiming) |
| `RtHub_Links()` | List | the hooked links, each with `a`, `b` (keys), `kind` (`chain`, `rope`, `leash`), `length` (m) |
| `RtHub_IsLinked(a[, b])` | Boolean | whether a link is hooked at `a` (to `b`) |
| `RtHub_Link(a, b[, length][, kind])` | Boolean | hooks a link: `length` in m (0.3 - 5, 10 cm steps; default the points' distance + 20 cm), `kind` default `chain`. Refused when a point is not there or full, 8 links are hooked, the two are the same, or something solid is between them |
| `RtHub_Unlink(a[, b])` | Boolean | unhooks the link between `a` and `b`, or every link at `a` |
| `RtHub_SetLength(a, b, length)` | Boolean | changes a link's length (m) |

Failures keep their reason for `RtHub_LastError()`, e.g. `Choker takes no more links`, `something is in the way (door04_door2)`.

| Event | `_eventdata` | When |
|---|---|---|
| `RtHub_Linked` | `a`, `b`, `by` | a link was hooked: `by` = the mission's name, `player`, `load` (hooked again after a load) |
| `RtHub_Unlinked` | `a`, `b`, `by` | a link came off: the mission's name, `player`, `escapeKey` (the escape key), `gone` (an end was taken off or picked up), `moved` (the game moved her: a warp, a stage change) |

A link to the world holds her (she can't walk further than its length, doors and fast travel are refused); links on her alone are
for looks. Links are never locked: the player can always unhook them in the Links tab.

```
listener = CreateEventListener("on_unlinked", "RtHub_Unlinked")
points = RtHub_Connectors("world")
if points.Count() > 0
	if !RtHub_Link("cloth:game/GeneralUpperBody/0#ring", points[0].key, 1.5)
		Log(RtHub_LastError())

on_unlinked:
	Log("Off: " + _eventdata.a + " by " + _eventdata.by)
```

## Testing

`tests/missions/FmfTest` is the harness used to check these functions, the link functions included (command files, results in the
log); not for players.
