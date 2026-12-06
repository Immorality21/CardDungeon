# Run Progression & Deferred Persistence (`Assets.Scripts.Dungeon`)

`DungeonManager` orchestrates a dungeon level's lifecycle and is the chokepoint for committing/discarding progress. `DungeonSaveManager` handles the per-dungeon save. Save-file formats are catalogued in `Assets/Scripts/IO/CLAUDE.md`.

> **Keep feature rules out of `DungeonManager`** (owner, 2026-10-22). It is ~1,700 lines and only
> orchestrates: a feature that needs a hook on level clear or level start gets its own class in its
> own folder and one call from here (`TutorialRewards.OnLevelCleared` is the example). When you next
> refactor it, look for more of these to move out; remove this note once it reads as wiring only.

## The Campaign (which runs exist, and in what order)

- **CampaignSO** (`Assets/Resources/Campaign.asset`, Resources-loaded like `ItemCatalogSO`) is the story line: a **directed graph of runs**, not a list. Each `CampaignNodeEntry` holds a `RunDefinitionSO`, the runs that must be cleared before it opens (`Requires` + `UnlockMode` All/Any), `Secret` (hidden on the map until unlocked), `Optional` (drawn as side content), and a `MapPosition`. Branching is the point: clearing one run can open two, one rejoining the main line (`UnlockMode.Any` on the rejoin node) and one dead-ending as optional/secret content.
- **CampaignOps** is the pure rules layer over `(campaign, completedRunKeys, activeRunKey)` — the same shape as `SphereGridOps`. `GetStates` resolves every node to `Hidden / Locked / Available / InProgress / Completed` plus `CanStart`/`CanContinue`. **While a run is in progress nothing else is startable**, because starting a second run would overwrite `Run.json` and silently discard the first.
- **Completion is meta progress, not run state.** `MetaProgressSaveData.CompletedRunKeys` records every run cleared to its final level (written by `DungeonManager.OnDungeonCleared` via `MetaProgressManager.MarkRunCompleted`), so it survives death and re-authoring. `RunDefinitionSO.Repeatable` decides whether a cleared run can be started again — **false for the tutorial**, which is what stops it being replayed.
- **The editor draws the story map's art** (2026-11-22): landmarks, ground, scenery, features and rivers, with
  **Add Feature** / **Draw River** for the hand-placed land (see the Hub guide). Feature and river handles
  are `feature:<i>` / `river:<r>:<p>` nodes on the same view.
- **Edit the graph in `Tools ▸ Campaign Map Editor`** (`Editor/CampaignMapEditorWindow`, or the Open button on the asset's inspector) *(2026-10-11)*. It draws **every** node, secret ones included, on the same `SphereGridView` the hub map uses, with arrows from prerequisite to the run it opens (`SphereGridView.DrawArrows`) and a caption naming who each run hands over and which hero it needs. Drag moves `MapPosition` (snapped to 10); **Connect** toggles an entry in the target's `Requires`; **Add Run** places a run asset (or the first one not yet on the map; **New Run…** makes one); the side pane edits the node and, under it, the run asset itself. **Preview save** runs `CampaignOps.GetStates` over a pretend save - click runs to mark them cleared, owned heroes are the starting lineup plus everyone the cleared runs hand over - and fades whatever the map would hide. A red ring is a problem the guard-rail tests would fail on; the empty-selection pane lists them all.
- **Authoring guard rails.** `CampaignOps` also answers every way a graph can be authored wrong: nodes with no run, duplicate runs, prerequisites outside the campaign, no root, and cycles/anything downstream of one (`GetUnreachableNodes`). `CampaignAssetTests` runs all of these over the real asset, plus "every run in the project is on the map".
- **The map screen** is `Assets/Scripts/MainMenu/CampaignMapUI.cs` (+ `CampaignPresenter`), reusing `SphereGridView` as its graph renderer. Positions are authored, or auto-laid-out by tier when none are set. See the MainMenu guide.
- **Play order is the graph, not `SequenceIndex`.** `CampaignOps.ComputeTiers` resolves how many runs sit before each one, using the same rule as unlocking: an `All` node lands one past its *deepest* prerequisite, an `Any` node one past its *shallowest* (the route the player can actually arrive on). `GetNodesInPlayOrder` sorts by that. Cycle members never resolve and stay at tier 0 - `GetUnreachableNodes` is what reports them. The balance analyzer walks this order; `SequenceIndex` survives only as a hint the graph supersedes.
- **A chapter can be split into runs** (`CampaignNodeEntry.Continues`, 2026-10-30): a node marked `Continues` is the next part of its prerequisite's chapter and sits in the **same tier**, so the tier-indexed balance bands and investment budgets do not shift; play order puts the parts in graph order. The Threshold is the example - three runs so the party goes home between the tutorial's town steps, since **the town is reached only at a run's end**. Its last part kept the old key `TutorialRun`, so everything gated on it is unchanged, and `CampaignOps.ImpliedCompletions` (applied in `HubManager.Start`) marks a chapter's earlier parts cleared on a save that cleared a later one - a save from before the split. A run that was *in flight* across the split is not remapped: an old `Run.json` on `TutorialRun` keeps its old floor index, so it resumes on the wrong floor of the new two-floor run (clamped to the last) - acceptable for playtest saves, worth knowing before splitting a chapter players are mid-way through.

### The runs

**Each hero's class weapon is a rare boss drop** (2026-11-14; the owner: "not guaranteed, rare, or boss
only"). `RunLevelEntry.BossDrops` is a per-floor list rolled only when *that floor's* `BossEnemy` falls
(`CombatManager.RollFloorBossDrops`, shown in the fight's loot), because one boss guards several floors and
an `EnemySO` loot table would drop it everywhere. It skips an item the party already owns, and a class
item no owned hero can wear (the saved roster plus whoever is in the fight). **10% each, on repeatable
levels only** (`ClassItemTests`): a boss kill ends its level, so a drop on a level that cannot be replayed
would be one roll ever. Each sits on the first replayable boss near where its hero joins: Warbrand
(Warrior), Sumpfang (Rogue) and the Vault-Gold Sickle (Cultist, the same Gilded Hoarder that guards the
Hollow Vault) off the Counting Room; Dawnhammer (Paladin) and the Ashwood Staff (Mage) off the Broken
Orrery; the Reedstring Bow (Ranger) and Tidebell Sceptre (Cleric) off the Mire Throne; the Clockwork
Spanner (Tinkerer) and Initiate's Athame (Warlock, the same Cinder Tyrant as his Altar) off Emberfall.
All `DropOnly` main-hand weapons with `ItemSO.UsableBy` set to their one hero.

| Run | Key | Levels | Repeatable | Opens after | Boss |
|---|---|---|---|---|---|
| Dungeon Entrance | `ThresholdEntrance` | 1 | no | — | — (the **Paladin** is its captive) |
| Upper Halls | `ThresholdHalls` | 1 | no | Dungeon Entrance (`Continues`) | — (pays the tutorial's sword) |
| The Threshold | `TutorialRun` | 2 | no | Upper Halls (`Continues`) | Abyssal Warden |
| The Drowned March | `DrownedMarch` | 5 | **yes** (revisit) | The Threshold | **Mirefather** — the **Tinkerer** joins on the clear |
| The Warrens | `TheWarrens` | 2 | **yes** | The Threshold | **Gilded Hoarder** |
| The Ashen Deep | `AshenDeep` | 3 | **yes** (revisit) | The Drowned March | **Cinder Tyrant** |
| The Hollow Vault | `HollowVault` | 1 | no | Ashen Deep **and** The Warrens (`All`) | Gilded Hoarder (120 HP override) |
| The Blood Stair | `BloodStair` | 5, all hand-drawn | no | The Threshold (optional, **`Challenge`**) | Abyssal Warden (floor 4), **Cinder Tyrant** (floor 5) |
| The Drowned Chapel | `DrownedChapel` | 2 | no | The Drowned March **+ the Tinkerer** (optional, **`Secret`**) | Abyssal Warden (120 HP override) + 2 Bog Shamans |
| The Seeping Cistern | `SeepingCistern` | 2 | no | The Warrens (optional, **`Secret`**, **`Challenge`**) | **Mother Ooze** (160 HP / 16 Str override) + 2 Spore Bloaters - the **Rogue** is the captive on floor 1 |
| The Barrow Throne | `BarrowThrone` | 1, hand-drawn | **yes** | The Catacombs (optional) | **The Barrow King** - the test boss: three phases, telegraphed, `IntendedHard` (Enemies guide) |

**The Blood Stair is a challenge run** *(2026-09-28)*. `RunDefinitionSO.Challenge` means *opens early,
meant late*: it sits on the map right after the tutorial so a new player sees that far bigger fights
exist, but it is balanced for the party the rest of the campaign produces — the analyzer measures it
against the strongest end state at the deepest tier (see the Balance guide). Floor simulation on
2026-09-28: the two-hero tutorial graduate clears floor 1 95% of the time and wipes on floor 2 every
time; the Ashen Deep party walks all five. Every floor is a `ManualLevelLayoutSO`
(`Runs/BloodStair/BloodStair_1..5`) with guaranteed spawns and pinned caches/refuges, so it plays the
same every time. The **Warlock** (the Cultist until 2026-10-04) is chained in floor 5's antechamber — the only room there a captive
can take, one door from the altar — and like every rescue he is kept only if the floor is cleared,
which on the final floor means killing the Tyrant. `CampaignAssetTests.Campaign_EveryChallengeRunIsOptional`
keeps challenge runs off the main line.

**The Hollow Vault is one of two `Secret` nodes**, and the only one whose prerequisites span
both branches - which is what gives the optional repeatable run a reason to exist beyond gold. The
other is **The Drowned Chapel** *(2026-09-30)*: it opens off the Drowned March and gates on the
**Tinkerer** (`RequiresHeroes`) - "the Tinkerer can pump the nave out" - which is sound because the
Tinkerer joins on that same clear. The **Cleric** is its captive, on floor 1 so she fights the boss floor
with you; the Chapel Cell rooms are where the **Dark Jailor** finally has a home. Secret
means hidden on the map until it unlocks, so it fails silently in two directions (unreachable, or
never hidden); `CampaignAssetTests` asserts both. **The Ashen Deep is a fire biome on purpose**: its
boss attacks as Fire and resists it, so the Fire Cloak is the answer to it - see
`docs/BALANCING.md` §5e for the four tuning passes that shape took. The cloak is the **Mage's** since
2026-10-07 (third node of her fire branch), and she is guaranteed before the Ashen Deep because the
Sealed Archive sits on the main line ahead of the March.

**The Seeping Cistern** *(2026-10-11)* is the Warrens' second branch: a `Secret` + `Challenge` run that
appears once the Warrens is cleared - it rewards the player who explores the side branch - but is
balanced for a party that has walked the March. The **Rogue** is its captive (floor 1, The Sump), the
guaranteed way in; the Cutpurse gamble in the Warrens is still there, at Agility 20 so most players
meet the Rogue here instead. The biome is poison: Bile Slimes (Caustic Spit), Spore Bloaters that burst
into poison when they die, and the **Mother Ooze**, who buds two slimes off below 60% health. Every one of
them is weak to Fire. Modelled attrition (closed form): **2.94 / 0.58** for the Warrior + Paladin a
Warrens clear produces (a wall on purpose), **0.36 / 0.53** after the Drowned March, **0.31 / 0.47**
against the strongest end state the suite measures it at. Sandbox: `Sandbox/SeepingCistern.asset`.

The tutorial forks: the main line runs **`SealedArchive` → `DrownedMarch`** *(the Archive inserted 2026-10-07)*. The Sealed Archive is two short floors whose captive is the **Mage**, on floor 1 so he fights the Broken Orrery's Stone Sentinel (weak to Lightning) with you; it is repeatable like every ordinary run, which makes the March the run rule 6 judges (`BALANCING.md` §5ad). The other branch, `TheWarrens`, is an optional repeatable dead end whose job is to fund the hub's Gold sinks (it predates the removal of the party-slot purchase). Its boss **does not drop Void Shard** (2026-10-06): a guaranteed scarce drop on a repeatable run is an infinite tap. Re-clearable runs in general are `docs/plans/REVISITS.md`. Modelled attrition: tutorial `0.25 / 0.34 / 0.32 / 0.32`, Drowned March `0.18 / 0.29 / 0.44 / 0.54`, Warrens `0.22 / 0.32`.

## Revisits — a cleared run played again, at a Fear level the player picks

A completed `Repeatable` run is a **revisit** (`docs/plans/REVISITS.md`). The story map's
**Revisit…** opens a condition picker. The choice goes into `RunSaveData.IsRevisit` + `Modifiers`,
and `DungeonManager.ApplyRunFear` resolves it into `Combat.RunFear.Current` on every level build.
That static is what enemy spawning, damage, healing and rewards read. With no active run it is
`RunFear.None`, so free play and the sandbox are never affected. Story pays once: captives and
`JoinsOnClear` already skip an owned hero, and completion is already recorded. Scarce materials
(`RevisitRulesSO.NewBestFearOnly`) drop only when a revisit beats the run's best Fear level
(`MetaProgressSaveData.RevisitRecords`). **A boss on a repeatable run must not guarantee a scarce
material any other way.** Conditions live in `Resources/Revisits.asset`.

## A dungeon save is only valid while its level is unchanged

`DungeonSaveData` stores **room indices** into a layout that is *rebuilt* from the level asset rather
than stored. So a save is valid only as long as that asset's generation parameters are — and editing
`RoomsToGenerate` or a room pool silently invalidates every in-flight save of that level. A balance
pass does that routinely.

Until 2026-08-25 nothing checked it. `WeepingCauseway` went from 11 rooms to 6 in a tuning pass, an
in-flight save of it held `CurrentRoomIndex 6`, and pressing **Continue** threw an
`ArgumentOutOfRangeException` out of `DungeonManager.RestoreSavedState` — which reads to a player as a
corrupt save rather than an out-of-date one. `DungeonSaveData.LevelKey` was already being written for
exactly this purpose and was never read back.

**`DungeonSaveCompatibility`** is now the rule, pure and covered by `DungeonSaveCompatibilityTests`.
A save is resumable only when:

- its `LevelKey` matches the level being built — compared **only when both sides have one**, since a
  save written before that field existed has none and rejecting those would throw away good runs;
- its `BiomeKey` matches the biome the floor was built with, **an empty stamp counting as none**: a biome's
  wall row moves the rooms without changing how many there are, and a save from before the level had a
  biome is exactly the one with no stamp;
- it holds exactly one room entry per built room (a differing count means the layout changed shape);
- its `CurrentRoomIndex` is inside that count.

`DungeonManager` checks it on **both** resume paths — generated and manual-layout — and on a mismatch
logs what disagreed (`Describe` names the numbers) and calls `SpawnFreshDungeon` instead. **Rejecting a
save is not losing the run:** which run, which floor, XP, gear and meta progress all live in other
files, so only the current floor restarts. The indexing in `RestoreSavedState` is also clamped, so a
future caller that forgets the gate lands the party in a real room rather than throwing.

**When you change a level's room count, expect in-flight saves of it to restart that floor.** That is
the intended behaviour, not a bug to design around.

## Run Progression System

- **RunDefinitionSO** defines one run: an ordered list of `RunLevelEntry` (each references a `LevelDefinitionSO`, a display name, optional `ManualLevelLayoutSO`, and optional `BossEnemy`).
- **Boss levels:** set `RunLevelEntry.BossEnemy` (an `EnemySO` with `IsBoss`) to make a level climax in a boss fight. After the exit room is designated and normal enemies spawn, `DungeonManager.PlaceBossIfConfigured` clears the exit room's rolled spawns and drops the boss in, followed by the level's `BossAdds`. The exit room is sealed (no flee) and the run-complete fanfare fires when the boss on the **final** level falls (`DungeonManager.IsFinalRunLevel`, surfaced via `CombatResult.RunCompleted`/`BossDefeated`). See the Enemies guide.
- **`RunLevelEntry.BossAdds`** is the boss's escort — a list of `BossAddEntry` (an `EnemySO` + a `Count` of 1–4), guaranteed rather than rolled, standing with the boss in the sealed exit room. Deliberately **not** an `EnemySpawnEntry`: a rolled climax is neither readable to the player nor priceable by the balance model, so the boss room's worst case is its expected case. Ignored when `BossEnemy` is null — an add with no boss is an authoring slip, not a room the level may populate. Every consumer (spawning, `RunCurveModel`, the floor simulation, the analyzer's per-level enemy list) goes through `RunLevelEntry.EnumerateBossAdds()`, which flattens the list to one `EnemySO` per body, so none of them can disagree about who stands in the exit room.
  Adds exist because a boss **alone** put `MinBossToTrashRatio` in direct conflict with dense trash rooms: with trash capped at two bodies (danger is superlinear in body count — `docs/BALANCING.md` §5l), the only way left to make a climax stand out was to inflate the boss's own stats, which buys a long fight rather than a hard one. The exit room is the level's remaining danger budget.
- **`LevelDefinitionSO.MaterialTable`** is what the *place* is made of: a `List<LootDrop>` of raw
  materials rolled when a **cache** is opened (`RoomKindRewards.TreasureMaterials`), the room-side
  counterpart to an enemy's `LootTable`. Every entry rolls on its own. It is only ever rolled by a
  cache, so a level with `TreasureRooms: 0` yields none of it — silently, in the inspector; the
  balance analyzer reports it as an Economy finding. Materials ride the ordinary loot path, so they
  are **banked on level clear and forfeited on a wipe** exactly like gold and gear, which is what
  keeps buildings from becoming the death penalty `docs/plans/BALANCE_OPEN.md` §3b rejected.
- **`LevelDefinitionSO.GuaranteedMaterials` is the one drop a floor promises** *(2026-09-05)*.
  Awarded by `DungeonManager.AwardGuaranteedMaterials` on clear, before `CommitInventory`, so it
  rides the same write as everything else the floor produced and is forfeited by the same rule.

  **Every other tap is a roll on top of a roll.** `MaterialTable` needs the level to have rolled a
  cache — and a level with `TreasureRooms: 0` yields none of it, silently. An `EnemySO.LootTable`
  needs that enemy to have spawned *and* died. Neither can carry a promise, which is what anything
  that **teaches** the player needs: *Dungeon Entrance* has `TreasureRooms: 0` and an 80% Rotted
  Timber table, so before this it produced no materials at all — while the hub's Sphere Hall was
  priced at one timber and a tutorial was going to point at it.

  The guarantee is **where the table is rolled** (unconditionally, on clear), *not* a new meaning
  for `LootDrop.Chance`. Entries must be authored at `Chance 1` and
  `MaterialContentTests.EveryGuaranteedDrop_IsActuallyGuaranteed` fails on anything less — a
  promise the game silently does not keep is the worst possible failure for this table. Quantity
  ranges still apply, so "1-2 timber, always" is authorable.

  `MaterialContentTests.EveryOpeningHubCost_IsObtainableOnTheOpeningRun` closes the loop from the
  other end: anything a hub lot asks for on a fresh save must be reachable on the opening run,
  counting guarantees, caches **that actually roll**, and enemy drops.
- **RunSaveData** (`Run.json`) tracks which level the player is on (`CurrentLevelIndex`), `ActiveDungeonSeed` for resuming mid-dungeon, and `EquippedMagic` (the equipped slots **and their spent charges**, carried across levels of the run).
- **Flow:** Menu → The Story (campaign map) → pick a run → enter level 1 → clear exit room → **Descend** → level complete → menu shows next level → ... → all levels cleared → run complete (the run key is banked in `CompletedRunKeys`, opening whatever it gated on the map).
- **Win condition:** Each dungeon level is complete when the player **takes the stairs** in a cleared **exit room** (farthest room from start, designated via BFS). `Room.IsExit` marks it; `RoomActionUI`'s **Descend** button is the only caller of `CombatManager.NotifyDungeonCleared()`, so finishing a level is always a decision - the player can sweep rooms they skipped or spend an event they walked past first. Clearing the exit room does *not* end the level by itself.
- **Room events:** `DungeonManager.PlaceRoomEvents` is one pass. For every eligible room
  (`IsEventEligible`: not the start room, not a connector, no captive - the exit room *is* allowed,
  since descending is a button), each of the room template's `RoomSO.PossibleEvents` is rolled against
  its own `SpawnChancePercent` (plus an optional stat modifier) and the first to pass takes the room.
  Authoring is therefore split on purpose: the room template says what *kind* of event fits it, the
  event says how *rare* it is. `LevelDefinitionSO.EventsPerLevel` and `RoomSO.GuaranteedEvent` are
  both gone - they were two ways of saying the same thing, and a per-level budget made every eligible
  room in a small level a near certainty. Random but seed-deterministic, exactly like captive
  placement — which is what lets the save record only *that* an event was consumed and trust
  regeneration to put it back in the same room. See `Assets/Scripts/Rooms/CLAUDE.md`.
- **Manual levels:** `RunLevelEntry.ManualLayout` references a `ManualLevelLayoutSO` (room positions, door connections, start/exit rooms, optional enemy overrides). Edited via Tools → Level Layout Editor. Used for tutorial levels.
  - **A room's kind can be authored** *(2026-09-28)*. `ManualRoomEntry.Kind` pins a cache or a refuge to that room. `DungeonManager.PlaceRoomKinds` applies authored kinds first and counts them against the level's `TreasureRooms`/`RestRooms`; only the remainder is promoted at random. Without it the quota's random draw can land on the fight a hand-drawn floor was built around — on the first build of The Blood Stair it took The Red Cloister's three-enemy centre room. The model agrees (`RunCurveModel.KindCount`; `BuildManualRooms` skips authored non-combat rooms). Ignored on the start and exit rooms (`ManualLevelLayoutSO.AuthoredKindAt`).
  - **A door is only placed when its two rooms share an edge.** Authored door pairs are room-index pairs, but `RoomManager.CreateDoor` needs real adjacency — so resizing a room template after a layout was authored silently severs the connection and can orphan the exit room, making the level uncompletable. (This shipped: the tutorial's room 1 went from a 3-wide to a 2-wide template and the exit became unreachable.) `RoomManager.BuildManualDungeon` now logs an **error** for any dropped authored door, the layout editor draws it red and refuses to stay quiet, and `ManualLayoutValidationTests` sweeps every layout asset for unplaceable doors and unreachable rooms. Validation lives on the SO itself: `IsDoorPlaceable`, `GetUnplaceableDoorIndices`, `GetUnreachableRoomIndices`.
- **Enemy numbers are per level.** `RunLevelEntry.EnemyTuning` (a `LevelEnemyTuning`) is where an
  enemy's real stats come from: an `EnemySO` is a template reused across the whole campaign, so the
  level it appears in owns its numbers. `DungeonManager` hands it to `EnemyManager.SetLevelTuning`
  before generation, which covers ordinary spawns, the boss, and anything a room event wakes. A
  freshly authored level is `Difficulty 1` with nothing else set, i.e. exactly the template. See
  `Assets/Scripts/Enemies/CLAUDE.md`.
- **Tooling hand-offs** (used by the sandbox, `docs/SANDBOX.md`): `PartyOverride` fields a given hero list instead of the save's selection (so a hero outside `PartyRosterSO` can play), `SeedOverride` fixes a fresh free-play seed, and the static `FreshDungeonSpawned(rooms, startRoom)` event fires once a fresh floor is built and the party placed, just before it enters the start room — the one moment rooms can be restocked unseen. Not raised on a resume. Null/unset in normal play.
- **Procedural levels:** `RunLevelEntry.ManualLayout` left null — generates a dungeon from `LevelTemplate` using the procedural pipeline (see the Rooms guide).

## Deferred Persistence

- **Equipped magic** (`DungeonManager.MagicState`, an `EquippedMagicState`). Two stores, and which applies is decided by *where in the run the level sits* rather than by precedence:
  - **mid-run** — `DungeonSaveData.EquippedMagic` (snapshotted each save, for a mid-level resume) and `RunSaveData.EquippedMagic` (committed at `OnDungeonCleared`, carrying to the next floor). These hold the slots **and their spent charges**; nothing else may touch them, or taking a staircase would hand the party a free refill.
  - **across a bench** *(2026-09-28)* — `Run.json`'s `EquippedMagic` and `SummonCharges` are **merged
    per hero** after the opening floor (`EquippedMagicState.MergeSaveData` / `SummonState.MergeSaveData`),
    because the party could change on the run screen between floors (locked once a run starts since
    2026-10-02, `CampaignOps.LocksParty`; a mid-run rescue still adds a hero, so the merge stays). Overwriting them dropped a benched
    hero: they came back unarmed, and their spent summon came back **full**. A hero fielded for the
    first time mid-run has no entry and is seeded from their loadout at full charges, like a rescue.
    Since 2026-10-02 every fielded hero is seeded the same way after the restore, on fresh floors and
    resumes alike: seeding never overwrites, so it only fills slots still empty, which means a spell
    learned or a slot bought between floors.
  - **run start** — the kit is rebuilt from scratch: each hero's chosen loadout (`MagicLoadout.json`) resolved against what their sphere grid teaches, at full charges (`EquippedMagicState.SeedFromLoadout`).

  **This was three stores until 2026-09-04.** `MagicLoadout.json` used to hold whole slot states, banked on level clear and **merged** per hero, because Draw meant a kit was something a run *accumulated* and could lose. Magic comes off the grid now and nothing in a run changes what a hero knows, so there is nothing to bank: `CommitMagicLoadout` and `EquippedMagicState.Merge` are both gone, and the file holds only the player's hub-side choice. See the Magic guide.
- **Hero health is a run resource** *(owner, 2026-11-01, `HealthCarry`)*. The party starts a run whole and **arriving on the next floor heals nobody**: what a floor hands back is its refuges, the potion belt and the party's own healing. The floor clear writes every hero's health into `RunSaveData.HeroHealth` and the next fresh floor of the same run puts it back, after `Party.HealAll`; a run's first floor carries nothing, and `HubManager.Start` empties the list. A hero who joined after the floor was cleared has no record and arrives full, like every rescue.
- **Inside a floor, `DungeonSaveData.HeroHealth`** carries current HP per hero across a quit and resume, applied in `RestoreSavedState` right after `Party.Initialize` (which derives every hero full - right for a run's start, wrong for a resume). The rules are pure and tested in `PartyHealthSnapshot`. Without it, quitting to the menu healed the party and silently refunded every room event's damage. The potion half of the sustain pool is covered too: `DungeonSaveData.ConsumablesSpent` is a per-level ledger of what was drunk, reconciled onto the inventory in the same place. It is a delta rather than a snapshot because the hub is reachable while a run is paused, and the reconcile is idempotent so it is correct whether or not `InventoryManager` survived the scene change with the potions already gone (`InventoryOperations.SpendShortfall`, `ConsumableLedgerTests`).
- **A hero who falls stays down until revived** *(2026-10-27, playtest 3 finding 9; revives 2026-12-06)*. That is
  the same record at 0 health: `HealthCarry.Restore` also turns the sprite off. A refuge never revives
  anyone (`ApplyRest` skips the fallen). In a fight, a Revive ability or the **Revive Potion** reaches only the
  fallen of that fight (`CombatManager._fallen`). While the party walks, the potion window's Revive Potion
  reaches anyone still down (`PotionWindow.DrinkNow` -> `ReviveEffectExecutor.StandUp` with no fight
  trackers), and the next fight places them because they stand. A revive *spell* outside combat is not built:
  it needs magic outside combat (owner, 2026-12-06). **The balance model carries a party-wide average**, so a hero who fell reads
  as everyone hurt, which errs easy (`FloorSimSettings.StartHealthFraction`).
- **XP and inventory are NOT saved during dungeon play.** (XP is a bank spent only at the hub's sphere-grid screen — `Hero.AddXp` moves no stats — so `BestRosterStats()` derives spawn-gate stats from committed `ActivatedNodes`, provably stable mid-run.) Changes accumulate in memory only. This now includes **consumables**: potions are `ItemSO`s in the item collection (spent via the in-combat Item command), so they follow the same deferred commit/discard lifecycle as gear. On fresh dungeon entry the healing-potion stack is topped up to the belt cap (`InventoryManager.TopUpConsumableToCap`, cap from `PartyResourceManager.GetMax(HealingPotion)`), replacing the old `PartyResourceManager.ReplenishAll`. `PartyResourceManager` is now a **carry-cap store only** (its per-dungeon current-count save — `DungeonSaveData.Resources` — is retired).
- **The party that enters is the party the player picked.** `DungeonManager.FieldedHeroes()` returns `PartySaveData.SelectedHeroKeys` resolved through `HeroRoster` and clamped to `MetaProgressManager.GetPartyCap()` — not every hero owned. It feeds `Party.Initialize` on both the fresh and the resumed path, and `BestRosterStats()` (the room-event stat gates), so a benched hero's Intelligence cannot open a tome they are not there to read. Falls back to the inline `_heroDefinitions` when no `PartyRosterSO` is wired, which is what keeps free-play in the scene working.
- **Where heroes come from** *(2026-09-30)* - three sources, and `HeroUnlockTests.EveryHeroInTheRoster_HasAWayIn`
  fails the build if a roster hero has none:
  - **a captive** - `RunLevelEntry.RescueHero` (Paladin, Mage, Ranger, Warlock, Cleric, Cultist, Rogue), below;
  - **a run's clear** - `RunDefinitionSO.JoinsOnClear` (the **Tinkerer**, Drowned March). Granted by
    `DungeonManager.GrantRunClearHero` on the final level, before `Party.CommitProgress`, so it rides
    the clear's own write and cannot be forfeited. Counted as guaranteed by
    `CampaignOps.AddRescuedHeroKeys`, so a node may gate on it, and grown into `RunCurve.EndRoster` so
    the runs it opens are measured with them;
  - **a room event** - `RoomEventOutcome.JoinsHero` (the **Rogue**, the Cutpurse in The Warrens'
    Thieves' Den - a long shot since 2026-10-11; the Rogue's sure source is now the captive of The
    Seeping Cistern). A chance, not a promise: **not** counted as guaranteed and invisible to the balance
    model, so never gate a node on a hero met this way. See the Room Events guide.

  Every mid-level join goes through `DungeonManager.JoinParty` (live party, magic slots, summons,
  deferred ownership, the level-clear window's *Joined* list).
- **A rescued hero is deferred too.** `RunLevelEntry.RescueHero` places a captive in a non-start / non-exit room (`DungeonManager.PlaceCaptiveIfConfigured`, skipped when the hero is already owned); they are **freed automatically once the room is clear** (`RoomActionUI.TryAutoRescue`, run from `SettleRoom`; there is no Rescue button since 2026-09-28 — leaving them bound was never a real choice), which calls `TryRescueCaptive`, which adds them to the live `Party` immediately — so they fight in the level's remaining rooms — and records ownership through `Party.MarkOwnedDeferred`, i.e. in memory only — which also **fields them for the next level** if the party cap has room, or a captive freed on level 1 would fight the rest of that level and then vanish from the lineup. Die before the level is cleared and they are lost with the run's XP and loot — gold never buys a hero, so that forfeiture is the whole risk. **Freed with four already fielded, they make a fifth for the rest of that floor, then wait at the campfire: the cap is not checked here, on purpose (owner, 2026-11-01), and the balance model counts them from the next floor only.** **A captive already owned is skipped**, which is why a hero must never appear in both `RunLevelEntry.RescueHero` and `PartyRosterSO.StartingHeroes`; and when a campaign node gates on that hero (`CampaignNodeEntry.RequiresHeroes`) the captive has to sit on the **required** path, which `HeroUnlockTests` enforces. A hand-authored `ManualLayout` is the reliable way to guarantee that: make the level linear and every captive-eligible room is on the only route (`DrownedMarch_2`, The Reedcage, is the worked example). The newcomer also gets their own magic slots via `EquippedMagicState.AddHero` and is seeded from their loadout at once — the run-start seeding has already happened, so without it a hero freed on floor three would be unarmed for the rest of the run.
- **Room-event state is deferred differently: it is saved at once.** Consumed events and level
  afflictions go into `DungeonSaveData` the moment they happen (`RoomActionUI` calls
  `DungeonSaveManager.Save`), because their whole purpose is to be one-shot — deferring them would
  let the player re-roll a bad outcome by quitting to the menu. `RestoreSavedState` re-applies them
  **before** trimming enemies to the saved counts, since a consumed event may have spawned enemies
  the player has since killed and the saved count is the authority on how many are left.
- **Level afflictions** (`DungeonManager.Afflictions`, a `LevelAfflictionTracker`) are cleared in
  `SpawnFreshDungeon` — they are level-scoped, unlike health — and restored
  from `DungeonSaveData.Afflictions` on resume.
- **On level completion** (`OnDungeonCleared`): `Party.CommitProgress()` and `InventoryManager.CommitInventory()` write to persistent files; dungeon save deleted; run advances (or completes). Also awards meta-currency (`MetaProgressManager.AwardLevelClear()` — see the Progression guide).
  - **Then it shows the "Level Cleared" window** (`RoomActionUI.ShowLevelCleared(summary, onContinue, onNextLevel)`). **The town is reached only at a run's end** (owner, 2026-10-30): mid-run the window offers **Continue** alone, which loads the run's next level directly, handing it over exactly as `HubManager.OnEnterDungeon` does (`DungeonManager.NextLevelAction`) — the run save is already advanced and carries magic, summons and Ultra gauges. On the run's last level it offers **Back to Town** alone. (Until 2026-10-30 both were offered mid-run and the tutorial hid Continue; going home mid-run was abused, confused the hub with a run's spent charges, and bred bugs.) Everything is committed *before* the window appears, so it is a statement, not a choice — quitting while it is up loses nothing. It exists because the clear used to pay silently (playtest 2026-09-28): the floor's pending gold, the flat `GoldPerLevelCleared` and the `EssencePerLevelCleared` all appeared in the hub with no line saying where they came from.
  - **`LevelClearSummary`** is the data: gold split into *found on the floor* (`PendingRunGold`, read before the award banks it) and *level-clear bonus*, Essence, XP per hero (`Party.XpEarnedThisLevel`, counted in `DistributeXp`), materials and items, heroes freed (`TryRescueCaptive`), and the run/level naming. Items are **diffed against disk before the commit** (`InventoryManager.GetCommittedItems` — saves are deferred, so disk is the bags as the level found them) **plus the consumption ledger**, so a potion found and drunk still counts as found. The potion-belt refill at floor start is also held in memory only, so `SpawnFreshDungeon` records it in `_levelStartGrants` and the diff counts it as already owned — without that every floor "found" its own refill. The pure half is `LevelClearSummary.ItemGains`, tested in `LevelClearSummaryTests`.
- **On party death** (`HandlePartyDeath`): awards consolation meta-currency first (survives the wipe), then deletes dungeon and run saves and `InventoryManager.Load()` reloads from disk — discarding all in-dungeon XP/items.
- `InventoryManager.SetDeferSaves(bool)` controls whether `AddItem`/`RemoveItem`/`Equip`/`Unequip` write to disk immediately or defer.
