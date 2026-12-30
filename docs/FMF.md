# FMF - Flanders Manaka Framework (developer notes)

> Written in sfm-modkit, where FMF is developed with an in-game test bridge (`./tools/dev.ps1 ...`). The plan with all decisions:
> sfm-modkit `docs/plans/FMF.md`. **Status: spikes, not released.** Nothing here is for players yet.

## Spike 1 - clothing the game manages like its own, never saved (2026-11-26, L3 after the fix in spike 2)

**Question:** can an FMF clothing item live in the game's costume system (menu, equip motion, coverage) while the game's save never
holds its number, so a save written with FMF loads without it?

**How** (`Clothing/CostumeRecords.cs`, `Clothing/Wardrobe.cs`):
- At runtime FMF appends a plain `RCosplayParts` to the item's series (`MCosplay.dict[series].PartsRecords`), with the next free
  `Id`; its unique id (10000 x series + `Id`) depends on what else is installed (it was #33 here, ahead of NipplePiercings).
- **The game's own equip runs** (unlike NipplePiercings, which skips it): menu -> `InventoryPanelCosplayView.OnClickEquip` ->
  `PlayerCosplayManager.SetCosplayActive` -> `GameStateFacade.SetActiveCosplayParts` -> `PlayerCosplayManager.CalcCostumeEffect`.
  FMF only skips `CosplayController.SetActiveParts` / `IsActiveParts` for its numbers (the game has no body object; FMF draws
  the item) and answers `MCosplay.GetParts`, `IsBringCosplayParts` (owned) and `GetCosplayPartsOptionData` for them.
- Right before the game writes a slot (`SaveManager.Save` prefix) FMF reads what is worn from the game's table into its own key
  `FMF.Worn` (item ids, one per line) and takes its numbers out of `PlayerCosplayPartsDict`, `CosplayPartsReinforceEffectDict`,
  `CosplayReinforceLockState`, `CosplayPartsOptionDataDict`; the postfix puts them back. After `SaveManager.Load` FMF hands the
  saved ids to the game's table, and the game equips them when the stage starts (`SetupCostumeFromGameState`).
- Ids of items that are not installed stay in `FMF.Worn` until the player takes the item off (`Logic/WornSet.cs`).

**Evidence** (dev copy, slot 0, test item `fmf.spike/chest_band`: General (Upper Body), covers boobs + back, a magenta ring):
- **Menu:** listed with the game's "hides body parts" icon and its effect line. Equip far from the dropped coat: refused like the
  game's own Suit A shirt ("You need to be near the coat to wear casual clothes.", no change); next to the coat: equipped
  (trace: `OnClickEquip` -> `SetCosplayActive GeneralUpperBody #33 True` -> `SetActiveCosplayParts 10033 True` -> `CalcCostumeEffect`).
  With its coverage set to 0 it equipped anywhere - the coat rule is the game's rule for covering clothes.
- **Coverage:** `PlayerState.HiddenBodyPartsByCostume` 0 -> `Boobs, SideOrBackUpperBody (9)` - the same value the game's shirt
  gives (control: shirt on 9, off 0). Drawn on her chest (screenshot); clicking Equip again took it off (trace `... False`).
- **Save:** closing the closet: "3 entries of FMF records kept out of the game's tables", `FMF.Worn` = the item. Reloaded: worn,
  coverage 9, drawn - **but the reload was broken, and I did not look**: she stood outside the map at (-10.44, -3.39, -23.44) and
  the game logged ~290 NullReferenceExceptions per 120 frames (found in spike 2). The game makes a record's enhancement entries when it
  loads a slot, but FMF's record was added only after the load (see spike 2, "Why"), so `RCosplayParts.EffectIds` threw
  KeyNotFoundException for the worn record and the stage start stopped before she was placed. Fixed in spike 2
  (`CostumeRecords.EnsureEntries` adds them after every load); re-checked: the same save loads at the closet, 0 errors, coverage 9.
- **Without FMF** (FMF, NipplePiercings, PaimonPiercings and Cosplay Loader parked outside `plugins/`; Cosplay Loader would delete
  unknown ids and hide a leak, the piercing mods add their own records to the same series): the four tables have **no** id past the
  series' own 33, series length 33, coverage 0, **0** NullReferenceExceptions. FMF back: the item is worn again (its key survived).
- **Negative control** (`Plugin.DebugNoStrip` = true for one save): the same check finds 10033 in three tables, and the unmodded game
  logs **3254** NullReferenceExceptions (`InputResolver.Resolve`, Custom Missions' `Globals.Update`) - the Cosplay Loader corruption,
  reproduced. Snapshot restored afterwards.

**Not checked yet:** the item's `StrangeBonus` (3) did not show in `PlayerState.StrangeBonus` (it stayed 0; the menu showed
"Detection Risk +1%") - where the game applies costume bonuses is open. A new game after playing a save (the worn set is reset by
`Wardrobe.CheckOwner`). Equip motion outside the menu (the game's quick costume keys, if any). Cosplay Loader's `SetActiveParts`
prefix warns "failed to find asset 'FMF ...'" for the record (harmless, ends when FMF replaces it).

## Spike 2 - saves written with Cosplay Loader, after it is replaced (2026-11-26, L3)

**Question:** can FMF load a save Cosplay Loader wrote, once Cosplay Loader is gone, carry over what she wore and report - not
guess - what it cannot match?

**How Cosplay Loader numbers its outfits** (decompiled 2.2.1, `GltfBank` / `CosplayModel` / `MinimalGltf` / `CosplayPartInjector`):
it lists `ModCosplays/*` with `Directory.GetDirectories`, in each folder the `*.cosplay.json` files (else every `*.json`), and
appends every outfit that loads to its series, in that order. An outfit counts only if the descriptor has modelName (or name),
displayName, categoryType, glb and materialRef (or textures.baseColor), and its GLB is a glTF 2 binary whose first node with a mesh
and a skin has a first primitive with POSITION, JOINTS_0 and WEIGHTS_0. An unknown categoryType becomes GeneralHead.
`Logic/ClPacks.cs` reads packs by exactly these rules.

**Migration** (`Logic/ClMigration.cs`, `Clothing/ClLegacy.cs`), right after a slot is loaded, only while Cosplay Loader is not installed:
- The game's own records are assets from its files (positive instance ids); records a mod makes at runtime have negative ones. So the
  game's count per series is known, and every saved id past it is a leftover. Other mods keep theirs out of the save, and the game
  keeps an entry for every record, so the leftovers are all of Cosplay Loader's outfits of that save, in its order: the k-th smallest
  leftover of a series is the k-th outfit of that series. Only trusted when the counts match; otherwise reported.
- Mapped worn outfits go into `FMF.Worn` as `cl/<folder>/<model>` (FMF registers the packs' outfits as its own clothing; drawing them
  is spike 5). All leftovers are taken out of the game's four tables. The result is logged (`[SFM-ACCEPT] migration: ...`, warnings for
  what was not carried over) and in `Plugin.Status`.

**Evidence** (dev copy, slot 0; PetCollar - the second outfit in the loader's order - worn and saved with Cosplay Loader: snapshot
`cl-written`, ids 170004 ChainCollar / 170005 PetCollar; NipplePiercings and PaimonPiercings parked, see below):
- **Negative control** (Cosplay Loader removed, no FMF): the save holds 170004 / 170005 (PetCollar worn), she spawns **outside the
  map** at (-10.44, -3.39, -23.44) and the game logs 142-5948 NullReferenceExceptions. With Cosplay Loader: at the closet, 0.
- **FMF migrates:** "carried over 170004 = cl/ChainCollar/ChainCollar, 170005 = cl/PetCollar/PetCollar (worn)"; she is at the closet,
  0 errors, PetCollar worn as the FMF item. Saving: 9 FMF entries kept out, `FMF.Worn` = cl/PetCollar/PetCollar. That save without FMF,
  Cosplay Loader and the piercing mods: no leftover ids, 0 errors.
- **A pack removed since** (ChainCollar folder moved away): "NOT carried over in Sweater: 170004, 170005 (the save has 2 ..., the installed
  packs 1)"; PetCollar not put on; at the closet, 0 errors.
- **Cosplay Loader still installed:** FMF registers none of its outfits and migrates nothing; its PetCollar stays worn; 0 errors.
- The dev copy's save also held ids past the game's records in GeneralHead (#9), SuccubusCosplay (#6-8) and Glossy (13) - leftovers of
  packs from the play copy it was copied from. They were reported as not carried over and taken out.
- Unit tests: `ClPacks` (descriptor and GLB rules, order, notes) and `ClMigration` (rank mapping with offsets and gaps, a removed pack,
  ids outside every series, names that cannot be ids). 34 tests pass.

**Found on the way - NipplePiercings 1.0.2 and PaimonPiercings break loads without Cosplay Loader:** with a piercing worn and
Cosplay Loader not installed, she spawns outside the map and the game logs ~280 NullReferenceExceptions per 120 frames (control:
nothing worn - fine). For all measurements above the two mods were parked.

**Why (checked on a second game copy, `D:\Repos\sfm-check-game`, exe renamed `SFMCheck.exe`, so the other session's dev copy stayed
untouched):** the game creates a record's enhancement entries when it loads a slot - but only for records that exist then, and
`MCosplay.dict` is lazy (null at the title). Cosplay Loader injects at the title and so initialises it there; then NipplePiercings
adds its records before the load and gets entries (fine). Without Cosplay Loader its records come after the load: no entries, broken.
Calling `MCosplay.CheckInitialize()` at the title without Cosplay Loader made it fine again. FMF has the same timing (its records were
added during the stage start in spike 2, which is why `EnsureEntries` was needed); done for FMF in "Records at the title" below.

**Not checked yet:** an outfit whose GLB passes FMF's check but fails one of the loader's deeper ones (accessor types) - the counts would
then differ and the series is reported, not mis-mapped; a save from a game with Cosplay Loader and another mod that leaves ids in the
save (reported as a count mismatch).

## Records at the title (2026-11-26, L3)

**Why:** spike 2 found that the game makes a record's enhancement entries on a load only for the records it has then, and that
`MCosplay.dict` is null at the title without Cosplay Loader - FMF's records came after the load and lived on `EnsureEntries`.

**How:**
- `CostumeRecords.InitializeAtTitle` (as NipplePiercings 1.0.3): once the title menu is up (`TitleSceneView.Instance`) and the list is
  still null, `MCosplay.CheckInitialize()` once (a failure is logged once; the records then come after the load as before). `TryAdd`
  appends them there. **Not with Cosplay Loader installed** (`ClLegacy.Installed`): it initialises the list itself, and a mod that does
  it first gets its records before the loader's outfits, whose ids the loader keeps in the save. FMF then appends after them.
- **The migration reads the save file** (`Logic/SavedCostumeTables.cs`, `ClLegacy.ReadSlot`). With the records there before the load,
  the game gives them entries in the loaded tables, so those tables are no longer "what the save holds". First run, still going by the
  tables: FMF's, NipplePiercings' and PaimonPiercings' ids (10033..10046) were reported as Cosplay Loader outfits "NOT carried over" and
  taken out, and FMF's own pack records 170004 / 170005 (the same numbers as the loader's) were taken for the loader's; the three safety
  nets put back 9 + 24 + 2 entries. Now: `ES3.LoadRawString(SaveRapper.currentDataPath)`, the ids of the four tables at the top level of
  `GameStateData` (bare integer keys; tables of the same name inside loadouts are skipped). A slot without a file (a new game loads its
  empty slot first) has nothing to migrate. If the file cannot be read: the loaded tables without the ids of the records there are now,
  with a warning (a loader id with such a number is missed then).
- A leftover id that a record has now (FMF registers the packs' outfits, so usually the same numbers) gets the game's default entries
  (`RecordEntries.Write(reset: true)`); the others are taken out as before. What she wore of them still comes from the save's
  equipped table (read from the file too).
- `Wardrobe.ToGameTable` writes the worn set before the safety net: on a load the game makes **no equipped entry** for a record the
  save lacks (after `load-save 0`, `EnsureEntries` added only "10033 equipped"; the effects and lock state of 10033 the game had made).
  `EnsureEntries` now names what it adds (`[SFM-ACCEPT] clothing: N entries of FMF records added ...: <uid> <table>`) and counts it
  (`Plugin.Status`: "entries added by FMF").

**Evidence** (dev copy; snapshot `fmf-title-before`, restored afterwards, `snapshot diff`: no changes; NipplePiercings 1.0.3 with the
crystal worn and PaimonPiercings worn in every run below):
- **No Cosplay Loader**, launch -> title: "the game's costume list initialised at the title (21 series)", FMF's records appended there
  (10033; Sweater 170004 / 170005 for the two packs), then NipplePiercings (10034..10045) and PaimonPiercings (10046).
  - `load-save 0`: at the closet (0.22, 0.01, -1.83), piercings drawn (screenshot), 0 exceptions in the 120 frames after it, FMF's
    safety net added 0 and the piercing mods' none. Migration: 170004 / 170005 carried over (slot 0 was written with Cosplay Loader:
    its two outfits, neither worn), the old leftovers in GeneralHead / SuccubusCosplay / Glossy reported and taken out, "2 that records
    have now set back to the game's defaults (save file: 207 costume ids)".
  - New Game (Original, empty slot 4): at home (0, 0, 0) (screenshot), 0 exceptions, the game made all three entries for every mod
    record itself (FMF added 0), "nothing to migrate (no save file yet (a new game))".
- **With Cosplay Loader:** no initialisation by FMF (negative control for the gate); "[CosplayInject] Injected 2 part(s) into 'Sweater'"
  comes before FMF's record, then the piercing mods. Slot 0 at the closet, New Game at home: 0 exceptions, 0 errors each, nothing added.
- **Spike 2's migration** (snapshot `cl-written`: PetCollar worn, saved with Cosplay Loader; the loader parked):
  - negative control without FMF: 279 "PartsRecordsのLengthを超えています id:5 records.Length:4" in 120 frames and a
    NullReferenceException in `CalcCostumeEffect` during the stage's costume setup (she was placed this time - the piercing mods'
    title initialisation; in spike 2 she stood outside the map).
  - with FMF: "carried over 170004 = cl/ChainCollar/ChainCollar, 170005 = cl/PetCollar/PetCollar (worn)", "load: 1 worn
    (cl/PetCollar/PetCollar)", 170005 equipped in the game's table, at the closet, 0 exceptions, no safety net added anything.
  - saved by closing the closet: FMF 9 / NipplePiercings 36 / PaimonPiercings 3 entries kept out. The slot file (decrypted, read with
    `SavedCostumeTables`) went from 207 to 188 ids: exactly the 19 leftovers gone, no new id; `FMF.Worn` = cl/PetCollar/PetCollar.
- Unit tests: `SavedCostumeTables` (the game's layout, nested tables skipped, a null table, a file cut at any point refused, a key that
  is not a number) - 45 pass. The reader on the real slot 0: 207 ids in 7 ms.

**Not checked yet:** the fallback when the slot file cannot be read (only by reasoning); a loader id that now belongs to *another* mod's
record (the reset path ran for FMF's records only); a second load in the same running game after the migration.

## Spike 3 - RestraintHub inside FMF, the restraint mods unchanged (2026-11-26, L3)

**Question:** can RestraintHub's logic run inside FMF while the released restraint mods - compiled against RestraintHub 2.x and
requiring it by GUID - keep working without a rebuild?

**How** (copied from `mods/RestraintHub` 2.4.0 at `4ffb1b5`, which stays untouched):
- `src/RestraintHub` - a second project in this repository, assembly `RestraintHub`, plugin `FlanderDev.SFM.RestraintHub` **2.5.0**
  (satisfies the mods' `^2.0.0` .. `^2.4.0`). It holds only the API (`Hub.cs`: `Hub`, `HubItem`, `Wearable`, `Placeable`, `PlaceSpot`,
  `Placed`, `SaveSlot`, `RestraintSetting`; `BodyParts` / `Blocks`; the pure `TapOrHold` and `PlacedRecord` they use) and the config
  (`Plugin`, same file `FlanderDev.SFM.RestraintHub.cfg`, `Plugin.BlockEachOther` which MagicCircle reads). Where the API called into
  the logic it calls `Backend` (delegates FMF sets; safe defaults without FMF). `[assembly: InternalsVisibleTo("FMF")]`.
- `src/FMF/Restraints` - everything else of the hub (controller, panel, worn list, input and save hooks, locks, missions, placements,
  phone app, effect anchors, game cuffs, keys, `Logic/`), in its old namespace `RestraintHub`, so it needed no edits. `HubHost.Start`
  does what the old `Plugin.Load` did after the config (Harmony patches, `HubController`, Custom Missions, phone app) and sets `Backend`.
  FMF declares a hard dependency on the RestraintHub plugin and starts the host from its `Load`.
- Binary check: every public type and member of the installed 2.4.0 DLL that is missing from the new API belongs to the logic
  (controller statics, logic classes, phone windows); none of them is used by a restraint mod (grep of all ten).

**Evidence** (dev copy, slot 0; the old `plugins/RestraintHub` moved out, the shim's DLL in its place, FMF deployed; the restraint mods
are the installed builds, nothing rebuilt):
- Load: "Loading [RestraintHub 2.5.0]", "ready (the API; the restraint logic runs in FMF)", FMF "the restraint logic runs in FMF", then
  all ten register (Binders, Harness, Hogtie + HogtieDevice, MagicCircle, NippleTether, ShockCollar, SpreaderBar, WallRestraint +
  WallRestraintFitting, Yoke). No load error; the load report has only the 3 known third-party warnings. At the closet, 0 exceptions.
- SpreaderBar through the hub, as a player: `U` -> "panel: open (Wearables)"; click "Spreader Bar" -> "put on: SpreaderBar", locked;
  the worn list "> Spreader Bar (F, +/- width, P lock)"; `+` -> "width: 26,0 cm" (negative control: an unbound key, no width line);
  F held outside the closet's area -> "attempt: success", "spreader bar removed". Yoke from the panel -> "put on: Yoke",
  "RtHub_Applied Yoke by player", ShockCollar moved its collar above the yoke's ring. Both worn, saved at the closet (hub, SpreaderBar,
  Yoke save lines), reloaded: SpreaderBar and Yoke locked again, at the closet, 0 exceptions.
- **Negative control** (the shim without FMF): the mods still load and register (the dependency is satisfied), but `U` opens no panel and
  the saved spreader bar is not restored ("Unlocked") - the logic runs in FMF, not in the shim.
- RestraintHub's 74 unit tests pass against the split sources (`tests/RestraintHub.Tests`), FMF's 45.

**Found on the way:**
- `./tools/dev.ps1 deploy FMF` read the project reference `..\RestraintHub\RestraintHub.csproj` as the *old* RestraintHub mod
  (`mods/RestraintHub`) and deployed that over the shim; the shim had to be copied in after deploying. **Fixed in the kit (2026-11-26):** a
  project reference inside the mod's own `src/` is a plugin the mod ships (`ModDependencies.Bundled`): `deploy` / `cycle FMF` put
  `src/RestraintHub` into `plugins/RestraintHub`, and `package FMF` adds `BepInEx/plugins/RestraintHub/` (DLL, XML docs, licence) to the
  zip. A restraint mod's hub (`SfmUsesRestraintHub`) is FMF while the kit has `mods/FMF` (`BuildCommands.HubMod`), and a dependency's
  own plugins come along too: `cycle SpreaderBar` deploys FMF, its RestraintHub plugin, SpreaderBar (verified below).
- The hub panel's last visible row can sit half under the list's edge; a click there did nothing (once with Spreader Bar). The old panel,
  to be replaced by FMF's UI.

**Checked afterwards:** see "Spike 3's leftovers" below (placeables, missions, phone app, FMF installed over an existing hub).

## The kit switched over to FMF as the hub (2026-11-26, L3)

FMF replaces RestraintHub, so the kit stopped building and running the old hub:
- **Build:** `build/SfmMod.targets` (template and every restraint mod) compiles a mod with `SfmUsesRestraintHub` against
  `..\FMF\src\RestraintHub` when it exists, else `..\RestraintHub` (a lone checkout), else `lib/RestraintHub` (CI, the released hub).
  All ten restraint mods build against FMF's API.
- **Deploy / cycle / package --with-deps:** the hub dependency is FMF, with the RestraintHub plugin it ships.
- **`mods/RestraintHub` is frozen** at 2.4.0 (`4ffb1b5`, never pushed; players have 2.3.2). Its 2.4 changes reach players inside FMF
  (RestraintHub 2.5.0 = the API, the logic in `src/FMF/Restraints`). Hub changes are made here, not there.
- **What waits for FMF's release:** RestraintHub itself, and ShockCollar (it requires `^2.4.0`). Local builds of restraint mods now
  reference RestraintHub 2.5.0.0, so a zip for players on the released hub must come from CI (which compiles against `lib/RestraintHub`).

Evidence (dev copy, slot 0, after `cycle SpreaderBar --load 0`): deploy lists FMF, "RestraintHub (shipped with the mod)", SpreaderBar;
log "Loading [RestraintHub 2.5.0]", "ready (the API; the restraint logic runs in FMF)", FMF "the restraint logic runs in FMF", 11
registrations; 0 exceptions in 120 frames at the closet; `U` -> panel; click "Spreader Bar" -> "put on: SpreaderBar", state Locked. Before
the deploy fix the same cycle deployed FMF without its plugin, the old 2.4.0 loaded and FMF failed with `TypeLoadException:
RestraintHub.Backend` (the control). New load warnings: none from the switch (Texture_Replacer, ShockCollar's `get_Rig` and the hub's
`PlayerIsAttachMapHandcuffs` patch warning are the same code as before).

## Spike 3's leftovers - the rest of the hub on FMF (2026-11-26, L3)

On the second game copy (`D:\Repos\sfm-check-game`, `SFM_GAME_DIR`), which plays like a player's game: the restraint mods are the
builds installed there (Binders / Hogtie / SpreaderBar / WallRestraint / Yoke 2.0.0, Harness 2.1.0, NippleTether 2.1.0, MagicCircle
0.1.0, ShockCollar 0.2.0) with RestraintHub 2.4.0, Custom Missions v2, BreastPhysics, NipplePiercings. Slot 0.
- **FMF over an installed hub:** the zip from `package FMF` unpacked over the game folder, as a player would. `plugins/RestraintHub`
  then has one `RestraintHub.dll`, 2.5.0.0 (the zip replaces it in place); files the zip does not ship stay from the old install
  (`RestraintHub.pdb`, `README.md`, `phone-icon.png`). Load: "Loading [RestraintHub 2.5.0]", FMF "the restraint logic runs in FMF",
  "phone: RestraintHub app registered", all 11 items registered, 0 exceptions at the closet.
- **Placeables (Residence):** Hogtie refused where it should ("the floor is not level there (-0.36 m at 'Terrain')", "something is in
  the way (Kerb_Stone_5m_01_LOD0)"), then "placed: HogtieDevice on Residence at (-25.50, -0.11, -117.80)"; F at it -> "used:
  HogtieDevice", hogtied in the device (screenshot), `RtHub_Applied by=player` in the mission; F held -> "free: HogtieDevice",
  `RtHub_Removed` / `RtHub_Escaped by=struggle`. WallRestraint refused with reasons ("no wall in front of her", "not flat"),
  then "place: ok on 'BG_House_04_Collider'" -> placed at (-24.45, -0.05, -118.00); F -> "used: WallRestraintFitting -> WallRestraint",
  "locked to the wall" (screenshot); F held -> free, events by struggle. Both placed, saved at the closet ("2 placed objects"),
  restart + load -> "load: 2 placed objects", travel -> "stage Residence: 2 placed objects shown"; the Hogtie used again after the
  load; panel "Hogtie [1 here]" / "Pick up: Hogtie" -> "picked up" for both, objects gone. 0 exceptions after the load.
- **Missions** (RestraintHub's `tests/missions/RtHubTest`): `RtHub_List` all nine, `CanApply` Hogtie true / WallRestraint false "no
  wall in front of her", `Apply Yoke` no struggling 15 s -> owner RtHubTest, `Remaining` 14.95, `Settings` [width], `Set width 120`
  refused while the yoke closes ("the yoke is not closed yet"), then 35.2 -> 120; F held did not free her; "Yoke taken off (timer)",
  `RtHub_Removed by=timer`. Control: `Apply Yoke` with struggling -> F held -> "struggled free", `RtHub_Removed` + `RtHub_Escaped by=struggle`.
- **Phone app:** TAB -> the hub's app -> Restraints lists the 7 wearables and 2 placeables; "Spreader Bar" -> "put on: SpreaderBar",
  "Done: Spreader Bar", row "[on]", HUD list (screenshot). Config -> Restraint mods (the ten, RestraintHub among them) / Other mods.

**Found:**
- **WallRestraint refuses every wall while ShockCollar is worn** (not FMF): same spot and pose at `BG_House_04_Collider`, collar on ->
  "the wall is not flat there (11.9 cm bump)", collar off -> "place: ok ... bump 0". ShockCollar draws its collar under a scene root
  object (`/ShockCollar`); WallRestraint's wall probe (`DepthProbe.SampleWithout`) hides only the renderers under the player, so the
  collar is measured as part of the wall. Harness (released) is refused the same way: every mod draws under a DontDestroyOnLoad root.
  **Fixed in WallRestraint 2.0.1** (`75ffbe4`, the release session, L3): the probe hides every renderer of the DontDestroyOnLoad scene
  (the map and placed objects are in the stage scene). Committed, not pushed - pushing releases it, the user's call.
- The first `U` straight after a map change did nothing; after 60 frames it opened the panel (twice). The hub's key reading during the
  stage start - minor.
- The second copy's missions catch her during tests (the *hunted* hunters handcuffed her and took her to MyPark): park `hunted`,
  `police_hunt`, `CaughtRestrained`, `Dial A Kidnapper` while testing there.
- For the release zip: a `README.md` in `plugins/RestraintHub` saying it belongs to FMF would replace the old hub's README.

## Spike 5, part 1 - a glTF reader (2026-11-26, L1)

**Why:** Cosplay Loader outfits without the loader are worn but not drawn; FMF needs its own GLB reading (the loader's code has no
known licence, so it is written from the Khronos glTF 2.0 specification).

**What** (`src/FMF/Logic/Gltf/`, plain C#, no Unity):
- `GlbFile` - the GLB container (header, JSON chunk, BIN chunk, other chunks skipped).
- `GltfModel` - the JSON as objects (System.Text.Json, which the game's runtime has), every index reference checked; errors name the
  property ("nodes[0].mesh = 7, but meshes has 0 entries").
- `GltfData` - buffers (BIN chunk, base64 data URIs, files next to the model through a callback; no `..` or rooted paths) and the
  accessor reader: byteStride or tightly packed, matrix columns of 1- / 2-byte components padded to 4 bytes, normalized integers,
  an accessor without a bufferView = zeros, sparse values, bounds checks naming the accessor.
- `SkinnedPart` - one skinned primitive: positions, normals / tangents / UV0 when present, 4 joints + weights per vertex (weights
  scaled to sum 1; a weighted joint outside the skin, a negative weight, a vertex without weight are errors), triangles (strips
  and fans become lists; points / lines refused), the skin's joints by name with parents, rest world matrices and inverse bind
  matrices, morph target position deltas. `FirstSkinned` = Cosplay Loader's rule. `RestPosed` = the vertices in the file's own
  rest pose.
- `UnityAxes` - mirror X like the loader: points (-x, y, z), matrices S M S, rotations (x, -y, -z, w), winding swapped, tangents
  (-x, y, z, -w) (derived; the loader recalculates tangents), and `FlipV` for textures loaded top row up.

**Evidence:** 48 new unit tests (FMF.Tests 93 / 93): a hand-built skinned triangle with a Hips -> Spine chain (positions, UVs,
normalized byte weights, joint parents, rest pose, inverse bind, the embedded image, the material), interleaved and sparse accessors,
normalized types, padded MAT2, strips / fans, a base64 buffer, and broken files (not a GLB, version 1, cut off, glTF 1.0, a dangling
reference, an index / joint past the end, a vertex without weight, a missing or wrongly typed attribute, an accessor past its view,
a view past its buffer, a buffer longer than the BIN chunk, a uri outside the folder). Axes: a point moved by a matrix and mirrored
equals the mirrored point moved by the converted matrix. The installed packs (read from the dev copy, never copied; skipped without a
game folder, e.g. in CI):
- ChainCollar: 24,324 vertices, 47,500 triangles, 39 joints, 1 embedded image, read in 15 ms.
- PetCollar: 8,980 vertices, 17,848 triangles, 68 joints with Hips, Spine, Chest, Neck, PetLeashSeg_000, read in 5 ms.
- Both match the counts docs/knowledge/cosplay-loader.md recorded earlier from the files. Posed with their rest pose, both are at
  the game's scale (ring 6 cm across at y 1.07..1.11 m; the leash sticks out forward along +Z to 1.56 / 1.74 m).

**Next (part 2, in game):** build a `SkinnedMeshRenderer` from a `SkinnedPart` (UnityAxes), bind its joints to her bones by name
(her bones have `PlayerBoneScaleAdjuster` objects between them), the material from the pack's spec on a shader the game has, built
when first worn and cached; pass = both collars drawn on her and following her while walking, a migrated save shows them, nothing
without FMF; then time the start and the first equip against Cosplay Loader.

## Spike 5, part 2 - Cosplay Loader outfits drawn by FMF (2026-11-27, L3)

**How** (`Clothing/GlbDrawing.cs`, pure math in `Logic/Gltf/Rebind.cs` and `Logic/ClMaterials.cs`):
- The GLB is read with part 1's reader and mirrored into Unity's axes; UVs flipped for `ImageConversion.LoadImage` (top row up).
- **Binding** uses the game's own bind poses: her body renderer (`PlayerAvatarObjectReferencer.bodyMeshRenderer`, 78 bones, root
  Hips) gives each bone name its bind pose B. A model joint with the same name keeps B, and its vertices are moved into the body's
  bind space by C = B^-1 * IBM, so they sit relative to the bone exactly as authored. Joints she lacks (the leash segments) become
  proxy bones under her bones, placed as the model places them. The "spread" says how far the model's skeleton differs from
  hers (both samples: 0.0000 - they are the game's skeleton).
- **Material** from the pack's spec in `ModMaterials` (table by name, as the loader): its shader if the game has it, else
  `Standard` - the game has no lilToon (`Shader.Find("Hidden/lilToonOutline")` = null, as Cosplay Loader found); only properties the
  shader has are set; `_NORMALMAP` switched on for Standard when a normal map is set (Cosplay Loader does not).
- **Lazy:** built the first time the game shows the item's body object (`BodyObjects.BuildShown`), once per avatar; the GLB, specs
  and textures are cached. A failure is logged once and nothing is drawn.

**Evidence** (second game copy, slot 0; Cosplay Loader parked):
- **Through the game's menu:** TAB -> Inventory -> Costume -> "Adult Sweater" lists "Chain Collar" and "Pet Collar" next to the
  game's items; Equip on Pet Collar -> "drawn: cl/PetCollar/PetCollar - 8980 vertices, 17848 triangles, 4 joints on her bones + 64
  proxies (root Hips), bind spread 0,0000; material: Standard (Hidden/lilToonOutline is not in the game), 2 textures, 6 values";
  the button lit like the game's worn Panties, effect "Detection Risk +3%" (screenshot). Close-up: the red collar with its blue band,
  ring and tag on her neck at the right size (screenshot).
- **ChainCollar** (24,324 vertices, 39 joints): "4 joints on her bones + 35 proxies, bind spread 0,0000", black collar with the
  chain (screenshot); read 9 ms, total 34 ms. PetCollar: read 35 ms, material 45 ms, total 102 ms.
- **Control:** switched off (`SetCosplayActive Sweater 5 false`) the red collar is gone from her neck (the game hides the body
  object); with Cosplay Loader installed FMF draws nothing ("0 drawn", the loader's own records).
- **Follows her:** walking 2.7 m from the closet to the PC (neck z -1.82 -> 0.89), sampled every ~10 frames: the distance from her
  Neck bone to the drawing's bounds centre stayed 1.08..1.10 m (the rigid 1.7 m leash; its direction turns with her neck). At the
  PC: the collar on her neck (screenshot).
- **Migrated save** (snapshot `cl-written`, PetCollar worn with Cosplay Loader): "carried over ... 170005 = cl/PetCollar/PetCollar
  (worn)", body object on, drawn at the stage start, 0 exceptions in 120 frames (screenshot).
- **Time against Cosplay Loader** (CollarAsset parked in both): title 16.4 / 16.5 s with FMF, 16.8 / 16.2 s with the loader (no
  difference within noise); slot load 4.5 / 4.5 s with FMF (building the worn collar included) against 4.9 / 4.9 s with the loader.
  The loader parses every GLB at start (`GltfPreloader`, a MonoBehaviour started with the plugin); FMF builds an outfit when first
  worn.
- Unit tests: 110 / 110 (Rebind: identical, offset and turned skeletons, proxy locals, skinning at bind reproduces the model;
  ClMaterials: fields, aliases, duplicates).

**Found / not done:**
- The leashes stick straight out forward (their rest pose): nothing moves the leash bones - the descriptors have no `dynamic`, and
  CollarAsset (which drives them through Cosplay Loader) is not supported (plan: accepted). Jiggle / dynamic bones are open.
- Standard looks flatter than her toon-shaded body (Unity-Chan Toon Shader `Toon_DoubleShadeWithFeather`); mapping lilToon specs
  onto that shader is a later improvement.
- Not checked: outfits that move (no sample has animations or `dynamic`), many packs at once, a model whose skeleton differs from
  hers (spread > 0: tested only in unit tests).

## Spike 6 - an FMF entry in the TAB menu (2026-11-27, L3)

**How** (`Ui/MenuEntry.cs`, `Ui/FmfScreen.cs`):
- The TAB menu (`InGameMenuPanel(Clone)`, `InGameMenuView`) lists its entries in `BaseBackGround/Grid` (GridLayoutGroup +
  ButtonGroupManager; each `InGameMenuItem` = Button + ButtonView + a localised `CommonText`). Whenever the menu is open and has no
  FMF entry, FMF copies the last shown entry (Manaka), labels it "FMF" (its `CommonTextView` removed), sets its click and calls
  `ButtonGroupManager.ReSearchButton(true, true)`.
- **The click must go on `ButtonView.onClick`** (an `Il2CppSystem.Action`): the menu's entries do not use the Unity Button's
  `onClick` (a listener there never ran). FMF sets both (the hub's dialog rows use Button.onClick) and runs the action once per frame.
- The screen is a game panel (`InGameUiManager.Open(AssetReferencer.ChooseDildoPanel)`, as the hub's panel): title "FMF", the
  prefab's rows removed, Close wired. Empty for now; the real screens come with the UI work.

**Evidence** (second game copy, slot 0):
- TAB: "menu: FMF entry added after 'Manaka'"; the entry under Manaka in the game's style (screenshot), clickable at (246, 108).
- 3 rounds of TAB -> click FMF -> Escape -> Escape: each time the FMF screen opened ("screen: open") and the menu's entries stopped
  taking clicks, the first Escape went back to the TAB menu, the second closed it - as for the game's own screens.
- TAB pressed with the FMF screen open did nothing; the game's Inventory does the same (control, same steps).
- Her input is held while it is open: W for 60 frames moved her 0 m; after closing, the same W moved her 2.35 m (control).
- The screen itself (screenshot): the game's box with the title "FMF" and Close.

**Found:**
- One early run (the build that first set ButtonView.onClick) opened nothing on a click although `InvokeOnClick` from the bridge
  opened the screen; not seen again in 4 later tries, one right after a fresh launch. Watch for it.
- A Harmony prefix on `ButtonView.OnPointerDown / Up / Enter / OnClick / InvokeOnClick / OnUpdateSelect` crashed the game during
  loading (no log line) - don't patch ButtonView.
- The TAB menu stays drawn behind the FMF screen (not clickable); the game's Inventory hides it. The FMF entry is the 9th row and
  sits over the HUD's key hints at the bottom left (dimmed behind the menu).

## Spike 4 - a live 3D preview and item icons (2026-11-27, L3)

**How** (`Ui/Preview.cs`, `Ui/Icons.cs`, shown in the FMF screen from spike 6):
- **Preview:** a second camera that sees only her layers (6 Player, 7 PlayerFace) renders into a RenderTexture (2x the shown size,
  4x MSAA) shown by a RawImage in the screen; it stands 4.2 m in front of her at chest height (fov 24) and turns around her with
  "<" / ">" (45 degrees). It exists only while the screen is open. The game uses the built-in pipeline
  (`GraphicsSettings.currentRenderPipeline` null), so a plain `Camera.targetTexture` is enough.
- **Icons:** the item in its own rest pose (`SkinnedPart.RestPosed`) as a plain mesh with its material, on layer 31 (unnamed, not in
  the main camera's mask 205520855) 500 m below the map, lit by its own directional light limited to layer 31, rendered once by a
  disabled camera (`Camera.Render`, transparent background) into a temporary RenderTexture, read back, saved as PNG in
  `BepInEx/cache/FMF/icons/<id>.png`; reused while the file is newer than the item's GLB. It frames the part she wears: the
  vertices whose heaviest joint is one of her bones (the collar, not its 1.7 m leash on proxy bones).

**Evidence** (second game copy, slot 0):
- TAB -> FMF: the screen shows her live (front; after ">" twice turned 90 degrees) and the two pack outfits' icons with their names
  (screenshots). "screen: open (preview camera on her layers, 2 icons)".
- Icons: "rendered in 88-94 ms" (ChainCollar, the first: includes reading the GLB) and 24-30 ms (PetCollar). Framed on the whole
  outfit first, the collars were dots (the leash's bounds); framed on her bones' part they fill the icon. Without their own light
  they were nearly black (no scene light reaches y -500).
- Cache: after a restart "ChainCollar from the cache"; PetCollar, whose GLB was touched (newer), rendered again.
- Not disturbing the game: while the screen is open the main camera keeps its mask (205520855) and no target texture; the preview
  camera exists only while the screen is open (1 -> 0 after Escape); frame time 16.7-16.8 ms (the game's 60 fps cap) with the
  preview, with the TAB menu alone and with no menu - no measurable cost; 0 exceptions in 120 frames with the screen open.

**Found / not done:**
- The preview shows what is on her layers: mod items drawn on Default (ShockCollar's collar at the scene root, layer 0) are missing
  from it. FMF's own items are on her layer (their body objects take the series holder's layer).
- The preview renders the real her (her current pose and clothes); "try before you confirm" needs a clone or a temporary change -
  for the UI work.
- No post-processing on the preview camera (the main camera's look is not copied); the box is the game's small dialog.

## Structure, step 1 - the item registry (2026-11-27, L2)

**What** (`Logic/Core/` pure, `Items.cs` the glue):
- `ItemDef` - one description for every item: id, kind (Clothing / Restraint / Placeable / Toy / Item / Prop), source (Game / Pack /
  Mod), set, name, slot, what it covers, what a restraint holds, price, rank, settings. Data only: putting it on stays with the source.
- `Registry` - every item by stable id from every source; `ReplaceSource` for a source that changes; queries in the Wardrobe's
  order (kind, slot, set, name), sets with counts, search by every word.
- `Slot` / `Slots` - the Wardrobe's categories. **Only Feet is exclusive**: the game layers everything else (shirt under jacket, bra
  with panties, scarf with collar), so a first rule with exclusive Neck / Top / Bottom / Underwear was dropped.
- `SlotGuess` - a pack outfit's slot from the body regions its model is skinned to (both collars -> Neck; a leash's proxy bones do
  not count); a game part's from its flags (fallback only).
- `SlotTable` + `Data/game-slots.txt` (embedded) - the slot of each of the game's 188 parts by stable id (`game/<series>/<index>`).
  Needed because the game files parts by series only: its `CostumeCategory` is Bra (any inner main garment: shirts, jackets,
  swimsuits, a skirt ...) / Shoes / Default, and `HiddenPartsType` is 0 for most parts - the flags alone put 123 of 188 into
  Accessories. `BepInEx/cache/FMF/game-parts.tsv` lists every part with its flags and slot (rewritten on each start).
- `TryOn` - the left-click preview's model: clicked items toggle, exclusive slots take off, change list offs first; putting an item
  back cancels its own change.
- `Items` fills the registry: "game" (records that are assets - positive instance id; other mods' runtime records skipped), names /
  descriptions through `Localizer.Trans`, series names from `SeriesNameKey`, price, release rank; "clothing" (FMF's records, pack
  slot from the model); "hub" (`Hub.All` without placeables' in-use states, `Hub.Places`, ids `rh/<hub id>`), refreshed when the
  hub's count changes.

**Evidence:** 138 / 138 unit tests (registry, slot names, guesses, try-on, the table; the shipped table: 188 valid lines). In game
(second copy): "game-slots.txt 188 parts", "game 188 (3 runtime records of other mods skipped)", "hub 9" -> 200 items: Clothing/Game
188, Clothing/Pack 3, Restraint/Mod 7, Placeable/Mod 2; clothing by slot Head 11, Face 12, Neck 17, Top 31, Bottom 11, Underwear 18,
Arms & hands 13, Legs 22, Feet 21, Piercings & body 22, Accessories 13; 0 exceptions in 120 frames.

**Not yet:** the piercing mods' items (their records are runtime records: they need an FMF adapter or to become packs); owned state
(the game's table) and FMF's own saved state beyond `FMF.Worn`; the restraint rules (holds / blocks) stay in the hub for now.

## Structure, step 2 - FMF's own pack format (2026-11-27, L3)

**What:** `docs/PackFormat.md` (for pack authors and F3M): a folder in `BepInEx/plugins/FMF/Packs/` with `pack.json` (id, name,
author, version, license, items) and / or `items/*.json`, models GLB, textures PNG / JPEG, materials inline with Cosplay Loader's
spec fields. Pure reader + checker `Logic/Packs/PackFormat.cs` (every problem: severity, file, field, message; an item with an error
is left out), `HerSkeleton` (her 78 bone names), `GameSeries` (the 21 series). In game `Clothing/PackLoader.cs` (at plugin load:
items become FMF clothing records) and `GlbDrawing` drawing from a `Look` (model + material) for packs and Cosplay Loader outfits
alike. Without the game: `./tools/dev.ps1 fmf check <pack folder>` (kit command -> `tools/FMF.PackCheck`, the same code).
Test pack: `dotnet run --project tests/FMF.Tests -- --write-test-pack <dir>` writes `fmf.test` from code (a ring bound to Neck with an
identity inverse bind, a 4x4 PNG, an item with a missing model, one with a misspelled slot).

**Evidence:**
- 12 new unit tests (150 / 150): the test pack (good item fields, language, material, the two refusals), a model with none of her
  bone names, a texture outside the pack, an unknown body part / series, a negative price, an unsupported kind, a missing name,
  a guessed slot, no pack.json, a bad pack id, a newer format.
- In game (second copy, the test pack in `Packs/fmf.test`): the log names each problem ("itemsroken.json [model]: 'models/missing.glb'
  not found in the pack", "items	ypo.json [slot]: 'Nekc' is not a slot", "[colour] ... a typo?"), "packs: 1 packs, 1 items, 2 errors,
  3 warnings"; the ring became record GeneralUpperBody #34; the registry 201 items (Neck 18). Put on (`SetCosplayActive
  GeneralUpperBody 34`): "drawn: fmf.test/ring - 50 vertices, 1 joints on her bones (root Neck), bind spread 0, material: Standard,
  1 textures, 1 values", the red band around her neck under ShockCollar's collar (screenshots, with and without the Pet Collar).
  Control: the two broken items are not records.
- `fmf check` on the same folder: the ring "ok ... Neck, series GeneralUpperBody, 120 RP rank 2", the same 2 errors and 3 warnings,
  exit code 1.

**Not yet:** price / rank in the game's record and the Online Shop; icons for pack items in the UI; the game's language for names;
live reload; dynamic bones; other kinds than clothing.

## Structure, step 3 - the game layer: bonuses and the Online Shop (2026-11-27, L3)

**Bonuses (spike 1's open question):** the game adds the worn parts' `StrangeBonus` to the HUD's **Detection risk**
(`InGameCanvas/MiddleLayer/Right/StatusInfo/BareyasusaPanel/CommonText`); `PlayerState.StrangeBonus` is another value (0 throughout,
also for the game's own parts). 80 of the game's 188 parts have one (1-5), none has `RpBonus` / `DokidokiBonus`. FMF's records carry
the item's bonuses and count exactly like the game's:

| Worn on top of the save's outfit | Detection risk |
|---|---|
| nothing extra | 100% |
| game Collar (strange 1) | 101% |
| game Rubber Suit (strange 5) | 105% |
| FMF test ring (pack: strange 1) | 101% |
| + FMF spike band (strange 3) | 104% |
| both FMF items off | 100% |

Coverage (`HiddenPartsType` -> `PlayerState.HiddenBodyPartsByCostume`) was shown in spike 1. Nothing to change in FMF.

**The Online Shop:** what the shop shows as bought is **a key in `PlayerCosplayPartsDict`** (the value is "worn"): the test ring with its
key removed before the shop opened showed "Purchase | 120RP", with the key "Purchased". (Removing it while the shop is open does
nothing: the shop keeps a copy of the table and writes it back on closing.) The shop never asked FMF's `IsBringCosplayParts` /
`GetCosplayPartsOptionData` hooks (counted: 0 calls while opening it and switching to the item's series) and adds the key itself
when buying (FMF's `AddCosplayParts` hook was not called either). So:
- A priced FMF item's record is sellable (`IsNotSell` false, `Price`, `ReleaseRank`); free items stay unsold and owned.
- `Wardrobe` keeps FMF's owned set (`FMF.Owned` in the slot, like `FMF.Worn`). After a load or a new game FMF writes keys only for
  owned (free, bought, config `Items.EverythingAvailable`) or worn items and removes the others (a new game gives every record a
  key); the safety net `EnsureEntries` no longer adds an equipped entry for an unbought item (it had made the ring "Purchased").
  Before a save, a priced item with a key in the table counts as bought. FMF's keys stay out of the game's save as before.

**Evidence** (second copy, slot 0, the test pack: ring 120 RP, rank 2):
- After the load: ring key false, the free band's key true. PC -> Online Shop -> Costume -> General (Upper Body): "Purchase | 120RP |
  Test Ring" next to the game's parts. Purchase: "Purchased", RP 1166775.29 -> 1166655.29 (exactly 120), the key added by the game.
- Saved at the closet: "bought: fmf.test/ring (120 RP; found in the game's table)", "12 entries of FMF records kept out of the game's
  tables", "save: 0 worn, 1 bought". Restart + load: "load: 0 worn, 1 bought (fmf.test/ring)", the ring's key back, 0 exceptions.
- Control: before buying, the same load left the ring without a key (not owned).

**Not checked:** a new game (keys of unbought FMF items taken away - by reasoning from the code path), the config switch in game, a
rank too low (the game's own mask should show "Unlocks at Rank"), buying Cosplay Loader outfits (they are free).

## UI, step 1 - the full screen and the Wardrobe tab (2026-11-27, L3 with gaps)

**What** (`Ui/`): `FmfScreen` is the full screen of the mockups - header with the tabs (Q / E; Wardrobe built, the others say they
come next), body, key hints - on a game panel (the game's choice panel opened through `InGameUiManager.Open`, its own box hidden), so
the game handles the cursor, holds her input and closes it with Escape. `UiKit` builds the uGUI parts in the mockups' palette with the
game's TMP font. `WardrobeTab`: categories by slot (default) or by set (Z / X), the registry's clothing as cards (icons for pack items,
the slot name as a placeholder for game parts, badges Worn / Trying / price), the live preview, the details (source, set, Detection
Risk +n%, covers, owned or "n RP in the PC Online Shop"), the try-on's change list. `Clothes` maps an item to the game's series /
index / unique id and puts it on through `PlayerFacade.SetCosplayActive`.
- **Left click / Space = preview:** the item goes on (or off) for real while the screen is open; Escape (closing) puts back what she
  wore. **Right click / Enter = wear / take off for good**; Enter with previews = wear them all. Unowned items can be previewed, not
  worn ("not owned, left out: Test Ring").
- **Found:** putting a part on (`SetCosplayActive`) **adds its key to `PlayerCosplayPartsDict` - i.e. makes it owned**: a preview of
  the unbought test ring made it owned and Enter then wore it for free. Fixed: "owned" is what the game had when the screen opened,
  and a preview of an unowned part removes its key again when it comes off.
- The TAB menu stays drawn above its child panels and the game resets its canvas groups' alpha; FMF scales it to zero while the
  screen is open (restored on closing).

**Evidence** (second copy, slot 0; step by step, the game's table read after each step):
- TAB -> FMF: the full screen (screenshots): Worn now (Choker, Panties), the slot rail with counts (Head 11 ... Neck 18, Top 31),
  X x3 -> Neck: 18 cards, the Chain / Pet Collar with their rendered icons, the unbought Test Ring with "120 RP".
- Bell Collar (game, Cowgirl): left click -> worn true, "Trying", details "Detection Risk +1%, Covers: nothing, Owned", the bell on
  her in the preview; Escape -> worn false (preview undone). Left click + Enter -> "Wearing the changes"; Escape -> still worn.
  Reopened, left click (preview off) + Enter -> taken off for good; Escape -> still off.
- Test Ring (unbought): left click -> on her (key added by the game); Enter -> "not owned, left out: Test Ring", key gone; Escape ->
  not owned.
- Q / E: Restraints, Placed, Restraints, Wardrobe; "By set": 26 sets (the game's series, each pack) with counts, Adult Sweater's 4
  parts. 0 exceptions in 120 frames with the screen open.

**Not yet / not checked:** the right mouse button itself (the bridge cannot right-click; it runs the same `Commit` as Enter); the
mouse wheel on the grid (no bridge command); icons for game parts; search; the game's Costume tab opening FMF; `U` still opens the
restraint panel; the other tabs.

## UI, step 1b - the game's equip rule in the Wardrobe (2026-11-27, L3)

**Question:** what does the game's costume menu check and play when it equips, so the Wardrobe's "wear" follows the same rules?

**Found** (Harmony probe on the menu's calls, second copy, Suit A on slot 0):
- Equip in the game's Inventory -> `InventoryPanelCosplayView.OnClickEquip` -> `DroppedItemManager.GetDropClothesInSameArea()` ->
  `PlayerCosplayManager.SetCosplayActive(type, id, true, false)`. **No equip motion** (no `PlayerFacade.TransAction`), nothing else.
  FMF's `PlayerFacade.SetCosplayActive` ends in the same manager call (`skip=False`), so wearing stays as it was.
- **The coat rule:** a part that covers something (`HiddenPartsType` != 0) is refused with `ui_cant_take_hide_costume_near_coat`
  ("You need to be near the coat to wear casual clothes.") when her coat lies dropped in her area and she stands **1 m or more** from
  it (0.98 m equipped, 1.0 m refused; 0.8 m equipped although the coat's interact trigger, ~0.55 m, did not hold her). With the coat
  on her (`GetDropClothesInSameArea()` null) covering parts go on anywhere. Taking off is never refused (Suit Pants off at 2 m).
- `PlayerFacade.ChangeAccessoryIfAble` (tried first) does nothing for costumes.

**What:** `Logic/Core/CoatRule` (plain, tested: 0.98 yes, 1.0 no, coat worn yes, covers nothing yes) and `Clothes.CoatRefusal(item)`
(coverage from the game's record, so FMF items count alike; the game's own localized message). The Wardrobe refuses a covering item
on right click / the Wear button with that message, and Enter wears the rest and says what it left out. Previews stay free (the
screen undoes them).

**Evidence** (second copy, slot 0, at home; the coat dropped at (1.22, 0.01, 0.55); the game's table read after each step):
- 2.6 m from the coat, Suit A Shirt: left click -> on (preview); Wear -> "You need to be near the coat to wear casual clothes." in the
  details (screenshot), Escape -> off. Shirt + Stockings previewed, Enter -> Stockings worn, "Left out: Shirt"; after closing:
  Stockings on, Shirt off.
- Control, 0.7 m from the coat: Shirt, Wear -> "Wearing Shirt", still worn after closing. Back at 2.6 m: Take off -> off.
- Repeated with the final build (probe removed): far refused, near worn.

**Not checked:** a coat dropped in another stage while she is elsewhere (then `GetDropClothesInSameArea()` is null and FMF lets
covering parts on, as the game did with the coat on her - not tested for that case); 3D vs. ground distance (tested on a flat floor).


## UI, step 2 - the Restraints tab (2026-11-27, L3 with gaps)

**What** (`Ui/RestraintsTab.cs`, the "Restraints" mockup): "On her" (the worn wearables as cards: what they hold, lock or mission
state, their settings), "Put on" (every panel wearable with whether it can go on now: "can go on", "blocked: the Yoke holds her arms"
with blocking on, or the item's own `CanPutOn` reason), the live preview, and the selected one's details: settings with - / + (the
arrow keys: left / right change by 1, up / down pick the setting), the lock state and what opens it, Lock / Unlock with the key (P),
Put on (right click / Enter). The header switch is the hub's blocking (V, its config). The selection is remembered across tabs.
- **The rules are the hub's, not new ones:** putting on goes through `HubController.Choose` (blocking, the item's refusal, its
  message), locks through `Locking.Toggle` (the Handcuff Key unlocks and takes it off), settings through `RestraintSetting.Set`.
  **No direct take-off** - as in the hub, she struggles out (F) or uses the key; the mockup's "Take off" button became "On her".
- `ScreenMessages` (a postfix on `MessagePanelView.AddMessage`) lets the tab repeat the line its action caused in its status text;
  the game's banner is drawn above FMF's screen too.
- Placeables stayed in the hub panel (U) until the Placed tab (step 3); the TAB screen's Restraints tab no longer says "use U".
- Also: the right-click lookup moved to `UiKit.IdUnder` (both tabs); the preview frames her whole body with raised arms (centre
  0.82 m, FOV 26); setting values are written with a "." whatever the system language (the German locale gave "35,19").

**Evidence** (second copy, slot 0: Shock Collar worn; mods: Binders, Harness, Magic Circle, Nipple Tether, Shock Collar, Spreader
Bar, Yoke; the game's own state read through the bridge):
- The tab: Shock Collar under "On her" (strength 2, taplevel 5), 7 wearables under "Put on", all "can go on" (screenshot).
- Spreader Bar selected, Enter -> "put on: SpreaderBar", "On her" shows it (width 25); Arm & Leg Binders -> "blocked: the Spreader
  Bar holds her legs"; their Put on button -> refused, "Can't use the Arm & Leg Binders: the Spreader Bar holds her legs."
- V -> "blocking off", Binders "can go on"; V again -> blocked again (the hub's config changed both times).
- Right arrow x2 -> width 26, 27; left -> 26; the "+" button -> 27 (the bar's own value read back).
- P -> "Locked · Handcuff Key", "lock: SpreaderBar Locked", the button "Unlock with the key (P)"; hub lock status "locked:
  SpreaderBar; key: yes"; P again -> "You unlock the Spreader Bar with the Handcuff Key and take it off.", off her.
- Yoke put on + locked: the game's red banner above the screen; the preview shows the yoke pose with the yoke (cropped
  screenshot). Q / E away and back keep the selection; Escape closes to the TAB menu; 0 FMF errors in the log.

**Not checked:** the right mouse button itself (no bridge right-click; same `PutOn` as Enter); a mission-locked restraint's card
(text built from `Missions.Note`, not seen with a running mission); a placeable's `InUse` wearable; many worn items (more than 8
overflow the "On her" area).

## UI wording (2026-11-27, the user: "On her", "can go on", "put on" are not good descriptions)

One vocabulary for both tabs, the game's own verb: **Equip / Unequip / Equipped**.
- Restraints: sections "Equipped" and "Available" ("Restraints she can wear · placeable ones are on the Placed tab"); cards "binds
  legs" / "binds nothing", icon text the body parts or "no binding"; card notes "Ready to equip", "Equipped", "Blocked: the
  Spreader Bar binds her legs"; states "Unlocked", "Locked · Handcuff Key opens it", "Locked by a mission · 1:23 left"; buttons
  "Equip (right click)" / "Equipped", "Lock (P)" / "Unlock with key (P)"; the blocking switch is "Restraint rules: On (V)".
- Wardrobe: category "Equipped" (was "Worn now"), badges "Equipped" / "Preview" / "Preview: off", buttons "Equip" / "Unequip",
  "Not owned: buy it in the PC Online Shop for 120 RP (rank 2)", Enter: "Equipped the preview. Skipped (not owned): ...",
  "Skipped (she must stand near her coat): ..."; the status text wraps to two lines.
- Hint bars: "equip / unequip", "Esc close (discards the preview)", "change setting", "pick setting", "restraint rules on / off".
- Checked on the second copy (screenshots of both tabs after equipping, locking, a refused item and an Enter with a skipped shirt).
- Left as they are: the hub's own messages shown in the game's banner ("Can't use the Arm & Leg Binders: the Spreader Bar holds her
  legs.") - they are RestraintHub's texts, also used outside FMF.

## UI, step 3 - the Placed tab, and U opens FMF (2026-11-27, L3 with gaps)

**What** (`Ui/PlacedTab.cs`, the "Placed" mockup): "On this map" (each placed object: distance, empty / in use, Pick up),
"Place here" (each placeable: "Fits here" or "Not here: <why>"), "Other maps" (counts per map), the live preview and the selected
one's details with one action button (Place here / Pick up; right click / Enter). Placing and picking up are the hub's
`Placements` (new: `PickUp(Placed)` for one object; the old `PickUp(Placeable)` uses it for the nearest).
- **Spots are checked once** when the tab opens and after each place / pick-up, not every frame: she can't move while the screen is
  open, and the item mods' `FindSpot` writes a log line per call. The check is the hub's own pre-checks (on a map, in use, the
  per-map limit) and then the mod's `FindSpot`, which places nothing.
- Map names: `Logic/MapNames` (tested): Apart -> Apartment, Residence -> Residential Area, ...; unknown names split at capitals.
- **U opens FMF** on the tab used last, U again closes it; with another menu open (the TAB menu) it does nothing. `HubPanel` is now
  only that key: the hub's list panel is retired (the Restraints and Placed tabs do all it did). The config text of `Keys.OpenPanel`
  says so. The phone app is unchanged.
- Not built then: the mockup's placing mode - built 2026-11-28, see "The placing mode" below (turn with ← / →, not A / D: she can
  walk while placing).

**Evidence** (second copy, slot 0, her apartment; Hogtie and Wall Restraint installed):
- The tab: "Map: Apartment", nothing placed, Hogtie "Fits here" (Hogtie's log: "place: ok (floor 'floor')"), Wall Restraint "Not
  here: no wall in front of her" (its log: refused, the same reason), Other maps all 0 (screenshot).
- Enter -> "placed: HogtieDevice on Apart at (-0.26, -0.00, -0.84)", the row "Hogtie | 1.1 m away · empty", the placeable "Not
  here: there is one on this map already - pick it up first", the hub's placed status lists it. Enter (the placed row selected) ->
  "picked up", the map empty again, Hogtie fits again.
- Placed again, closed, walked to it, F -> "used: HogtieDevice -> Hogtie". Reopened: "0.0 m away · in use", Enter -> "Can't pick up
  the Hogtie: she is in it." (screenshot: the preview shows her in the hogtie).
- U from play -> the screen on Wardrobe; E E -> Placed; U -> closed; U -> open on Placed; in the TAB menu U did nothing. 0 FMF
  errors or warnings in these runs.

**Not checked:** objects placed on another map in "Other maps" (counted from the hub's store; all were 0); `MaxPerMap` > 1; the
right mouse button itself.

## UI, step 4 - the Settings tab (2026-11-27, L3 with gaps)

**What** (`Ui/SettingsTab.cs`, the "Settings" mockup; it takes over the phone app's Config): every installed mod's BepInEx
settings. The rail groups them "FMF" (FMF's own, and RestraintHub's as "Restraint keys & rules"), "Restraint mods" (the mods that
registered an item with the hub, found by their callbacks' assembly as the phone app did) and "Other mods", each with "n changed"
(values that differ from the default). The page lists the mod's settings by section: the key (" *" when its description says it
applies later), the description, and a control for the type:
- true / false: an On / Off button; an enum or a list of allowed texts: `<` value `>`; a number with a range: `-` value `+`
  (`Logic/SettingSteps`, tested: whole numbers by 1, decimals by a round 1/40 of the range, snapped and clamped);
- a key list (text in a "Keys" section): the button, then **press a key** - the key's Input System name (a letter is its
  character, as the hub's key specs read it); Backspace cancels; while it waits, Q / E and the panel key leave the key to it
  (`SettingsTab.KeysTaken`, also for the frame it was taken in, whatever order the scripts run in);
- everything else (free text, numbers without a range, other types): shown, "edit in the .cfg file";
- "Default" on a changed row. Values go through `ConfigEntryBase.BoxedValue` (BepInEx clamps, saves the file, raises
  SettingChanged - mods that read the entry when used see it at once).
- Page Up / Page Down / Home / End scroll the list (long pages; the bridge has no mouse wheel).
- Not yet: search, a text field for free text, multi-key specs through capture (a capture sets one key; "+, =, NumpadPlus" stays
  as typed in the file).

**Evidence** (second copy; the config folder backed up first and put back after):
- The rail: FMF, Restraint keys & rules; 9 restraint mods (Harness 1 changed, ShockCollar 4 changed ...); BreastPhysics,
  NipplePiercings (2 changed), SfmBridge (screenshots). FMF's page: Items.EverythingAvailable Off.
- Restraint keys & rules: BlockEachOther On -> Off: the .cfg says false and `RestraintHub.Plugin.BlockEachOther.Value` is false;
  Default -> true again. Arousal.Scale - - -> 0.95, 0.9 (file and live value), Default -> 1. Debug.Disable (an int without a range)
  shown read-only.
- Keys.OpenPanel: the button -> "capturing OpenPanel"; K -> the file says K, and K then closed and opened the screen (U no longer
  did); capture U -> U, the screen stayed open; capture Q -> Q, no tab switch; Backspace -> cancelled, unchanged.
- Seen once, not reproduced in three tries: the game's Inventory panel open over FMF after a capture / cancel sequence (the game
  opens it with I; I was not pressed). 0 FMF errors; the warnings are the test pack's and the migration's known ones.

**Not checked:** enum and list settings (none in these mods' configs on the second copy), a mod whose config has no "Keys" section
but key texts, the right mouse button.

## The phone app retired (2026-11-27, L2)

The hub's "RestraintHub" app on Custom Missions v2's phone (Restraints: put on / lock / place / pick up; Config: every mod's
settings) is removed: FMF's Restraints, Placed and Settings tabs do all of it (UI plan: "the hub panel and its phone app are
retired"). Gone: `Restraints/PhoneApp.cs` (app, windows, config screens), its registration in `HubHost`, and the optional
reference to Custom Missions' DLL in `FMF.csproj` (only the app used it; the missions connection uses reflection, unchanged).
Kept: `Logic/ConfigNotes` (the Settings tab marks settings that apply later with it).
Evidence (second copy): FMF loads with 0 errors, no "phone: ... app registered" line, "missions: Custom Missions v2 2.4.0, API 1"
as before, U opens FMF. Not done yet from that plan line: missions' own settings on the Settings page.

## UI, step 5 - the Outfits tab (2026-11-27, L3 with gaps)

**What** (`Ui/OutfitsTab.cs`, `Logic/Core/Outfit.cs`, the "Outfits" mockup): saved outfits, **shared by all saves** - files in
`BepInEx/config/FMF/Outfits` (the plan said "FMF's folder"; the config folder survives mod updates that replace
`plugins/FMF`). An outfit is the outfit card's JSON without the picture part (`format` fmf-card, `version` 1, `kind` outfit,
`title`, `created`, `parts`: clothing ids, restraints with their settings) plus `<name>.png`, the live preview at the moment of
saving (`Preview.Snapshot`). Locks are never saved.
- **Save current** keeps what she wears for good (a running preview is undone first; the picture is taken three frames later), as
  "Outfit n" (rename needs a text field: not yet).
- **Left click / Space: preview** - the outfit's clothing on her until closing or a second click (restraints are not previewed).
- **Right click / Enter: wear** - the clothing becomes exactly the outfit's: owned items only, the game's coat rule; missing,
  unowned and coat-refused items are named. With "Put the restraints on too" (on by default) each restraint goes on through
  `HubController.Choose` (the hub's rules and messages) and gets its saved settings; restraints she wears and the outfit lacks stay.
- **Delete / Del** asks with a second click ("Delete for good"), then removes the JSON and the picture.
- The detail lists the parts with their slot / settings, "not installed · skipped" and "not owned · skipped"; a card shows "· n
  missing".
- Tested: `Outfit` round trip, summary, refusals (other kinds, newer format, broken JSON), titles, safe file names.

**Evidence** (second copy, slot 0; the config folder backed up and put back):
- Save current -> `Outfit 1.json` (Choker, Panties, Shock Collar strength 2 / taplevel 5, Spreader Bar width 27) and a 69 KB
  picture; the card shows her (screenshot), "2 items + 2 restraints".
- Panties unequipped in the Wardrobe; Outfits: preview -> on, preview off -> off, Space -> on, Escape -> off (undone); Enter ->
  "Wearing "Outfit 1" with Shock Collar, Spreader Bar.", the panties stay on after closing.
- Spreader Bar set to 24, locked and unlocked with the key (off her); Enter on the outfit -> "put on: SpreaderBar", width 27,
  unlocked.
- Del -> "Delete for good"; Del -> both files gone. 0 FMF errors.

**Not checked:** a missing / unowned item in an outfit (shown by code path, no such outfit tried), the coat refusal through an
outfit, "Put the restraints on too" off, the right mouse button, many outfits (the grid scrolls).

## UI, step 6 - text fields: search, rename, free-text settings (2026-11-27, L3)

**What:** `UiKit.TextField` (TextMeshPro's input field, styled like the screen; changed on every edit, done when editing ends) and
`UiKit.KeysTaken` / `Typing`: while a field has the focus, and for 10 frames after, FMF's one-key shortcuts stand down (Q / E,
Space, Enter, Delete, F2, P, V, Z / X, arrows, Page Up / Down, the panel key U) - typing "q" must not switch the tab.
- **Wardrobe search** ("Search all clothing", above the grid): every word in the name or the set, across all clothing ("Search
  results"); the rail's counts stay the categories'; a category click or Z / X ends the search. Remembered while the game runs.
- **Settings search** ("Search all settings", above the rail): every word in the mod's name, the section, the key or the
  description, across all mods, grouped by mod; a mod click ends it.
- **Free-text settings** (text, numbers without a range, other types): a field, read as BepInEx reads the file
  (`SetSerializedValue`); when BepInEx can't read the text it keeps the old value and only logs, so the tab says "\"x\" is not a
  value it takes - still 0".
- **Outfit rename:** the outfit's name in the details is a field (F2 jumps into it); when editing ends the outfit gets the title and
  its files the matching name ("An outfit named ... exists already" otherwise).

**Evidence** (second copy; config folder backed up and put back):
- Settings: clicked the search, typed "scale" -> "search 'scale': 11 settings"; then "queue" typed into the field - Q, U, E did
  not switch the tab or close the screen (screenshot). "keys disable" -> 1 setting, Debug.Disable's field: 2 + Enter -> the file
  and `RestraintHub.Plugin.DebugDisable.Value` 2; "x" -> refused with the message, still 2; 0 -> back.
- Wardrobe: "collar" -> the Chain Collar, Bell Collar, Collars, Pet Collar from all sets and packs.
- Outfits: saved, F2, "night walk" + Enter -> "renamed 'Outfit 1' to 'night walk'", files `night walk.json` / `.png`; the Enter did
  not wear the outfit (it did with a 1-frame guard: fixed with 10 frames). Deleted after.
- Learned: Escape closes the whole screen even inside a field (the game's panel); the bridge drops letters in fast bursts (use
  `--gap 150`). 0 FMF errors.

**Not checked:** a real keyboard (L4: typing speed, Shift, non-Latin layouts), a duplicate outfit name.

## UI, step 7 - the game's Costume tab opens the Wardrobe (2026-11-27, L3; removed 2026-12-14)

**What** (`Ui/CostumeTab.cs`; UI decision "costumes only in FMF"): a postfix on `InventoryPanelView.OnClickCategory` - when the
view's `currentCategory` became `ItemCategory.Cosplay` (a click on Costume, or the Inventory's own Q / E) it hides the game's costume
page, closes the Inventory with its own `Close()` (as Escape) on the next frame, and opens FMF's screen on the Wardrobe a few frames
later, once the Inventory is gone (`FmfScreen.Open(tab)`). Config `UI.CostumeTabOpensFmf` (on) brings the game's page back.
- Found: a prefix on `InventoryPanelCosplayView.Show` is never called by the tab (the page showed, no call). The Inventory opens on
  its first tab again next time (it did not reopen on Costume, so no loop).

**Evidence** (second copy): TAB -> Inventory -> Costume -> "costume tab: opened FMF's Wardrobe instead", the Inventory gone, FMF on
the Wardrobe; Escape -> the TAB menu. Inventory -> Items -> E (Adult Toy) -> E -> redirected the same way. Control: after a plain
Inventory + Escape, after FMF via its TAB entry + Escape, and after a redirect + Escape, the TAB menu's Inventory opened with one
click each time (clicks sent sooner than ~60 frames after Escape were sometimes lost - in every case alike, the bridge's timing).
0 FMF errors.

## UI, step 8 - pictures for the game's own clothes (2026-11-27, L3 with gaps)

**What** (`Ui/GamePartIcons.cs`, `Ui/Icons.cs`): the game has no pictures for its costume parts (its menu lists names), so the
Wardrobe bakes them from her body: each part is `CosplayParent/<series>` -> `CosplayController.parts[index]`, an inactive object
with skinned meshes on her bones. Every renderer that shows when the part is on (active within the part, enabled) is baked in her
current pose (`SkinnedMeshRenderer.BakeMesh(mesh, true)` - the object need not be active) and placed in her space; `Icons` now draws
a subject of several pieces (`IconPiece`: mesh, materials, place; baked meshes destroyed after), cached on disk like pack icons
(`BepInEx/cache/FMF/icons/game_<series>_<index>.png`, never re-rendered: game parts don't change). 3-23 ms per icon.
- **Found and fixed:** icons rendered in the same frame were drawn on top of each other - `Object.Destroy` waits for the end of the
  frame, so the earlier subjects and their lights were still there (a ribbon's icon showed the scarf and necktie before it; the added
  lights washed the clothes out). The camera, light and subject are now switched off before they are destroyed. This also affected
  pack icons rendered in one frame.
- `Mesh.CombineMeshes` is stripped from this IL2CPP build (hence the pieces).

**Evidence** (second copy; the game icons deleted from the cache first): Neck: Bell Collar, Collar, Collar (Sex-use), Scarf, the
chain Collar, Necklace, Neckties, Ribbons, Neck Scarf each as its own part (screenshot); Top: sweaters, jackets, raincoat, hoodie,
shirts in their colours. 69 game icons cached after two categories. 0 FMF errors.

**Gaps (closed below):** "Rubber Suit" (`RubberSuitDummy`, an empty object - the game draws it some other way) kept the slot name;
"Suit" (JumpSuit) was nearly invisible; the general "Necktie" (under an object with its own Animator, next to a shirt mesh) came out
empty. Dark parts are hard to see on the dark card. Icons show her current pose (taken when first drawn).

**Gaps closed (2026-12-09, L3):**
- "Suit" (JumpSuit): its renderer has scale 12 (the bones make up for it), and `BakeMesh(mesh, true)` gives the mesh in the
  renderer's unscaled space - the suit was drawn at 1/12 size. `IconPiece.Scale` now carries each renderer's scale relative to her.
  Most parts' renderers have the same scale as her body's (1.313), so their icons look as before (icons are framed to their bounds).
- "Necktie" (GeneralUpperBody/8): `BakeMesh` gave an empty mesh (bounds 0; its bones are driven by an Animator of its own). A bake with
  empty bounds falls back to the mesh's rest pose.
- "Rubber Suit": the game draws it as an extra material on her body mesh (`Selestia_bodyRubberSuit`, between her body and sweat
  materials; `PlayerBodyMaterialController.RubberSuitMaterial`, template `AssetReferencer.RubberSuit`, shader
  `ToonColor_DoubleShadeWithFeather_TransClipping 2`, black latex texture). Its icon is her body baked, only the last of its two
  submeshes, drawn with that material.
- Evidence: all 181 game icons deleted and rendered again; the three show a black latex body, a white bodysuit with zipper, a
  grey necktie on a collar (looked at on dark and light backgrounds); jackets, ties and skirts look as before (old next to new).
  `GamePartIcons.Report` lists the last subject's pieces (renderer, scale, vertices, bounds, materials, clipping values).

## Escape in text fields (2026-12-09, L3)

Escape while typing in one of FMF's fields closed the whole screen. FMF's screen is the game's dildo choice panel, and its
`ChooseDildoPanelView.LateUpdate` closes on Escape (a prefix on `BasePanelView.CommonCheckClose` was never called: counted 0
calls while `LateUpdate` ran 269 times; `BasePanelView.OnUpdate` 0 too). `Ui/FieldEscape.cs` skips that `LateUpdate` for FMF's
screen while a field has the focus or had it within two frames (`UiKit.FieldFocusedJustNow`); the field itself ends the edit on
Escape. Evidence: search "bun", Escape -> screen still open, field emptied (Escape puts back the text from before the edit);
second Escape -> "screen: closed by the game" (control). Nothing else in that `LateUpdate` is needed while typing.

## Release 1, D.1 - clothing in Custom Missions (2026-11-28, L3)

**What** (`Clothing/ClothingMissions.cs`, authors' reference `docs/Missions.md`): functions `FMF_ApiVersion`, `FMF_Clothing([slot])`,
`FMF_Equipped`, `FMF_IsEquipped`, `FMF_IsOwned`, `FMF_Name`, `FMF_Slot`, `FMF_CanEquip`, `FMF_Equip`, `FMF_Unequip`, `FMF_LastError`
and events `FMF_OnEquip` / `FMF_OnUnequip` (`id`, `name`, `by` = the mission or "player"), registered through the hub's
connection to Custom Missions v2 (`Missions.Cm`). The rules are the Wardrobe's (owned only, the coat rule; unequip always).
Events come from comparing the equipped set (`Logic/Core/WornDiff`, tested) every frame in game - not for 3 s after a load or a
new stage, and not while FMF's screen is open; the check runs after the screen's tick, so a preview the screen undoes in the frame
it notices its close is never seen.
- Found: run before the screen's tick, a preview + Escape fired `FMF_OnEquip` and then `FMF_OnUnequip` (the screen undid the preview
  one frame later). Fixed by the order and by checking the screen's own status.

**Evidence** (second copy, test mission `tests/missions/FmfTest` installed for the run and removed after):
- "clothing functions FMF_* registered (API 1)"; the mission: `FunctionExists("FMF_Equip")` True, API 1; `info` -> 192 items, equipped
  Choker + Panties; `clothing Neck` the neck items; `name` / `slot` / `owned` / `can` of the Bell Collar -> Bell Collar, Neck, True, True.
- `equip game/Cow/1` -> True, the event "FMF_OnEquip id=game/Cow/1 name=Bell Collar by=FmfTest"; again -> False "Bell Collar is equipped
  already"; Suit A's shirt at 2.6 m from the coat -> False "You need to be near the coat to wear casual clothes."; an unknown id ->
  "no clothing item ..."; the unbought Test Ring -> "Test Ring is not owned (120 RP in the PC Online Shop)"; slot "Elbow" -> the
  list of slots; `unequip` -> True + "FMF_OnUnequip ... by=FmfTest"; again -> "not equipped".
- Player: Bell Collar previewed in the Wardrobe + Escape -> no event (after the fix); previewed + Enter -> one "FMF_OnEquip ... by=player"
  when the screen closed. Loading the save fired nothing. 0 FMF errors.

**Not checked:** a pack item equipped by a mission (none owned on that save), two missions at once, an event listener in a mission the
player switches off.

## Release 1, D.2 - live reload of packs (2026-11-28, L3)

**What** (`Clothing/PackWatcher.cs`, `PackLoader.Reload`, `Logic/Packs/PackChanges` (tested)): once a second each pack folder's stamp
(file count, newest write); a changed folder is reloaded when it stayed the same for one more look. `Reload` reads and checks the pack
again (problems logged), gives each item loaded at the start its new version (the records' `Build` reads `PackLoader`'s current
item), drops the pack's models and textures from `GlbDrawing`'s caches (`Forget`), the item's icon (`Icons.Forget`, memory and disk),
and its drawing (`BodyObjects.Rebuild`: the drawing under the body object and its proxy bones under her bones) - built again at once
when she wears it. New / removed items, a new pack, and record data (name, description, slot, series, covers, price / rank, bonuses)
are named "after a restart". The line goes to the log and the game's message line. Config `Packs.LiveReload` (on); authors' text in
`PackFormat.md`.

**Evidence** (second copy; the pack folder and the config backed up and put back; the test ring given to the save through the game's
table, as the config switch applies only when a save is set up):
- The ring equipped for good; close-up on her neck: red-orange band (`_Color` 1, 0.35, 0.2). `_Color` -> 0.2, 0.6, 1 in `pack.json`
  while the game ran -> "pack 'FMF test pack' reloaded: 1 item updated, 2 errors, 3 warnings (see the log)", "drawn: fmf.test/ring"
  again, the band dark (the reddish texture tinted blue); -> 1, 1, 1 -> the band the texture's own orange (screenshots). One drawing
  object afterwards (`game find "FMF draw"`), at the same offset from her neck.
- `price` 120 -> 150 -> "...; after a restart: fmf.test/ring (price / rank)". 0 FMF errors.

**Not checked:** a changed model (glb) and a texture file (only the material value was changed; both go through the same cache drop),
a pack with proxy bones (the ring has none), Cosplay Loader packs (not watched), the message line on screen (only the log was read).

## Release 1, D.3 - the migration's open cases (2026-11-28, L3)

**Problem:** Cosplay Loader outfits the migration could not carry over (their packs missing or changed - a series whose counts don't
match, or names that can't be ids) were taken out of the game's tables and only named in the log. Saving then lost them for good -
a player who loaded once without a pack lost those items even after putting the pack back. The plan asked for a report in the UI too.

**What** (`Logic/ClKept.cs`, tested; `ClLegacy.Migrate`, `Wardrobe`, `SettingsTab`, `Plugin.ShowNotice`):
- What is not carried over is **kept** in the slot under `FMF.ClKept` (series, id, worn - every id of the series' gap, so the loader's
  order stays complete) and **offered to the migration again on every load** together with the save file's ids. Once the right packs
  are installed the series matches and the outfits are carried over (worn ones put on as before).
- A **notice** once she is in the stage after a load: "FMF: 2 Cosplay Loader items kept from an earlier load carried over now; 17 ...
  need packs that are missing or changed - kept for later (Settings > FMF)."
- **Settings > FMF** shows "Cosplay Loader items kept for later: N" with the series, and "Forget them" (a second click confirms; gone
  with the next save). A new game starts with none.
- The two cases the notes left open (a pack the loader would have refused for deeper reasons, another mod that leaves ids in the save)
  both show as a series whose counts don't match: reported and now kept, never mis-mapped.
- Also: LiveReload's config text no longer contains "restart" (the Settings tab marked it "*").

**Evidence** (second copy; its save holds 17 loader ids of packs it never had - GeneralHead 1, SuccubusCosplay 3, Glossy 13 - and the
Chain / Pet Collar ids 170004 / 170005; saved with the game's own save, closing the closet):
- Load: "NOT carried over ... - kept in the save for a later load" for the three series, the notice "17 Cosplay Loader items ...".
  Saved: "save: ... 17 Cosplay Loader ids kept". Restarted, loaded that save (its tables no longer hold them): still 17 kept, notice again.
- ChainCollar's pack moved away, the snapshot's save loaded: Sweater "the save has 2 ..., the installed packs 1 - kept", 19 kept, saved.
  Pack put back, restarted, loaded: "carried over 170004 = cl/ChainCollar/ChainCollar, 170005 = cl/PetCollar/PetCollar", 17 kept, notice
  "2 ... carried over now; 17 ... kept for later".
- Settings > FMF: the row with "GeneralHead 1, SuccubusCosplay 3, Glossy 13" (screenshot); "Forget them" -> "Click again: forget them" ->
  clicked; closet save; restarted and loaded: `ClLegacy.Kept.Count` 0, "nothing to migrate (save file: 188 costume ids)". (The log of
  that session - the "forgotten" and "save" lines - was replaced by the relaunch's log before it was read; the result above is the check.)
- 0 FMF errors. The second copy is back on its snapshot, both packs in place.

## Release 1, D.4 - the package (2026-11-28, L3)

**What:**
- **The zip** (`sfmdev package FMF` and CI's `build/ci.py package`, now the same): `BepInEx/plugins/FMF/` (FMF.dll, README.md, LICENSE.txt,
  `Packs/README.txt` - a pointer for pack authors) and `BepInEx/plugins/RestraintHub/` (RestraintHub.dll 2.5.0, its API docs, LICENSE.txt and a
  README saying the folder is part of FMF now - it replaces the old hub's README on install). The phone app's icon is gone.
- **CI could not have released FMF** (found here): `ci.py` wanted exactly one project in `src/` (FMF has FMF and RestraintHub) and packaged
  only the mod's own folder - a release would have shipped without RestraintHub. Fixed in the kit's template (`templates/ModRepo/build/ci.py`,
  synced): the mod is the project no other `src` project references; the projects it references in `src/` are packaged as their own plugin
  folders (DLL, XML docs, assets, licence). `sfmdev package` now also copies a shipped project's `assets` (as `deploy` did). Single-project
  repos (SpreaderBar, Binders, ShockCollar) resolve as before.
- **Cosplay Loader installed:** a warning in the log at the start and the notice after every load: "FMF: Cosplay Loader is installed - FMF
  replaces it. Remove BepInEx\plugins\SFMCosplayLoaderMod.dll (keep the ModCosplays and ModMaterials folders: FMF reads them). Until then its
  outfits are left to it." (`ClLegacy.RemoveLoaderText`).
- **Player README** (`README.md`): what FMF replaces, install (and removing Cosplay Loader's DLL), the tabs, the game's rules, settings, saves,
  packs, missions.

**Evidence** (second copy; its plugin folders backed up and put back):
- Install as a player: RestraintHub 2.3.2's released zip extracted (its folder: README.md, phone-icon.png ...), then FMF's zip over it ->
  the folder has RestraintHub 2.5.0 and FMF's README (the old phone-icon.png stays, said in the README). Started: "Loading [RestraintHub
  2.5.0]", FMF 0.1.0 ready, the restraint mods load, U opens FMF; no FMF or hub errors (the copy's known Unity type-load lines and CollarAsset
  needing Cosplay Loader).
- Cosplay Loader's DLL put into `plugins` for one start: the warning and the notice above, its packs left to it, 0 FMF errors. (The notice on
  screen was not caught in the screenshot; the log has it.)
- `python build/ci.py package` in mods/FMF -> the same 8 files as `sfmdev package FMF`; `mod_name` / `shipped_projects` on SpreaderBar,
  Binders, ShockCollar -> themselves, nothing shipped. `selftest` green after the sfmdev change.

## Release 1, E.1 - the restraint mods' checks on FMF (2026-11-28, L3)

The core checks every restraint mod's own L3 records share, rerun through FMF with the **new versions** (Binders, Harness, Hogtie,
NippleTether, SpreaderBar, WallRestraint, Yoke 3.0.0, MagicCircle 2.0.0, ShockCollar 1.0.0) on the second copy (script
`rcheck.sh` in the session's scratchpad: equip on FMF's Restraints tab, `+`, P lock, F while locked, P unlock with the key, equip
again, struggle free with F held until "Escaped"). A first pass ran by mistake with the **old** releases (the copy's plugin folders
had been restored): SpreaderBar 2.0.0, Yoke 2.0.0, Binders 2.0.0, Harness 2.1.0 passed the same steps - so older versions work with
FMF too, as the F3M text says.

| Mod | equip | `+` | lock / refused / key | struggle | seen on her |
|---|---|---|---|---|---|
| SpreaderBar 3.0.0 | put on | width 26 -> 27 cm | Locked; "locked - press P to open it with the Handcuff Key"; Removed by key | success, Escaped | bar at the ankles (screenshot) |
| Yoke 3.0.0 | put on | width step | as above | success, Escaped | arms up in the yoke |
| Binders 3.0.0 | put on | (no setting) | as above | success, Escaped | red sleeves, crawl |
| Harness 3.0.0 | put on | (no setting) | as above | Escaped | the device on her |
| MagicCircle 2.0.0 | put on | stage 1 floating | as above | 3 failed attempts (chance rising, by design), then success, Escaped | circles at the ankles |
| NippleTether 3.0.0 | put on | length 54 cm | as above | success, Escaped | chains from her nipples (the game's portrait) |
| ShockCollar 1.0.0 | (worn from the save) | strength 2 | as above | Escaped | collar at the neck (portrait) |
| Hogtie 3.0.0 | Placed tab -> placed, F at it -> "used: HogtieDevice -> Hogtie" | - | NotLockable (the hub: only panel wearables lock) | success, Escaped; picked up on the Placed tab | in the device (screenshot) |
| WallRestraint 3.0.0 | Residence house wall facing west (-30.65, -115.82): "Fits here" (other directions: "no wall", "31.6 cm bump"), placed, F -> on | knees at 1.067 m (wall allows 0.546..1.286) | NotLockable | success, Escaped; picked up | on the wall (portrait; the camera starts inside the wall, as its README says) |

**Missions** (RestraintHub's test mission `RtHubTest`, installed for the run and removed): `info` lists all nine, worn ShockCollar;
`can Hogtie` True, `can WallRestraint` False "no wall in front of her"; `apply Yoke 0 20` -> Applied by=mission owner=RtHubTest, `owner`,
`remaining` 17.66, `settings` [width], `set width 120` -> `get` 120; `remove SpreaderBar` "Spreader Bar is not on"; `apply Binders` "the Yoke
holds her arms"; the timer: "Yoke taken off (timer)", Removed by=timer. `apply Yoke 0 90`, F held 6 s: "The Yoke is locked for 1:14 - you
can't struggle out.", still on; `remove Yoke` -> Removed by=mission.

**Save / load:** SpreaderBar equipped and key-locked, saved by the closet ("1 key locks", SpreaderBar "locked=True"), restarted, loaded:
"load: key locks SpreaderBar", "RtHub_Applied SpreaderBar by load", still locked ("locked: SpreaderBar; key: yes").

0 errors from FMF, the hub or any restraint mod. Learned on the way: a long F hold goes on to the next selected restraint once the first
is off (the script now lets go at "Escaped"); F at the spawn point opens the closet, and the hub ignores F while that menu is open.

## The placing mode (2026-11-28, L3; the user: a preview where the player looks, confirm with a key, red / green for valid)

**What** (`Ui/PlacingMode.cs`; RestraintHub 2.5 API `Placeable.FindSpotAt`, `PlaceAim`, `PlaceSpot.No(why, position, rotation)`):
"Place" on the Placed tab closes the screen; a copy of the placeable follows a **cross at the view's centre**; the ray **ignores her** (every
collider under her object is skipped - the user, 2026-12-02, instead of the first try's cross at 70 % of the screen height above her
head). In the third-person view she can hide the copy (the camera keeps her at the centre); in **first person (R)** nothing is in
the way. Tilting the view sets the distance. `←` / `→` turn it 15°, `Enter` places it (`Placements.Place(p, spot)`: the
hub's pre-checks again, then the same store / show / log as before), `Backspace` cancels, any menu opened later cancels (the mode
arms itself once the screen that started it has closed - a fixed 5-frame grace was too short and ended it at once). A HUD line under
the view: "Fits here" / "Not here: <why>". She can walk and look around meanwhile; at most 6 m from her.
- **The look:** the mod's own model (`Show` on a temporary root, layer Ignore Raycast, colliders off). Parts drawn with the game's
  toon shader (the handcuff material both devices copy) keep their look and get a **thick outline** - the shader's own outline
  pass, `_Outline_Color` green / red, `_Outline_Width` 12 - plus a 35 % tint of `_BaseColor`; other parts a see-through tint
  (`Particles/Standard Unlit`, alpha blended). The Standard shader in fade mode (first try) drew **magenta at the Residence** while
  it worked in the apartment.
- **A refusal shows where:** the mod returns `PlaceSpot.No(why, position, rotation)` (Hogtie: its frame is known before every check)
  and the copy turns red there; a refusal without a position puts the red copy at the aimed point (floor: facing her; wall: the
  wall at floor height below it). Nothing aimed at / too far: no copy.
- **The copy is hidden while the mod looks for a spot** (and shown again in the same frame): WallRestraint's depth probe rendered it
  as part of the wall - "the wall is not flat there (9.1 cm bump)" at the wall that fit a moment before, i.e. the copy's own thickness.
- Mods: Hogtie (`FindSpotAt`: the aimed floor point is the hips' floor point, her head away from her, turned by the player; her
  layout cached 3 s) and WallRestraint (`FindSpotAt`: the aimed wall, as if she stood 0.4 m in front of it on the floor below; the
  result reused while the aim moves < 3 cm for 2 s; the turn does not apply). A mod without `FindSpotAt`: its `FindSpot` (in front
  of her) every 0.5 s. Neither logs per call.

**Evidence** (dev copy, slot 0; Hogtie 3.0.0, WallRestraint 3.0.0):
- Apartment, Hogtie: the view at the wall -> "Not here: aim at the floor", no copy; tilted down -> "Fits here", a green outlined
  copy behind the table (screenshot); the cross on the table -> red copy, "Not here: the floor is not level there (+0.39 m at
  'table01')" (negative control); `→` twice -> the copy turned 30° (screenshot); the head into the wall -> red, "something is in the
  way (Cube (2))", six `→` -> sideways (screenshot), nearer -> green; Enter -> "placed: HogtieDevice on Apart at (-2.28, -0.00,
  -0.27)", the real device where the copy was (screenshot), teleported onto it, F -> "lock: hogtied".
- Backspace -> "ended (cancelled)", mode off; started again, TAB -> "ended (a menu opened)"; Enter on a red spot -> stays on.
- Apartment wall between the curtains, Wall Restraint: red outlined cuffs on the wall, "not flat (8.8 cm bump)" (the curtains).
- Residence house wall (-30.6, -115.7) facing west, Wall Restraint: before the fix "Fits here" once, then a 9 cm bump at every aim;
  after it "Fits here" at every aim (yaw 223..268), a green copy on the wall (screenshot), Enter -> "placed: WallRestraintFitting
  on Residence at (-30.95, -0.09, -116.07)", F -> "used: WallRestraintFitting -> WallRestraint", "locked to the wall".
- Tests: FMF 168, RestraintHub 74, Hogtie 69, WallRestraint 67 passed. No errors from FMF, the hub or the two mods; warnings only the
  known ones (the `fmf.test` pack's deliberate errors, the save's kept Cosplay Loader outfits).

**Cross at the centre, first person** (2026-12-02, the user: "Instead of the cross being offset, just ignore her. Also test this
feature in the first person mode."; dev copy). `PlacingMode::Status` now names what the ray hit:
- Third person, apartment: the cross on her back, "Fits here (aim: floor)" - the ray passed through her; the copy mostly hidden
  behind her (screenshot, as expected).
- First person (R; the mode stays on, R is no menu): the cross on the cabinet -> "aim at the floor (aim: Cube (9))", a red copy at
  its foot; on the rug -> red, "the floor is not level there (+0.39 m at 'table01')" (the copy's far end under the table, the whole
  copy visible); on the free floor -> green (screenshot); `→` x3 -> turned 45°; Enter -> "placed: HogtieDevice on Apart at (-2.11,
  -0.00, -0.22)" in the copy's pose (before / after screenshots); F there -> "used: HogtieDevice -> Hogtie", "lock: hogtied".
- First person, Residence house wall (2 m back): the cross at the door recess -> red copy, "not flat (35.2 cm bump)"; on the plain
  wall -> green copy, whole (screenshot); Enter -> "placed: WallRestraintFitting on Residence at (-30.95, -0.09, -115.39)"; F at
  it -> "lock: ok on 'AE_House_10_LOD0'", "locked to the wall". Standing at the wall in first person only the leg holes show
  (the wall fills the view) - step back to aim.
- No errors from FMF, the hub or the mods; warnings only the known ones.

**Open:** in the third-person view the copy can hide behind her (switch to first person with R, or tilt the view).

## Clothing from code mods - API 2.6 (2026-12-03, L3)

For DairyCow's top (built and moved by its own code every frame, so not a pack item). The API is in `src/RestraintHub` (2.6.0):
- `Garment` (`Garment.cs`): `Id` "pack/item", `Name`, `Description`, `Set`, `Series` (`CosplayType`), `Slot` and `Covers` as names
  (parsed by FMF like pack data), `Price`, `Rank`, the three bonuses, `Build(Transform bodyObject)`; read back: `BodyObject`,
  `Shown` (its body object is on = she wears it). `Hub.Register(Garment)` from the plugin's `Load` queues it (throws for no id/name,
  an id without '/', a duplicate, or after the records exist); `Hub.RegisteredGarments`.
- FMF: `ApiGarments.Take()` runs at the start of `CostumeRecords.TryAdd` (the title: every plugin's `Load` has run) and turns each into
  a `ClothingItem`; from then on `Backend.GarmentsClosed` refuses more. `Backend.GarmentShownFn` = `BodyObjects.Shown`. Unknown slot or
  coverage names are logged with the id and ignored.
- `Garment.HeelSize` (m, shoes; 2026-12-03): copied into the record's `HeelSize`, and above 0 the record's `CostumeCategory` is
  `Shoes` (else `Default`) - the game lifts her by a part's heel only when it is filed as shoes. Evidence (DairyCow's heels, 0.09,
  slot 1, all GeneralLeg parts off): her model object -17.5 cm under the player object bare and with the record before the change
  (Default), -8.5 cm after (Shoes), the game's Stiletto Heels -8.5; control on the live record: `EffectType` Heel alone -17.5.
- `Garment.HeelShape` (shoes, default 1; 2026-12-09): the record's `HeelToeShapeScale` (0 without a `HeelSize`), which shapes her
  feet: her body's `Foot_hill` = 100 x it (1 = the game's heels, 3 = a high stiletto without a platform). Evidence: DairyCow's
  heels with 3 -> `Foot_hill` 300 (probe), with 2 -> 200; socks keep their own 100 unless the mod copies the value.
- A mod using it declares `[BepInDependency(Hub.Guid, "^2.6.0")]`. CI of such a mod needs a hub 2.6 build: the released RestraintHub
  (2.4.0, downloaded into `lib/RestraintHub`) does not have `Garment` - until FMF is released, these mods build only in the kit.

**Evidence** (dev copy, slot 1, DairyCow registering "dairycow/milk-cap-top", Cow series, Top, covers chest):
- Log: "Loading [RestraintHub 2.6.0]", "register: dairycow/milk-cap-top (garment, Cow, Top)", "clothing: 5 items: ... dairycow/milk-cap-top
  = Cow #7 (unique 110007) ...", after the load "body object: dairycow/milk-cap-top = Cow.parts[7] (off)".
- `PlayerFacade.SetCosplayActive(Cow, 7, true)` (the game's own equip) -> "FMF_OnEquip dairycow/milk-cap-top by player", DairyCow
  "top: on", the top drawn on her (screenshot); `false` -> DairyCow's status "off", nothing drawn (negative control).
- Tests: FMF 168, RestraintHub 74 passed. The installed restraint mods (not rebuilt) all register under 2.6.0; Hogtie builds
  against it.

**Not checked:** equipping it from the Wardrobe screen and the game's costume menu by clicks (the same `SetCosplayActive` path as
the other FMF items), a priced garment in the Online Shop, the save round trip of a garment (same code as pack items).

## Lockable placeables (2026-12-05, L3; asked for by the Locker mod, phase 4 - its padlock)

**What** (RestraintHub 2.5 API, additive): `Placeable.Lockable` (default false). When true, the placeable's `InUse` wearable can be
key-locked like a panel wearable - `Locking.Lockable(r)` is now `r.Lockable && (r.InPanel || <in use of a placeable with Lockable>)`.
Everything else is the existing lock: P on the worn list locks (no key needed), struggling is refused while locked (`SayLocked`),
the Handcuff Key opens it and `Missions.TakeOff(r, "key")` calls the wearable's `TakeOff`, `KeyLocks.Tick` ends a lock when she gets
out any other way, and after a load a restored lock on a wearable she is not in is dropped after `KeyLocks.SeenTimeout` (5 s;
unit-tested). The Placed tab shows "in use · locked". Hogtie and WallRestraint keep the default (not lockable). Missions: the
mission lock (`RtHub_Apply` with seconds) already holds her; there is no mission call for the key lock.

**Evidence** (dev copy, slot 0): Hogtie built with `Lockable = true` for the test only (reverted, not committed): placed, F in, P ->
"lock: Hogtie Locked", the worn list "Hogtie [locked] (P unlock)" (the F hint gone, screenshot); F held 5 s -> still in, no
escape; Placed tab "0.0 m away · in use · locked"; P with the Handcuff Key -> "lock: Hogtie Unlocked", "RtHub_Removed Hogtie by key".
Negative control, Hogtie unchanged: P -> "lock: Hogtie NotLockable", the list "Hogtie (F)". Tests: FMF 168, RestraintHub 74.

## UI round: sets order, highlight, taking off, preview mouse (2026-12-10, L3; asked for by the user)

- **By set:** the game's sets first, then the packs' and mods' (`Registry.Sets`; a set is the game's when any of its items is), each
  under a heading (GAME / PACKS & MODS). Unit test with a game set named after the packs' in the alphabet.
- **Highlight:** the chosen entry of a list was `Select` (0.31, 0.62, 0.83) - buttons show their colour 1.3 times brighter, so it
  was drawn (0.40, 0.81, 1.0), about 1.8:1 against the white text. Now `UiKit.SelectFill` (0.13, 0.28, 0.43) with a 5 px `Select`
  bar at the left (`UiKit.RailButton`; Wardrobe and Settings lists), also the open tab and the on-state of toggles (By set, restraint
  rules, settings On). Measured in the screenshot: (59, 119, 186) while hovered, about 4.6:1.
- **Restraints:** right click / Enter / the button on an equipped restraint takes it off (`Missions.TakeOff(w, "player")`,
  `RtHub_Removed ... by player`); refused while locked or held by a mission (the button reads "Locked"). Evidence: Spreader Bar right
  click -> "Equipped", right click on its equipped card -> "Taken off", RtHub_Removed by player. Control: equipped again, P (locked),
  right click -> "locked - only the Handcuff Key opens it (P)", still worn.
- **Preview** (`Ui/Preview.cs`, all four tabs): on the picture (the topmost UI under the mouse, so not the < > buttons) a left drag
  turns (0.4 deg/px) and tilts (0.3 deg/px, -15..70 deg), the wheel zooms (x0.88 per notch, 1.0-6.5 m), a right drag moves the
  point looked at (metres per pixel at her distance; kept within +-0.6 m across her and from her feet to above her head), a middle
  click resets. A hint line sits at the picture's bottom. Saved outfit pictures show the view as it is.
  Evidence (Restraints tab, camera read back): 200 px drag -> yaw 192.6 -> 272.6; 100 px down -> pitch 2 -> 32; 3 notches -> 4.31 ->
  3.37 m; a long right drag stops at the limit; middle click -> exactly the start pose; screenshot zoomed on her legs with the bar.
  Controls: a drag and 3 notches outside the picture changed nothing; the game's main camera did not move from the wheel or drags;
  a right drag on the Wardrobe's preview equipped nothing.
- Bridge: `game drag x0 y0 x1 y1 [--button]` and `game scroll <notches> --at x y` were added for this (SfmBridge).

## Small fixes before release (2026-12-14, L3)

- **Dark clothes on dark cards:** a soft light spot (`Icons.Backdrop`, a 64 px radial texture, light blue-grey, 30 % at the centre)
  behind every Wardrobe picture. Screenshot: Latex Pony's black parts stand out (they were nearly invisible).
- **Redraw pictures** (Settings > FMF, "ITEM PICTURES"): `Icons.ForgetAll` drops the memory and disk cache. Evidence: 185 files ->
  "all pictures forgotten (185 files)" -> 0; the Wardrobe drew the shown ones again (12 files, 4-25 ms each).
- **Outfit pictures from the start view:** `Preview.Snapshot` sets the start view, renders, reads and puts the player's view back.
  Evidence: Outfits preview zoomed 6 notches and turned 44 deg, "Save current" -> the PNG shows her whole body from the front; the
  camera after saving is where the player left it.
- **Wear the whole set** (Wardrobe, By set, sets with more than one item): every owned piece not worn goes on for good through the
  try-on (one piece per slot) and the coat rule; unowned and coat-refused pieces are named. Evidence: Latex Pony -> "Wearing the set
  Latex Pony.", all 10 cards "Equipped", on her in the preview (screenshot), still worn after closing and reopening. Control: the
  second click -> "Nothing more of Latex Pony to put on." The header row was re-laid (title auto-size 20-30, search 290 px).

## The game's menus stay the game's (2026-12-14; the user: FMF must not take over the game's menu buttons)

`Ui/CostumeTab.cs` is removed (UI step 7): Inventory -> Costume shows the game's own costume page again, and the config entry
`UI.CostumeTabOpensFmf` is gone (BepInEx keeps an old line in existing cfg files as an orphan; it does nothing). FMF only adds ways
in - its TAB-menu entry and U - and redirects no game button. The remaining Harmony patches are data and rules (costume records,
saves, the hub's input and handcuff rules, messages, Escape in FMF's own text fields), none on a game menu.

## Connectors and links (2026-12-19, L3; plan `docs/plans/FMF-Connectors.md` in the kit, the user's decisions there)

**What.** Chains, ropes and leashes (0.3 - 5 m, 10 cm steps, at most 8) between **connectors**: points on her (worn restraints, the
game's collars and nipple piercings, pack items, FMF's **Nipple rings**) and in the world (FMF's **Floor ring**, **Wall eye**, **Post**;
the map's poles and railings). A link to the world holds her; one between two points on her is for looks (it never pulls her
limbs; a breast end is drawn towards the other). Never locked: the Links tab unhooks, and the escape key (V held) unhooks all.

**Code** (`src/FMF`):
- Pure logic, tested (`Logic/Links`): `LinkModel` (keys, `LinkRules`: capacity, 8 at most, lengths, `ForDistance` = distance + slack
  rounded up to 10 cm), `TetherChain` (verlet rope with collision, friction, `SkipNearA/B` for body-to-body ends), `BodyCollider`,
  `CaughtChain`, `BreastPull`.
- `Links/LiveConnectors` gathers the points every 0.2 s (keys `worn:`, `cloth:`, `placed:`, `map:`); `HerBone` finds her bones and the
  nipple points (`HerBreasts`). `GameConnectors` = the game's collars (measured, knowledge `shop-and-items.md`) and nipple piercings.
- `Links/LinkSystem`: hooking (refused through a wall: `Between`, a ray ignoring her, loose things and the player blockers), saving
  (`FMF.Links` in the save; on load the links wait up to 15 s for their ends), unhooking when an end is gone (1 s), when the stage
  changes or she is moved over 1.5 m at once ("moved"). **Holding:** in `LateUpdate` a world link stops her root (`CharacterController.Move`
  back) at its length; a foot or hand end uses her root plus the end's smoothed offset, the reach less its swing (an ankle cuff on
  1.5 m got 31 cm further otherwise). **Simulation and drawing** in the main camera's `onPreCull` (after BreastPhysics' LateUpdate).
- `LinkDraw` (chain links drawn instanced from one stadium mesh; rope and leash a tube), `Toon` (the game's toon material, knowledge
  `toys-and-dropped-items.md`), `Anchors` (the three placeables), `NippleRings` (a garment with two rings on the nipple points),
  `MapAnchors` (a collider is a pole / railing when it is a thin capsule, a bar-shaped box, or the top edge of a thin panel, drawn,
  and placed like one - `PoleRules`, tested: an upright on the ground, a bar or railing top 0.5 - 2.2 m up; census of every map in
  the kit's `docs/knowledge/api-notes/level-geometry.md`),
  `TravelGuard` (doors and fast travel refused while she is held), `BreastLink` (BreastPhysics' pull, optional).
- UI: `Ui/LinksTab` (tab 4: links, points on her and around her, the selected link's kind and length, Hook from here, Unhook all),
  `Ui/LinkMode` (the aiming mode: a free camera, points marked and dimmed when hidden, a preview line).
- API (RestraintHub 2.7, `src/RestraintHub/Links.cs`): `Connector` on `Wearable`, `Garment`, `Placeable`; `Hub.Links`, `Hub.Link`,
  `Hub.Unlink`, `Hub.LinkChanged`. Packs: `connectors` (`PackFormat.md`). Missions: `RtHub_Connectors`, `RtHub_Links`, `RtHub_Link`,
  `RtHub_Unlink`, `RtHub_SetLength`, `RtHub_IsLinked`, events `RtHub_Linked` / `RtHub_Unlinked` (`Missions.md`; API 2).
- Diagnostics (`--allow-invoke`): `FMF.Links.LinkDebug` (Hook, Unhook, Place, PutOn / TakeOff a wearable, LogConnectors, Parts,
  Joints, Body, MapScan, MapCensus, Aim, OpenFastTravel), `LinkSystem::Status` / `Timing`, `TravelGuard::Patched` / `Refused`. Log `[links-debug]`.

**Evidence** (dev copy, slot 0):
- Hold: 1.5 m chain to the post - she stopped 1.53 m away; control without it 3.4 m. Map pole (StationFront `Electric_Post_Big_01`)
  2 m - held at 1.95 m; unhooked she walked through a door. Spreader bar ankle 1.5 m to the post's low ring: stretch 2.3 cm (31 cm
  before the swing fix). Breast pull: 1 m from a nipple ring, the breast drawn 6.9 cm, her body held at 1.08 m.
- Door: "links: door refused", she stayed in Apart; control: she went to Residence. Fast travel (panel opened with
  `LinkDebug.OpenFastTravel`, Central Park, Move): refused, the panel closes and the message shows, she stayed (Refused 1); control
  unhooked: she arrived in Central Park. A teleport over 1.5 m and a stage change unhook world links ("moved").
- Save / load: 2 links saved, both hooked again after the load ("by load"). A hook through the apartment's door: refused
  ("something is in the way (door04_door2)").
- Tab and aiming mode: lengths (← →, Shift 50 cm), kinds (K), Delete, Unhook all, Hook from here; the aim flow hooked a 1.2 m chain
  and returned to the tab with it selected; Backspace / Escape (held) leave.
- Connectors listed while worn: the five restraint mods' (ShockCollar padlock, SpreaderBar ankles, Yoke wrists, Harness front / sides
  / back, Binders wrists and ankles), the Nipple rings, the game's choker, a pack item's. Missions (FmfTest, installed for the run and
  removed): every function and both events, refusals (capacity, unknown kind), the length clamped to 5 m.
- Map census (`MapCensus` on all 8 maps): by shape alone kerb stones, path borders, ceiling lights and invisible colliders counted;
  with the placement rules only posts, lamp posts, street lights, a sign's pole, gazebo pillars and pipes (Residence 31, Park 32,
  StationFront 34, Mansion 1, the indoor maps 0).
- Cost: 0.35 ms a frame per link; 8 links 2.8 - 3.1 ms, 60 fps held; a 9th refused.

**Known limits:** a link hooked again after a load is not checked for walls (its ends were valid when it was saved); the game's menu
never opened the fast travel panel from the bridge (so the guard was tested on the panel opened from code - the same Move button);
links between two points on her are drawn but don't collide with each other; map anchors are found by aiming only (not listed in
the tab or `RtHub_Connectors`); railings with a mesh collider are not found; the indoor maps have no poles.

## FMF Pose - her body measured, her limbs posed by IK (2026-12-29, L3; plan in the workspace's Agent-Docs, `investigations/2026-12-29-restraint-poses-ik.md`, phases 1-2)

**What.** The restraint mods posed her arms and legs with their own maths and guessed her sizes (Yoke: neck 2.3 cm, wrists
1.6 cm from the bone; SpreaderBar: a fixed cuff size), so their rings went into her skin (Yoke neck 0.9 cm, cuffs 0.5;
SpreaderBar 1.9). FMF Pose measures her body from her meshes and solves her limbs from goals the mods name; FMF does the IK,
the joint limits, the twist bones and the bone lengths the game draws with, once for all mods, and checks the result.

**Code** (`src/FMF`):
- Pure logic, tested (`Logic/Pose`, System.Numerics; `tests/FMF.Tests/PoseTests.cs`): `PoseMath`; `LimbSolver` (two bones with
  a swivel: point and ring goals, a ring sliding over a range of the forearm or shin, bend hints, `MaxBend`, a spread of two legs
  with the hips lowered; the bend side carried with the limb's swing; the animated twist kept relative to the limb plane);
  `JointLimits` (our own ranges: elbow, knee, ankle 10-105 deg between the shin's and the foot's line, shoulder and hip swing,
  `Describe` "knee L 158 (max 155)"); `BodyProfile` (per segment 19 stations x 36 sectors, skin and with clothes, kept in the
  start bone's frame; `Radius`, `Oval`, and `Free`: how far her neighbouring parts come along a segment within a radius, by
  0.5 cm rings, the third farthest vertex each); `MeshCheck` (`SkinCloud`, `SolidMesh`, `FaceGrid`: 1 cm cells searched in
  shells, 3 cm cells for "nothing near", 1 cm ray cells for parity).
- Glue (`Pose`): `HerRig` (bones; hinge axes from the avatar's pre-rotations and limit signs; the twist bones under the lower
  bones; drawn lengths over spine, chest, neck, head and the limbs); `BodyMeasurer` (bakes her renderers minus `IgnoreMeshes`,
  skin = `SkinMeshes`, skin labelled by bone weights, clothes by the nearest skin; il2cpp arrays copied in one block from after
  their header, checked against the indexer); `PoseSystem` (the frame, measuring, checks, the backend).
- Per frame (FMF's LateUpdate): the requests that ask for legs (and every request on its first frame) get their `Update`;
  holders are picked per limb (`Priority`, then the latest started); legs (a spread when one request holds both, else single
  goals); the hips lowered; the other `Update`s; the arms in the thorax frame; twist bones released for limbs no longer held.
  Drawn lengths: applied before the solve, the animator's put back after, recorded in the main camera's `onPreCull`.
- Measuring: on first use (synchronous, ~0.1 s once), then on a worker thread (the bake on the main thread, 5-10 ms): 0.5 s after
  a request starts (without the restraint's model, `PoseRequest.Model`), when her renderers or bone lengths change (looked at
  every 60 frames), on `Hub.Body.Remeasure`. Never in the render phase.
- Put-on check, 1.25 s after a request starts (`Pose.CheckOnPutOn`): her skin and the model's meshes baked on the main thread
  (13-14 ms), compared on a worker (0.2-0.4 s), logged as `[SFM-ACCEPT] pose: <id> restraint into skin X cm (<mesh> at <part>),
  skin into restraint Y cm (...); limits: ...; solve A ms (max B); N meshes (K closed) checked in T ms (M on the main thread: her
  skin S, the restraint R); per mesh (cm): <mesh> into/inside, ...`.
- API (RestraintHub 2.8, `src/RestraintHub/Pose.cs`): `PoseRequest` (`Update`, `Goal(limb)` with `Point` / `Ring`, `Bend`, `End`
  Keep / World / Straight; `Spread`; `LowerHips`; `Priority`; `Model`; `Report`), `Hub.Pose` / `Hub.Unpose` / `Hub.TryPose`;
  `Hub.Body` (`Measured`, `Version`, `Length`, `Point`, `Radius`, `Oval`, `Free`, `Remeasure`, `Describe`).
- Config, section `Pose`: `CheckOnPutOn` (true), `TwistShare` (0.5), `IgnoreMeshes`, `SkinMeshes` (an invalid pattern falls back
  to the default). Diagnostics: `get FMF.Plugin::PoseStatus`, `call FMF.Plugin::PoseCheck <id>`; log `[SFM] pose:`.

**Evidence** (workspace copy, new game, Apartment; the independent check is AgentProbe's `pose clip`):
- Measured from the bone (skin): neck 3.8 cm, upper arm 4.0, wrist 2.6, thigh 10.1, ankle 4.0; lengths upper arm 24.0, forearm
  23.0, thigh 36.4, shin 38.6, neck 6.5 cm. Sources: `Selestia_body` (labels by bone weights), `Body.001` (the face, by the
  nearest bone), the coat and shoes as clothes.
- Offline against the mods' own solvers (800 random cases): the ring solve equals the Yoke's (elbow and hand 0.000 mm, tilt
  0.04 deg), the spread the SpreaderBar's within 0.5 mm (after the bend side was carried with the swing: 10.8 mm before).
- Yoke 3.1: `pose clip` 0.0 cm for all 5 parts; the 3.0 poser in the same session: neck 0.8, cuffs 0.5, rods 0.5. Limits none,
  solve 0.10-0.14 ms on average. Its neck ring is lifted from `NeckRingAt` 0.25 to 0.41-0.44 of her neck (`Free`: her shoulders
  reach 0.06-0.08 of it at the ring's radius); at 0.25 its edge went 0.9 cm into her shoulders, at 0.3 0.7, from 0.35 clear.
- SpreaderBar 3.1: `pose clip` 0.0 cm for all 8 parts; with `FitToBody` off (the fixed cuffs) 1.9 cm, the baseline. The 3.0
  poser with fitted cuffs also reads 0.0: the gain is the fit. Solve 0.13-0.19 ms on average.
- RestraintTemplate 2.1 (wrists held in front of her): both reached (miss 0), no limits, no hand contact.
- Cost: a request's solve 0.10-0.19 ms on average, up to ~1 ms in its first frames (7 ms before `WarmUp` compiles the solver on a
  worker at load); the check 13-14 ms on the main thread (100 ms before the block copies; 700 ms when it all ran there).
- Tests: `FMF.Tests` 314 passed (the 3 failures are the known Windows-path tests on Linux); `RestraintHub.Tests` 74.

**Known limits (phases 1-2; the torso and collisions came in phase 3, below):** `Free` doesn't measure the upper arm's and thigh's start (her torso there moves with the pose); the check counts her
skin meshes only; the first measurement after a load runs on the main thread (~0.1 s once); the drawn-lengths difference was
not seen at the default body settings, so that path is untested in game; the solve in a request's first frames (~1 ms) is
above the 0.3 ms aim.

## FMF Pose, phase 3 - her torso, a rest reference, hands and feet kept clear (2026-12-30, L3; same plan, phase 3)

**What.** Phases 1-2 posed the limbs from wherever the animation had left her, so a Hogtie put on from all fours ended in a
different pose than one put on standing (hands 1.9 cm into her body against 0.9), and nothing kept a hand out of a foot, a thigh,
the floor or a wall. Phase 3 adds the hips, spine, neck and head to the solve, a pose reference independent of the animation
(her rest pose), and a contact step for the hands and feet. The Hogtie (2.1) and WallRestraint (2.1) moved over, each with its old
poser behind its `Pose.UseFmf` setting.

**Code:**
- API (RestraintHub 2.8, unreleased): `PoseRequest.Reference` (`Animation` | `Rest`), `PoseRequest.Torso` (`TorsoGoal`: `Hips`,
  `HipsUp`, `Right`, `Chest`, `Neck`, `Head`, `Arch`; `Set(...)`), `UpdateArms` (a callback after the torso and legs, so the
  arms can be fitted to where her shoulders really are), `Collide`, `MaxTurnDeg` (35), `MaxSwivelDeg` (25), `Margin` (0.4 cm),
  `Obstacles` (`Plane`, `Bar`); `LimbGoal.BendFreedomDeg` (90; 0 = the elbow or knee exactly towards `Bend`: a cuff on the upper
  arm or a tube at the knee holds it) and `LimbGoal.Collide`; `PoseReport.TorsoMiss`, `Overlap`, `OverlapAt`, `Moved`;
  `Hub.Body.HasRest`, `Hub.Body.RestPoint(bone)` (where her rest pose puts a bone: mods measure from it so their layout does not
  depend on what she was doing).
- The rest pose: from her body renderer's bind poses (the one with the most key bones, `Body.001`, 50 bones). A bone's bind
  rotation is the inverse of its bind pose's; its rest local rotation is its parent's bind rotation inverted times its own.
  `Animator.GetHumanPose` and `humanDescription` close the game in this build (L3 2026-12-29), so the avatar's own T-pose
  cannot be read. Her bind pose is a T-pose (arms 90 deg from her sides).
- Per frame: 1. `Update` for torso, leg and first-frame requests; 2. the torso (rest: spine, chest, neck, head and clavicles to
  their rest relation; the hips turned so the line to the chest or neck lies along `HipsUp` and the hip joints along `Right`,
  then moved; the spine and chest aimed at the chest and neck, a two-bone bend when no chest is given; the neck at the head);
  3. legs; 4. the other `Update`s; 5. `UpdateArms`; 6. arms (with `Rest`, from the rest limb under the parent as it now is, so
  the result does not depend on the animation); 7. contacts; 8. twist bones released, fingers and toes to rest for rest-solved
  limbs.
- Contacts (`Logic/Pose/Contact.cs`, pure, tested): tapered capsules per segment (radii from the measured skin, the 70th percentile
  of each station), hands and feet as a slab of three capsules (`EndShape`: measured from the skin in the end bone's frame,
  length 3rd-97th percentile, width axis by PCA, half sizes at the 92nd; estimated when under 30 vertices). Each held limb with
  `Collide` is searched against the other limbs, the neck, the request's obstacles and planes: swivel (point goals) in 5 steps
  either way, then the hand or foot turned in 8 directions x 3 sizes up to `MaxTurnDeg`, then the swivel again; cost
  sum((depth + margin)^2) + 1e-7 angle^2, deterministic. Two rounds, each from the solved pose against the others as they then
  are (a limb never turns further than its limit in total). A turn-only search looks only at what the hand or foot can reach.
  `ContactCache`: the same inputs (0.1 mm, 1e-4 of a turn) give the last move back without a search.
- `LimbSolver.SolveInRange`: a point goal's swivel search to get the joints in range now stops at `BendFreedom` (it turned the
  Hogtie's elbows up to 90 deg off their cuffs to escape a shoulder-twist limit: elbows 4.3 cm off, cuff axes 10 deg).
- Diagnostics: `PoseStatus` adds `rest pose from ...`, `hands/feet (cm)`, per request `torso miss`, `moved: hand L turned 23`,
  `overlap`, and `last frame: torso X ms (rest, hips, spine and head), the mods' callbacks, legs, arms, collisions (searches
  cached N of M)`.

**Evidence** (new game, Apartment; `pose clip` is AgentProbe's independent check):
- Rest pose read in game: "rest pose from 'Body.001': 50 bones, arms 90 deg from her sides".
- Hogtie 2.1, put on standing and put on from all fours (Binders worn, then taken off, then the Hogtie): the same lock line
  (scale 0.740, ankle bar 0.101 m, shins lean 40.107 deg, hips 0.107 m up) and the same `pose clip` to the 0.1 cm: body parts into
  each other none (target 0.5 cm; the old poser in the same build: hands into each other 1.3 cm, the base 1.6 cm into a thigh,
  hands 1.4 cm into the base); the restraint 0.5 cm into her skin at most (base at the thigh, ankle cuffs 0.4-0.5); axes off
  0.0-0.4 deg, misses 0.0-0.3 cm; hands turned 35 deg (the limit) to clear her feet; limits shoulder twist -152 (min -100), as
  the old poser.
- WallRestraint 2.1 (Apartment wall `Cube (2)`, her position set to (-2.6, 0, 0), `FaceNearestWall`, `LockHere`): body parts
  into each other none, as the old poser; the arm cuffs 2.6 cm into her upper arms (old poser 1.7-1.9), the shins 3.0 cm into
  the tube's mouth (old 2.0-2.1), the collar 2.0 (same), the back rest 0.0 (old 0.4). Hip flexion -66 (min -35) is the layout's
  (the knees in the tubes), reported but not limited. Her head faces out of the wall, tipped as the layout says (the old poser
  kept the animation's head turn).
- Cost (Hogtie, after the cache and the turn-only search): 0.4 ms a frame on a quiet frame (torso 0.1, callbacks 0.07, legs
  0.06, arms 0.04, collisions 0.1 with ~97 % of searches cached), 0.9-1.3 ms on busy frames of this headless setup; before:
  2.9 ms (max 8). The 0.3 ms aim is not met.
- Tests: `FMF.Tests` 330 passed (16 contact tests; the 3 failures are the known Windows-path tests); `RestraintHub.Tests` 74;
  `Hogtie.Tests` 69; `WallRestraint.Tests` 67.

**Known limits:** WallRestraint's arm cuffs sit 0.7-0.9 cm deeper than with its old poser (the cuffs stay upright to the wall;
the rest-pose upper arm twist puts the arm's skin off the bone line differently): its `UseFmf` defaults to true like the
Hogtie's, but the cuffs should be fitted to the measured arm before release. The torso is aimed, not solved against limits.
Collisions: hands and feet only (the segments swivel for point goals when `MaxSwivelDeg` > 0); no torso capsule (the hands are
kept off her body by the mods' layouts); thighs never against each other. Six other restraint mods are not moved over yet
(decision 3 in the plan).

## FMF Pose - eased in and out (2026-12-30, L3; the user: "Instead of just snapping there I'd like the poses to be animated")

**What.** A pose started at full weight in its first frame, so she snapped into a restraint and back out of it. Now FMF eases
her: when a request starts or stops, the bones it may pose are kept as she is drawn then (the hips in the world, so a moved
root does not jump; the spine, neck, head, clavicles, limbs, twist bones and fingers / toes as local rotations), and for the
blend's time each frame's result - the solved pose, or her animation once nothing holds her - is mixed from there (slerp,
eased by `PoseMath.Ease` = 6t^5 - 15t^4 + 10t^3: no jump in speed or acceleration). A start or stop during a blend begins
from where she is drawn.

**Code:** `src/FMF/Pose/PoseBlend.cs`; `PoseSystem.Start` / `Stop` begin it, `LateTick` applies it after the solve (and
keeps running while nothing holds her until a blend-out is through); twist bones start each blended frame from the game's
rest (nothing animates them). API: `PoseRequest.BlendInSeconds` / `BlendOutSeconds` (negative = FMF's settings),
`PoseReport.Blend` (0..1; Describe "blending in 0.42"). Config `Pose.BlendInSeconds` (1.0), `Pose.BlendOutSeconds` (0.6). The
remeasure after a start waits for the blend (+0.5 s) and the put-on check runs at max(1.25 s, blend + 0.75 s). WallRestraint
2.1 keeps its cuffs and tubes where its layout put them until `Blend` reaches 1 (they follow her bones after).

**Evidence:** `sfm rec` GIFs in the workspace's `logs/gifs/2026-12-30-poses-animated/` (Yoke, SpreaderBar, Hogtie from
standing and from all fours, WallRestraint; each put on and taken off): she lowers into the hogtie, rises onto the wall, lifts
her arms into the yoke, and moves back the same way when let go. Status during the Hogtie's start: "blending in 0.876" at
frame 7. Tests: `FMF.Tests` 331 (+1 easing test; the 3 known Windows-path failures). `sfm log errors`: 0.

**Known limits:** the blend mixes joint rotations; nothing checks contacts during it (a limb may pass through the device for
a moment). The headless test setup draws ~12 frames a second, so the GIFs are choppier than the game on a real GPU.


## FMF Pose - the restraint appears once she is in it; holes off the bone (2026-12-30, L3; the user: "Fix fits. Also restraints should appear after the pose is fully taken")

**What.** (1) While FMF blends her into a pose, the request's model (`PoseRequest.Model`) is hidden: the first frame its root
exists, every enabled renderer under it is switched off and remembered; when the blend-in is through (game time since the start
>= its seconds) or the request stops, exactly those are switched on again. `PoseRequest.ShowModelWhenPosed` (default true; off =
the mod shows its model itself), `PoseReport.ModelShown`. A new request's `Report` is cleared at its start, so a mod never reads
an earlier run's "shown". Hogtie and WallRestraint keep a placed, empty device visible until `ModelShown` (she steps back into
the empty one, then the fitted one replaces it). (2) `Hub.Body.Hole(segment, from, to, out offset, out radius, clothes)`: the
smallest round hole around her outline over a range when its centre may sit off the bone line (a bone is rarely in the middle
of its limb): the profile's sector points enclosed by the smallest circle (`PoseMath.Enclose`, Welzl, deterministic), the
centre turned with the bone into the world. Kept per range, so asking every frame is cheap. (3) `HubController.Place(id)`
(diagnostics): places a placeable where she stands, as the panel does (`sfm probe call RestraintHub.HubController::Place
WallRestraintFitting`; then `sfm key f` at it).

**Code:** `PoseSystem.ShowWhenPosed` / `Reveal` (run fields `StartedGame`, `Revealed`, `Hidden`), `BodyProfile.Hole`,
`PoseMath.Enclose`, `Backend.Hole` in `PoseSystem`; API in `src/RestraintHub/Pose.cs`.

**Evidence:** WallRestraint put on with FMF: `ModelShown` false at blend 0.55, true at blend 1. The placed one entered with F:
`_emptyWaits` holds the empty rig while `ModelShown` is false, cleared (hidden) the next frame it is true. GIFs in the workspace's
`logs/gifs/2026-12-30-fit-reveal/` (no restraint while she moves to the wall; from a placed one the empty restraint stays until
she is in it). Tests: `FMF.Tests` 333 (+2: a hole 1 cm off the bone fits the 3 cm limb at 3.1 cm where the bone-centred reach
needs 4.0; enclosing circle of two points / an equilateral triangle) and the 3 known Windows-path failures.

**Known limits:** only renderers under `Model` are hidden (parts a mod draws elsewhere are its own business).
