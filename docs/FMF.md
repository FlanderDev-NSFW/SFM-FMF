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
added during the stage start in spike 2, which is why `EnsureEntries` was needed); next step for FMF: initialise `MCosplay` and add its
records at the title, keep `EnsureEntries` as the safety net.

**Not checked yet:** an outfit whose GLB passes FMF's check but fails one of the loader's deeper ones (accessor types) - the counts would
then differ and the series is reported, not mis-mapped; a save from a game with Cosplay Loader and another mod that leaves ids in the
save (reported as a count mismatch).
