# FMF - Flanders Manaka Framework (developer notes)

> Written in sfm-modkit, where FMF is developed with an in-game test bridge (`./tools/dev.ps1 ...`). The plan with all decisions:
> sfm-modkit `docs/plans/FMF.md`. **Status: spikes, not released.** Nothing here is for players yet.

## Spike 1 - clothing the game manages like its own, never saved (2026-11-26, L3)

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
  coverage 9, drawn.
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
