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

## Testing

`tests/missions/FmfTest` is the harness used to check these functions (command files, results in the log); not for players.
