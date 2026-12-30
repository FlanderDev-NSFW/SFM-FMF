# FMF 1.1.0

**Flanders Manaka Framework** for **Secret Flasher Manaka**: one screen for her clothes, restraints, placed objects, links,
outfits and every mod's settings - with a live preview of her. It replaces **RestraintHub's panel and phone app** (the restraint mods keep
working) and **Cosplay Loader** (its packs and saves keep working), and adds its own item packs.

## Requirements
- Secret Flasher Manaka (tested with v1.1.3)
- BepInEx 6 for IL2CPP (tested with build 738)
- Optional: Custom Missions v2 2.4.x (missions can then use clothes and restraints)

RestraintHub comes with FMF (`BepInEx/plugins/RestraintHub/`, version 2.8.0) - don't install it separately.

## Install
1. Extract the zip into the game folder (the folder with `SecretFlasherManaka.exe`). You get `BepInEx/plugins/FMF/` and
   `BepInEx/plugins/RestraintHub/` (an older RestraintHub there is replaced).
2. If you use **Cosplay Loader**: delete its DLL (`BepInEx/plugins/SFMCosplayLoaderMod.dll`) but **keep** the folders
   `BepInEx/plugins/ModCosplays` and `ModMaterials` - FMF reads them. FMF reminds you in game while the loader is still there.

Your saves keep everything: Cosplay Loader items in a save are carried over the first time you load it (see "Good to know").

## How to use
Press **U** (or TAB -> **FMF**). **Q / E** switch tabs, **Esc** closes.

| Tab | What |
|---|---|
| **Wardrobe** | all clothing - the game's and the packs' - by slot or by set (the game's sets first, then the packs'; **Wear the whole set** puts on every owned piece of a set), with pictures and search. Left click / Space: preview on her (undone when you close). Right click / Enter: equip / unequip. |
| **Restraints** | what she has equipped (lock state, settings) and what can go on. Right click / Enter: equip, or take off (not while locked). **P** locks / unlocks (the game's Handcuff Key opens a lock), **arrow keys** change a setting, **V** switches the restraint rules. |
| **Placed** | restraints placed in the world (Hogtie, Wall Restraint ...). **Place**: the screen closes and a copy follows the cross in the view, outlined green where it fits and red where not (with the reason) - tilt the view for nearer or farther, **← / →** turn it, **Enter** places it, **Backspace** cancels. Pick one up again here. |
| **Links** | chains, ropes and leashes between two connection points (see below): every link with its length and what it does now, the points on her and around her, and the selected link's kind, length (**← / →**, Shift 50 cm) and **Unhook** (right click / Del). **Hook a new link (H)**: aim at the two ends. |
| **Outfits** | saved outfits, shared by all saves: save what she wears, preview, wear (with or without its restraints), rename (F2), delete. |
| **Settings** | the settings of FMF and of every installed mod, with search; most change at once. |

The **live preview** of her: drag to turn her, the mouse wheel zooms, a right drag moves the view (it stays on her), a middle click
puts the view back.

### Links
A link is a chain, a rope or a leash (0.3 - 5 m) between two **connection points**, at most 8 at once:
- **on her:** FMF's **Nipple rings** (Wardrobe, Piercings & body, free), the game's collars and chokers, the game's nipple piercings, the
  restraint mods' rings and cuffs (ShockCollar, SpreaderBar, Yoke, Harness, Binders - their versions for FMF), and pack items that
  have them;
- **in the world:** FMF's **Floor ring**, **Wall eye** and **Post** (Placed tab - place them like the restraints), and the map's own
  **poles and railings**.

**Hook a new link** (Links tab, **H**): the view leaves her - **mouse** looks, **W A S D** fly, **Space / C** up and down, **Shift**
faster. Every point in view is marked (pink on her, blue placed, grey when full); aim at one and **click** (or Enter / F), then the
other end; a pole or railing is found under the cross. **K** switches chain / rope / leash, **right click** takes the first end back,
**Esc** returns to the Links tab. The new link is the ends' distance plus 20 cm long; change it in the tab.

What a link does:
- **To the world, it holds her:** she can't go further from its anchor than the link is long (nothing pulls her back). A link at a
  nipple draws that breast first (with BreastPhysics). While she is held, **doors and fast travel are refused**; when the game moves
  her anyway (a mission, loading, a fall) the link comes off.
- **Between two points on her** it is for looks: it never pulls her arms or legs (a breast end is drawn towards the other).
- A link can't be hooked through a wall. Links are **never locked**: unhook them in the Links tab, or hold the escape key (**V**,
  everything off). They come off by themselves when an end is gone (taken off, picked up). Saved with the game.

### Restraint poses (FMF 1.1)
FMF measures her body (how long her arms and legs are, how thick her neck, wrists and ankles are) and holds her arms and legs in
the poses restraints ask for, with natural limits for elbows, knees and ankles. It can also hold her hips, back and head, start
from her rest pose (so a pose is the same whatever she was doing before), and keep her hands and feet out of each other, her legs,
the restraint, the floor and walls. Restraints made for it (**Yoke 3.1**, **Spreader Bar 3.1**, **Hogtie 2.1**, **Wall Restraint
2.1**) size their rings and cuffs to her and leave her body to FMF; each has a `Pose.UseFmf` setting to go back to its own poser. A moment after such a restraint goes on, FMF checks it against her skin and writes the result to the log
(`BepInEx/LogOutput.log`, `[SFM-ACCEPT] pose:`).

The game's rules stay: only owned items can be equipped (buy them in the **PC Online Shop** - FMF pack items with a price are
sold there too), and clothes that cover her go on only near her coat (as in the game's own menu). A **locked** restraint comes off
only by struggling (hold **F**) or with the Handcuff Key.

## Settings
`BepInEx/config/FlanderDev.SFM.FMF.cfg` (created on the first start), also on the Settings tab:

| Setting | Default | |
|---|---|---|
| Items.EverythingAvailable | false | every FMF pack item is owned from the start |
| Packs.LiveReload | true | reload a pack while the game runs when its files change (for pack authors) |
| Pose.CheckOnPutOn | true | check a restraint against her skin a moment after it starts posing her, and log the result |
| Pose.BlendInSeconds / BlendOutSeconds | 1.0 / 0.6 | how long she takes to move into a restraint's pose and back out of it (0 = at once) |
| Pose.TwistShare | 0.5 | how much of a held hand's turn the forearm's twist bone takes |
| Pose.IgnoreMeshes / SkinMeshes | (names) | which of her meshes the body measurement leaves out / counts as skin |

The restraint keys and rules are in `BepInEx/config/FlanderDev.SFM.RestraintHub.cfg` ("Restraint keys & rules" on the Settings tab).

## Good to know
- **Saves:** FMF keeps its own items out of the game's save tables (its own keys hold them), so a save stays loadable without FMF.
- **Cosplay Loader saves:** its items are carried over to FMF on the first load. Items whose pack is missing or changed are **kept**
  in the save and carried over once the pack is back; Settings > FMF shows them (and can forget them).
- **Packs:** FMF packs go into `BepInEx/plugins/FMF/Packs/<pack>/`; Cosplay Loader packs stay in `ModCosplays`. Making a pack:
  `docs/PackFormat.md` in FMF's repository.
- **Missions:** Custom Missions v2 scripts can equip / unequip clothes (`FMF_*`, `docs/Missions.md`) and restraints (`RtHub_*`), and
  hear of links (`RtHub_Linked` / `RtHub_Unlinked`).
- **Links and performance:** about 0.35 ms a frame per link (8 links: about 3 ms).
- **Poses and performance:** about 0.1-0.2 ms a frame per restraint that poses only her arms or legs, about 0.4-1 ms for one
  that poses her whole body and keeps her hands clear (Hogtie, Wall Restraint). Measuring her and the skin check run in the
  background; the first measurement after a load takes about 0.1 s once.
- Saved outfits are files in `BepInEx/config/FMF/Outfits` (their picture is always the front view, whatever the preview shows); item
  pictures are cached in `BepInEx/cache/FMF/icons` - Settings > FMF > **Redraw pictures** makes them again (after her body or a pack changed).
- Escape inside a text field (search, outfit name) only leaves the field; a second Escape closes the screen.

Single-player / offline only. Code: MIT licence (`LICENSE.txt`).

## Building from source
- .NET SDK 8, and a copy of the game with BepInEx 6 IL2CPP started once: copy `Directory.Build.local.props.example` to
  `Directory.Build.local.props` and set `GameDir`. Then `dotnet build src/FMF/FMF.csproj -c Release`.
- `src/FMF` is the mod, `src/RestraintHub` the RestraintHub 2.8.0 API it ships (the restraint mods compile against it; since 2.6
  code mods also add clothing with it: `Hub.Register(Garment)`, see `Garment.cs`; since 2.7 connection points for links:
  `Connector`, `Hub.Link`, see `Links.cs`; since 2.8 poses: `PoseRequest`, `Hub.Pose`, `Hub.Body`, see `Pose.cs`), `tests/`
  its tests, `lib/SfmKit` a copy of the shared [SfmKit](https://github.com/FlanderDev-NSFW/SfmKit) library, `docs/` the developer
  notes, the pack format (`PackFormat.md`) and the missions reference (`Missions.md`).
