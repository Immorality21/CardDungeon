# The Hub (`Assets.Scripts.Hub`)

The town between runs, and every service that hangs off it. `HubManager` drives `HubScene`;
`MerchantUI`, `PartySelectUI`, `CampaignMapUI` and `CampaignPresenter` live here too. The Forge
(`Cards/UI/MagicForgeUI`), the Bestiary (`Enemies/UI/BestiaryUI`), the Inventory
(`Items/UI/InventoryHubUI`) and the Sphere Grid (`Heroes/UI/SphereGridUI`) live with their subsystems
but are constructed and driven from here.

> **Pending split - do it when you next refactor or add to `HubManager`** (owner, 2026-10-22).
> `HubManager.cs` is ~1,800 lines. Its "THE TUTORIAL" region (~200 lines: `ReadTutorialProgress`,
> `RefreshTutorial`, the banner, the guided grid) should become its own controller in
> `Assets/Scripts/Tutorial/`, with `HubManager` only calling it on state changes; the services
> region is the next candidate. Own change, play-tested; remove this note when done.

## Three scenes, and the loop between them

```
MenuScene  ──Continue (= open the save file)──▶  HubScene
 title only                                         │  ▲
 no save read                              road ▶ run │  │ level cleared / run complete / party wipe
                                                    ▼  │
                                              MainGameScene
```

*(Split on 2026-09-05. It was one scene with a view swap until then — `docs/plans/HUB.md` §7 open
question 5 recommended keeping it that way, and that recommendation was deliberately overturned.)*

- **MenuScene is the landing scene** (build index 0) and is **dependency-free on purpose**: no
  managers, no catalogs, no save file. That is what makes room for the **save-slot picker** it is
  meant to grow — a picker cannot share a document with screens that read the save it has not chosen
  yet. With one slot today, **Continue is that choice**.
- **HubScene is where the game lives.** Both ways out of a dungeon — `DungeonManager.cs` on level
  clear *and* run complete, and `RoomActionUI`'s death screen — load **HubScene**. The game never
  returns to MenuScene on its own; the only route back is the town's explicit **Main Menu** button.
- **Scene names are string literals in exactly three places**: `HubManager.OnEnterDungeon`
  (`MainGameScene`), `HubManager.OnLeaveToMainMenu` (`MenuScene`), and the two dungeon exits
  (`HubScene`). There is no quit-to-menu or pause path from a dungeon.
- **`HubManager.MarkRunCompleted(runKey)` is a static** written by `DungeonManager` on the way out of a
  finished run — the victory screen is owed across a scene load (and names the run, with a "Now open"
  row per run the clear made startable, `CampaignOps.OpenedBy`), and statics are the only thing that
  crosses it besides `DungeonManager`'s own. It moved here with `complete-view`; leaving it on
  `MainMenuManager` would have meant the victory screen never showed.
- **Nothing is `DontDestroyOnLoad` except `MusicPlayer`.** Every manager is re-created and
  re-`Load()`ed per scene, so MenuScene → HubScene is cheap and safe by construction — the cost is
  re-reading save files. `MusicPlayer.Play(MusicTrack.Hub)` runs in *both* scenes, and requesting the
  track already playing is a no-op, so walking into town does not restart the bed.
- **HubScene must carry its own `MagicCatalog` and `MagicComboCatalog` prefab instances.** They are
  scene-wired `SingletonBehaviour`s with `[SerializeField]` lists, and `SingletonBehaviour`
  auto-creates a bare GameObject when it finds none — so a scene missing them does not throw, it
  produces an **empty** catalog and the Forge renders nothing. Keep them in the scene (the prefabs are
  `Assets/Prefabs/MagicCatalog.prefab` and `MagicComboCatalog.prefab`).
  `MetaProgressManager`, `InventoryManager` and `PartyResourceManager` load from disk in `Awake` and
  would survive auto-creation; the meta-progress prefab is placed anyway so the scene states its
  dependencies.

## The town

**A painted town, not a column of buttons.** Home used to be ten stacked `cd-menu-button`s in a
`cd-window--tall` (88%) frame with ~85 units of headroom left — *one more button* — which is the
measurement `docs/plans/HUB.md` §7 was written against. Services are lots now and the hub can grow
without a layout budget.

- **`HubSO`** (`Assets/Resources/Hub.asset`, Resources-loaded exactly like `CampaignSO` and
  `ItemCatalogSO`) holds every `BuildingSO`, the backdrop, and **`ReferenceSize`** — the pixel rect
  every authored `Position` is expressed in. Changing that rect invalidates every position.
- **`BuildingSO`** is pure content: `Key` (save id), `Service`, the two rectangles
  (`Position` + `HitSize`, `DrawOffset` + `DrawSize`), `DrawOrder`, per-state sprites,
  `PlacedByDefault`, and the progression fields — `PlacementCost`, `RequiredRunKeys`,
  `MaxLevel`, `GoldPerUpgrade` (the *first* rung's price — see `BuildingOps.UpgradeCost`) and
  `LevelGrants` (what each level buys, in the player's words).
- **Progress lives in the save** — `MetaProgressSaveData.Buildings`, the same split `CampaignSO`
  makes with `CompletedRunKeys`, so one authored town reads differently per save.
- **All rules are in `BuildingOps`** (pure, static, scene-free): `StateOf`, `LevelOf`, `InDrawOrder`,
  `LotRect`, `SpriteFor`, `UpgradeCost`, `GrantFor`, plus authoring validators. `HubPresenter` turns those into classes and
  text; `HubView` only draws. `BuildingOpsTests` and `HubContentTests` drive them with no scene.

### Two rectangles per lot, and why

`Position` + `HitSize` is **the box you can click**. `DrawOffset` + `DrawSize` is **where the sprite
paints**. They are separate fields because a painted town needs silhouettes that overlap — a tower
behind a roof, a banner past a wall — while UI Toolkit's hit-testing stays stubbornly rectangular.

`HubView` renders them as three layers: backdrop, then a **sprite layer** on draw rects, then the
**buttons** on hit rects. A button with art behind it goes transparent and drops its glyph — the
sprite is doing the identifying.

**Hover and click follow the sprite's shape** *(playtest 4 finding 47, 2026-11-10)*. Each lot is a
`HubView.LotButton` whose `ContainsPoint` tests the sprite's alpha (`SpriteAlphaMask`, pure, one texel of
slack) over where the art paints (`FitInside` of the draw rect), so a transparent corner is not the
building and an overlapping building in front wins. The highlight is a one-texel **ring around the
sprite** (`hub-lot__outline`, a runtime white texture tinted purple on hover, gold under the cursor and
for the tutorial) - no box is drawn on a shaped lot. The ring child also widens the button's bounding
box over the art, which is what lets picking ask about points outside the hit rect. **The building
textures are imported with Read/Write on** (`bld_*.png` without frame numbers, `lot_foundation.png`);
a texture without it logs one warning and that lot falls back to its rectangle. The hit rect still
places the caption, the tutorial pointer and the keyboard cursor's centre. `HubContentTests.NoTwoLots_HitBoxesOverlap` polices the hit boxes
and says nothing about the art, which is free to overlap as much as it likes.

**A lot's name and badge hang below it, never on it** (`.hub-lot__caption`, 2026-09-28). Inside the
hitbox they sat on the building's own art (the Storehouse's name over its door) and wrapped to the
lot's width mid-phrase. The caption is a child of the button: it moves with the lot, never picks and
does not wrap. A lot within `CaptionRoom` of the town's bottom edge (the campfire) takes its caption
**above** instead, or it runs off the frame.

**The town prints no costs or requirements** (the owner's call, 2026-09-28). A town where every
building printed its costs read like a spreadsheet. Beside each name there is one badge instead:
- a **lit hammer** on a gold disc, and the lot's name in gold, when it can be built or raised **right
  now** (`LotBadge.Ready`, playtest 3 finding 16: the town could not tell "on offer" from "you can buy
  this"); a **dimmed hammer** on an unbuilt lot the bag cannot pay for yet (`LotBadge.Build`). An
  upgrade nobody can afford shows nothing, as before;
- a **padlock** when the lot is not on offer yet (`LotBadge.Locked`);
- a **gold pip** on a *built* lot with something waiting inside (`LotBadge.New`, 2026-09-30): a grid
  node some owned hero can buy now, a combo upgrade at the Forge the purse covers or a recipe found since the last visit, or a Bestiary with more enemies
  met than when it was last opened (`BestiaryViewedCount`). It wins over the hammer. `HubManager.BadgeWithNews`
  decides it, since it needs the roster and the save; the presenter stays pure;
- nothing when the lot is finished.

`HubPresenter.BadgeFor` picks the badge and `HubView.SetLotBadge` draws it (icons in
`Assets/UI/Icons/hub_hammer.png` / `hub_lock.png`). The price, what the lot grants and what unlocks it
(`DescribeState`) live on the lot panel, one click away. Do not bring a text note back to the town.

### Three more constraints the renderer exists to satisfy

- **The town scales as one unit.** Everything is absolutely positioned inside one fixed-size canvas
  that is uniformly scaled and centred (`HubView.Relayout`). Scaling lots individually desyncs the
  art from the hitboxes — UITK applies a transform to hit-testing as well as to paint, which is the
  same trap `cd-window--fixed` exists to avoid.
- **UI Toolkit has no z-index.** Siblings paint in the order they are added, so `BuildingOps.InDrawOrder`
  (DrawOrder, then `Position.y` as a painter's algorithm, then list order) is the *only* thing
  deciding which building is in front. Nothing may re-sort the lots after `SetTown`.
- **A USS transition only runs on a change.** `hub-art--phasing` is therefore the *starting* state —
  `HubView.SetLotSprite` adds it, lets a frame lay out, then removes it, and the sprite animates from
  there back to its resting opacity and scale. A class that set the *end* state would animate nothing,
  because the end state is already the default.

### Building and upgrading

The gates are **on**. A lot is `Absent` until every key in its `RequiredRunKeys` is cleared, then
`Available` (a foundation, and a price), then `Built`.

- **Materials gate *whether*, gold gates *when*.** Placement spends `PlacementCost` out of the
  inventory — materials only come out of runs, so a lot depends on **where the player has been**.
  Upgrades spend `GoldPerUpgrade`, which keeps gold's tuition role and gives the hub a sink that
  scales forever.
- **Money is not in `BuildingOps`.** Affordability needs the inventory and the purse, which are
  singletons; `HubManager.CanPayFor` asks them. Every rule in `BuildingOps` stays a pure function of
  a `HubProgress`, which is what lets the tests and the balance model reason about hub states no save
  ever held. Same split `SphereGridOps.CanActivate` makes about material costs.
- **The level is recorded only after the payment succeeds**, so a failed spend can never leave a
  building standing for free.
- **A click stops at the lot panel only when there is a decision to make** — unbuilt, or upgradable.
  A finished lot opens its service directly, because a panel on every merchant visit is a tax on the
  common case (`HubPresenter.NeedsPanel`).
- **A locked lot names the run in its way** rather than saying "Locked" — a gate you cannot see the
  far side of is just a dead button (`HubManager.DescribeLotStatus`).
- **The lot panel (2026-09-30)** is one fixed size (`.hub-lotpanel`): the building's sprite (an unbuilt
  lot previews what it will become), a have / need cost table built by `HubManager.BuildLotCosts`
  (which also returns the shortfall sentence for `lot-reason`), the labelled grant, and the buttons
  **Enter, Build / Upgrade, Back** in document order — the shared cursor's first arrow lands on the
  first, and Enter is the common action on a built lot. `HubPresenter.ActionLabel` says only what the
  button does ("Build", "Upgrade to Lv 2"); the price is the table's.

#### What a level grants — the rule, and the first lot to use it

**A level grants access, capacity or information — never a raw stat.** This is not taste. `HUB.md`
§7 makes buildings a *hard* axis on the investment frontier — you cannot substitute XP for a Forge
you have not built — so a building is a **precondition the model tests**, not a currency it prices.
The moment a level grants power, gold reaches power by a second route and `InvestmentPointsPerGold`
(repriced in `BALANCING.md` §5q) is measuring the wrong world. Author capacity, ceilings, choice and
knowledge; leave stats to gear and the grid.

**The Ability Forge is the first lot with a ladder** (2026-09-17). `MaxLevel 3`, `GoldPerUpgrade`
250, and what each level buys is the **upgrade ceiling** for combos: 1 → 3 → 5.
`MetaProgressManager.UpgradeCeilingForForgeLevel` is the pure mapping, `ComboUpgradeCeiling` the
save-aware read, and every combo Can/Cost/Try path consults it instead of the old flat constant.
*(It covered abilities too until 2026-10-06, when the Forge stopped upgrading abilities: Essence
became the revisit currency and an ability grows on its hero's sphere grid through Essence-priced
nodes, `docs/plans/HUB.md` §3c. The Abilities tab is a read-only collection now.)*

Three properties make it safe, and they are the template for the next lot:

- **It gates buying, not what has been bought.** A level already paid for keeps its power forever —
  `GetComboPowerBonus` deliberately does not consult the ceiling. No hub change can reach back into
  a combo the player has already raised.
- **A full Forge lands exactly on `MaxComboUpgradeLevel`**, where the flat constant used to sit, so
  the *endgame* power ceiling is unchanged and only the ramp is gated.
  `HubContentTests.TheForge_CanBeRaisedToTheGamesUpgradeCeiling` fails if the authored ladder and the
  code ceiling ever drift apart — authored short and the deep combo levels become unsellable;
  authored tall and a level of the lot buys nothing.
- **It says so on screen before the player pays.** The Forge header carries `Forge ceiling: Lv N`,
  a capped combo reads *"raise the Forge to go further"* rather than showing a dead button, and
  the lot panel carries the promise beside the price.

**The Hall of Knowledge has a second level** (2026-11-14, the owner's plan from 2026-10-29): `MaxLevel 2`,
`GoldPerUpgrade` 200, and level 2 grants **information**: an unfound recipe's "???" row says where it
turns up (`Enemies/RecipeHintOps`, see the Recipes tab below). Level 1 keeps what the Hall always did.

**Two pieces of shared machinery landed with it**, and every later lot inherits them:

- **`BuildingOps.UpgradeCost`** — the authored `GoldPerUpgrade` buys the *first* rung, and each one
  after costs a multiple (`UpgradeCostForLevel`: 250 / 500 / 750). Flat pricing makes a ladder stop
  mattering the moment the player can afford one rung; the curve is the one `PartySlots.CostForNext`
  and `ComboUpgradeCostForNextLevel` already use, so the three ladders escalate alike. Read the cost
  through this, never off `GoldPerUpgrade` directly.
- **`BuildingSO.LevelGrants` + `HubPresenter.DescribeNextGrant`** — one authored line per level,
  shown in the lot panel as *"Level 2: …"*. Authored on the building because what a level means is
  different for every service and the town renderer must not know any of it.
  `BuildingOps.GetLevelsWithNoGrant` + `HubContentTests.EveryLevelOnSale_SaysWhatItBuys` fail on a
  priced rung that never says what it buys — the same rule `NoLot_OffersAFreeUpgrade` enforces from
  the other side.

**The Campfire is the second lot with a ladder** (2026-09-17, rethought 2026-12-05). `MaxLevel 3`, `GoldPerUpgrade` 300, and a level grants **information: which abilities combine** (`CampfireOps.ComboReachFor`, `CampfireComboOps`). Level 2 tells the combos a hero sets off with the party marching out, level 3 with the whole roster, resting heroes too, so it helps decide who goes. Until 2026-12-05 the levels sold the XP-split modes (Mentor, Catch Up); the owner found paying gold for a split read as a tax (a split only moves XP between heroes), so **all three splits are free** now and `MetaProgressManager.GetXpSplitMode` returns the stored choice. The party is four wide from the start, because buying the right to field a hero was gold buying a hero, which §5b had already ruled out. See the Heroes guide for the split itself.

**How the fire pairs abilities** (`CampfireComboOps.Combines`): two abilities make a combo when together they carry every tag it needs and each brings at least one, the `ComboDetector` rule for one tag on the target and one arriving (`CampfireComboTests.Combines_MatchesTheDetector` keeps the two in step). **Known** abilities count, not only the carried ones, since the loadout is picked in town too. A combo never set off (`IsComboDiscovered`) keeps its name hidden as "???" but shows its abilities: the fire tells what goes together, the fight tells what it does. Below level 2 the section is one line naming the level that tells it.

**The Merchant is the third lot with a ladder** (owner, 2026-12-05). `MaxLevel 3`, `GoldPerUpgrade` 300 (300 / 600), and each level grants **capacity**: shelf space for gear, 4 → 6 → 8 (`MerchantUI.StockSizeFor`, read through `CurrentStockSize` by the restock, the first stock and the bot). The rarity weights are left alone, so gold does not reach better gear. An upgrade restocks the shop at the new size at once. **Each rung also asks for a unique material** (`BuildingSO.UpgradeMaterials`, one list per rung, read through `BuildingOps.UpgradeMaterials`; the lot panel lists them beside the gold and the town's hammer waits on them): the **Trade Writ** for level 2 and the **Guild Charter** for level 3, each paid by exactly one **one-time quest** on the tavern board (below), so a rung waits on having done something as well as on the purse. `MaterialContentTests.TheMerchantsUpgradeMaterials_ComeOnlyFromOneTimeQuests` keeps them off drop tables and bounties. About eight more Merchant rungs are planned once the campaign's content is in (after the demo), each with its own quest placed at its point in the campaign.

**What the shelves hold from level 2: the Prospector's set** (owner, 2026-12-05). Four pieces (hat, coat,
gloves, boots), wearable by anyone, +1 to every stat and +8 health each, Rare, 175 gold each. Two pieces worn
add 10% more gold found, three 25%, four 50% (`ItemSetTier.GoldFindPercent`, summed over the marching party by
`GoldFind`, applied where found gold is paid: a kill, a steal, a cache and a room event, never the floor's
clear bonus). Each piece is **`ItemSO.Unique`**: `MerchantUI.StockPool` leaves out one the party owns, the Buy
tab hides one still in old stock, and caches never find one. **`ItemSO.MerchantLevel`** holds an item back until
the Merchant reaches that level (`ProspectorSetTests`).

The other three lots are still `MaxLevel 1`. `HubState.LevelOf(service)` is the seam each one reads
when its turn comes — the merchant would size its stock off it, the Sphere Hall gate grid depth
(that one is `HUB.md` phase **5**, and it changes `GreedySpend`). The **Storehouse deliberately has
no ladder**: `InventoryManager` has no capacity cap and inventing one to have something to sell
would be a nerf dressed as content. Crafting landed on 2026-10-29 without one; give it rungs only
when crafting needs something a capacity could sell.

#### The opening sequence (provisional)

Priced against the measured yields in `docs/plans/HUB.md` §7 — Scrap Iron is an order of magnitude
the most plentiful (≈31.7 a campaign), which makes it the right currency for a cheap frequent cost
and the wrong one for a gate.

| lot | offered | costs |
|---|---|---|
| Campfire | placed by default | — |
| Storehouse | placed by default | — (your own bag, never gated) |
| Hall of Progression (`sphere-hall`) | from the start | 1 Rotted Timber |
| Hall of Knowledge (`bestiary`) | from the start | 4 Scrap Iron |
| Merchant | from the start | 10 Scrap Iron · 1 Rotted Timber (was 8 + 2 until playtest 2 finding 14: timber only drops from caches) |
| Tavern | after `SealedArchive` | 4 Scrap Iron · 2 Cut Stone |
| Forge | after `TutorialRun` | 3 Cut Stone · 3 Scrap Iron (was 3 Ember Iron + 2 Slag Coal until 2026-11-02: neither drops before the Ashen Deep, so a recipe found in the Archive waited on a Forge nobody could build) |

The Sphere Hall is deliberately the cheapest thing in town and is **not** gated on a run: the grid
is where banked XP goes, and making a player finish a run before they can spend any of what they
earned reads as a lock rather than as pacing.

**Its one timber is a guarantee, not a roll.** Clearing *Dungeon Entrance* — the campaign's first
floor — always yields exactly it (`LevelDefinitionSO.GuaranteedMaterials`; see the Dungeon guide).
That is deliberate and it is the reason the field exists: the first loop a tutorial can point at
(**take the road → clear the floor → come home → build the Sphere Hall → spend your banked XP**) has
to be a promise the game keeps, and every other tap is a roll on a roll. Rotted Timber is otherwise
**cache-only** (§7 phase 1's table: ~3.1 a campaign, none from kills), and that first floor has
`TreasureRooms: 0` — so without the guarantee it produced no materials at all.
`MaterialContentTests.EveryOpeningHubCost_IsObtainableOnTheOpeningRun` is what keeps this true if
the prices or the floors move. The tutorial itself is `docs/plans/POLISH_CONTENT.md` §20.

**These numbers are a first pass, not a balance pass.** They exist so the flow is exercisable; the
yields they are priced against were measured before anything spent materials.
`HubContentTests` guards the shape rather than the values: every gate names a real run, every lot is
reachable by clearing the campaign, no line asks for more than a campaign yields, and a fresh save
always has something standing *and* something offered.

### The road is not a building

`HubService` has no `Story` member and `road-btn` is authored in `Hub.uxml`, not in `Hub.asset`. The
story is the way *out* of town, not a service the town provides, and **a building must never be able
to lock the player out of running** — `docs/plans/HUB.md` §7 open question 4, guarded by
`HubContentTests.TheStory_IsNotABuilding` alongside
`CampaignAssetTests.Campaign_NeverStrandsASaveWithNothingToPlay`.

There is also **no separate "Continue Run" affordance**: `CampaignMapUI` already renders the active
run as continuable, so the road is one door with two meanings, decided by the save.

### The campfire, and the storehouse

The two `PlacedByDefault` lots, so a fresh profile owns a working hub without the save writing
anything (`BuildingOps.LevelOf` reads a default-placed lot as level 1 on an empty save). The
campfire opens `PartySelectUI` (the party slot it used to sell is gone — see the Campfire ladder above). The storehouse is free for a different reason: it is the
player's **own bag**, not a service someone provides, and gating it would mean the loot from run one
cannot be equipped (§7 open question 6).

### Art

**Real art since 2026-09-30** (PixelLab, `docs/PIXEL_ART.md` §8c) — the September placeholders
from `tools/hub-art/` are gone from every field; that folder's scripts are dead weight now. What is
in `Assets/Sprites/Hub/`:

- `hub_backdrop.png` — 320×180, **exactly ¼ of `ReferenceSize`**, so a lot position maps to a whole
  backdrop pixel. Its horizon sits in the top fifth, the ground is open (the buildings stand on it)
  and the road runs up the right edge toward the signpost — keep that composition if it is redrawn,
  or the authored lot layout stops fitting it.
- `bld_*.png` (64×64; the campfire 96×64) and `lot_foundation.png` — 3/4-view buildings on
  transparent backgrounds, drawn at **exactly 3×** (`DrawSize` 192×192, the campfire 288×192). The
  PNGs were overwritten in place, so every GUID and `BuildingSO` reference is the original.
- `hub_signpost.png` — the road (`road-btn`) is a signpost now (`.hub-road--art`), not a panel.
- All of them import uncompressed (`textureCompression: 0`) — compression smears pixel art.

`AbsentSprite` is left **null** on purpose: a locked lot falls back to the flat slab and its glyph,
which reads as "something is coming here". `HubView` degrades to that slab wherever a sprite is
missing, so the town stays playable with no art at all. **The art layer shares the lot's state
classes** (`hub-lot--available` …); `.hub-art.hub-lot--*` clears their slab background, or a dark
box paints behind the sprite. The `hub-*` classes live at the end of
`Assets/UI/Theme/CardDungeon.uss` — but **before** `.cd-nav--selected`, which must stay last.

### Ambience — the town is alive *(2026-10-08)*

Presentation only; nothing else reads it.

- **`BuildingSO.IdleFrames` + `IdleFps`** play in place of a *built* lot's sprite (`BuildingOps.FramesFor`
  - only when built, and only author them for a lot whose level sprites are all the same art). The
  campfire and forge have 7-frame PixelLab loops (`bld_campfire_1..6.png`, `bld_forge_1..6.png`, frame 0
  the original).
- **`HubAmbientLight`** (`BuildingSO.Lights`, `HubSO.BackdropLights`): a point in design pixels (from the
  lot's DrawRect corner, or the town's), a glow (`Radius`, `Color`, `Intensity`, `Flicker`) and optional
  `EmbersPerSecond` / `SmokePerSecond`. `HubSO.TwinklingStars` + `StarField` scatter stars over the sky.
- **`UI/AmbienceLayer`** draws all of it: the glow is `fx_glow.png` (a stepped, pixel-art radial, tinted per
  light), sparks and smoke are one-backdrop-pixel squares snapped to the 4x grid, and one scheduled tick
  (50 ms) drives everything. The maths is pure in **`HubAmbience`** (`HubAmbienceTests`): flicker is two
  octaves of Perlin noise per light, never a random value per frame (a strobe). `HubView` has two layers -
  the backdrop's under the buildings, the lots' over them - and `SetLotAmbience` re-arms a lot after a
  build. Capped at 90 particles.
- **Menu backdrops** (`.cd-bg--title / --level-entry / --story-map`): `UI/BackdropAmbienceView` lays an
  `AmbienceLayer` on a canvas the image's size x4 and cover-scales it exactly as
  `scale-and-crop` scales the image, so a glow stays on its torch at any window size. Data:
  `Resources/BackdropAmbience.asset` (`BackdropAmbienceSO`), keyed by the backdrop class.
  `HubManager.RefreshBackdrop` and `MainMenuManager.Start` attach and switch it.

## UI Toolkit (this is how all game UI works)

All UI is **UI Toolkit** (UXML + USS), not uGUI. The pattern, used identically by every screen:

- A **UXML** file defines the view tree (`Assets/UI/Hub/Hub.uxml` here; also
  `Assets/UI/MainMenu/MainMenu.uxml`, `Assets/UI/Combat/MagicSelection.uxml`,
  `Assets/UI/Rooms/RoomAction.uxml`).
- A shared **theme stylesheet** `Assets/UI/Theme/CardDungeon.uss` styles everything. Each UXML links
  it via `<Style src=…>`. The `hub-*` classes live near the end — but **before** `.cd-nav--selected`,
  which must stay last (see Keyboard navigation).
- A **controller MonoBehaviour** on a `UIDocument` queries elements by name, registers `clicked`
  callbacks, and toggles views via `style.display`. Dynamic lists are built as `VisualElement`s in
  code — **no prefabs, and never at runtime what could be authored**.
- The `UIDocument` and its controller **live in the scene**, their serialized refs set in the
  inspector. The editor bootstraps that first built them (`HubUISetup`, `MainMenuUISetup` and the
  others) were removed on 2026-10-22: every scene already holds its UI, and re-running one only ever
  risked rebuilding it in the wrong scene.

**Every window wears one pixel-art frame** (2026-10-08): `Assets/UI/Frames/window_frame.png`, 24px with
6px nine-slice borders drawn at 3x (`-unity-slice-*`, `-unity-slice-scale: 3px`) on `.cd-window` and
the combat panels (`.cd-bar`, `.cd-command-window`, `.cd-party-status`, `.cd-turn-order`,
`.cd-victory`). The border is an 8px **transparent** border so content never paints over the rim, and
the fill is part of the image. A new window class should reuse that block rather than a flat border.

HubScene's `HubManager` holds `_document`, `_runDefinition` and `_partyRoster`, and the scene also
needs an EventSystem, a camera and the three prefab instances (`MagicCatalog`, `MagicComboCatalog`,
`MetaProgressManager`). MenuScene's `MainMenuManager` holds **only** `_document` — the run
definition and the roster left with the screens that needed them, which is the split working.

**The hit-test trap** is the most load-bearing UI rule here: a `cd-dock-center` window that *changes
size* leaves UITK's input hit-testing on the old transform, offsetting every click. That is why
**`campaign-view` and `grid-view` fill the screen** (`cd-window--fullscreen`, 2026-11-27, owner: pinned to
the four edges, never translate-centred, and `FitToScreen` leaves them unscaled), the other service screens
(`inventory-view`, `party-view`, `merchant-view`, `forge-view`, `bestiary-view`, `tavern-view`) are
`cd-inv-window`s whose every region exists in every state, and the town is one fixed canvas. **A
`cd-inv-window` is 88% x 90% of the screen since 2026-11-27** (owner: bigger, a little less than the two
full-screen maps, so the town shows round the rim; 90% keeps the tutorial banner's strip above it), never
below 1180x720, which the px columns need. Its size comes from the screen alone, never the content, so it
cannot resize under the cursor; a screen too small for the minimum scales it down whole (`FitToScreen`). The
detail column takes the extra width, and the Storehouse's middle list is 34% of the frame (min 360px).

## Keyboard navigation

`HubManager` owns **one** `ImmoralityGaming.Menu.KeyboardNavigator` on the document root, and it
navigates *whatever buttons are currently visible* rather than a list wired per screen — which works
because only one view is displayed at a time. Arrows move (spatially, falling back to document order
for up/down so a plain column wraps), Tab steps, Enter/Space presses, Escape backs out.

- **The town is included, not excluded.** Its lots are ordinary `Button`s and the navigator moves
  between them spatially on **`worldBound` centres**, which carry the letterbox transform — so the
  arrows follow the town as drawn, and the road and the Main Menu button join the same cursor for
  free. `HubView` deliberately has no cursor of its own.
- **`NavigatesCurrentView()` is the gate**, and it excludes the campaign map, the sphere grid, the
  bestiary and the inventory. Those four build their own cursors because they pan or scroll content
  the shared navigator cannot see; they are children of this same root, so without the gate a key
  they chose not to handle would bubble up here and be acted on twice.
- **There is no cursor until the first arrow key.** A highlight painted the moment a screen opens
  would sit on a mouse player's screen forever.
- **Escape presses the screen's own Back button** (`CancelButtonForCurrentView`) rather than calling
  the panel's `Hide` — the panels raise `OnClosed` from there and this class depends on that to get
  back to the town. The forge stacks an inspect page over its grid, so Escape backs out one layer at
  a time. **In the town Escape does nothing**: leaving for the title screen is a deliberate click,
  not something to do by accident mid-run.
- **`PanelKeyboard.Claim()` runs every frame from `Update`.** A UITK panel receives the OS keyboard
  only while its `PanelEventHandler` is the EventSystem's *selected* GameObject; clicking a UITK
  element selects it as a side effect, and clicking the background clears it again. See gotcha 15 in
  `docs/GAMEPLAY_VALIDATION.md`.
- **UI Toolkit never moves focus on its own here** *(2026-11-10, playtest 4 findings 12, 45, 46, 60)*.
  `PanelKeyboard.HoldFocus(_root)` ignores the focus change of every arrow's `NavigationMoveEvent` and
  of clicks on non-focusable buttons (`StopPropagation` does not stop it in Unity 6), and `Update` runs
  `PanelKeyboard.KeepFocusIn(KeyboardOwner())`: the root of the grid / Storehouse / tavern / Hall of
  Knowledge / story map while one is up (they listen on their own root), else the document root. A new
  screen with its own cursor must be added to `KeyboardOwner`, or after one stray click it hears nothing.
- **F1 opens the Controls screen on any hub screen**, as does the town bar's *Controls (F1)* button
  (playtest 4 finding 58). `Tutorial/ControlsPanel` listens on the document root in the trickle-down
  phase, so while it is open it takes every key before any screen's handler, and no screen here
  branches on it; its overlay (`controls-overlay`, last in Hub.uxml) takes the mouse. The list itself is
  `Tutorial/ControlsList` - **a new binding anywhere in the game needs a line there**.
- **Page Up / Page Down scroll the shown detail column** (`.cd-inv-detail__body`) on every screen,
  handled on the root (`PageDetail`) since no screen's cursor uses them (playtest 4 finding 65).
- **The tutorial answers a refused input** (finding 40): Escape on a guided screen, an arrow in a
  locked town, or another node / hero / Back on the guided grid puts "Not yet." in front of the banner
  line for `TutorialOps.NudgeSeconds` (`NudgeTutorial`; the grid also names the node in its feedback).
- **A service covers the town, it does not hide it** *(2026-09-30)*. The lot panel and every service
  call `CoverTown()`: `hub-view` stays shown but **disabled** under `hub-scrim`, so the painted town
  (and the Build sprite swap) stays on screen while the shared cursor — which only walks *enabled*
  visible buttons — cannot reach a lot behind the window, and the scrim takes the mouse. The screens
  with a backdrop of their own (story map, level entry, run complete) call `HideTown()`. Anything that
  asks "is the town the screen?" must use **`IsTownActive()`**, not `IsShown(_hubView)` —
  `NavigatesCurrentView` and the tutorial's `CurrentTutorialScreen` both do.
- **A click on the scrim closes the window on it** *(playtest 4 finding 4)*: `OnScrimClicked` presses
  the shown view's own Back button (`ScrimCloseButton`), the same path as Escape, so `CanClose` and the
  tutorial's refusals hold (a shut way out nudges "Not yet."). Ignored while the Storehouse's or the
  grid's confirm dialog is up. A new service on the scrim needs a line in `ScrimCloseButton`.
- **Every panel switch calls `ResetKeyboardNavigation()`**: the cursor pointed at a button on the
  screen that just went away, and focus may have been taken by a panel that focuses its own subtree.
- The highlight class is `cd-nav--selected`, defined **last** in `CardDungeon.uss` on purpose: every
  button class there is a single-class selector of equal specificity, so source order is what makes
  the cursor win over the button's own background — including `.hub-lot`.

## Panels

Each is a **plain view-controller** (not a MonoBehaviour): it takes the `VisualElement` subtree for
its view, queries its controls, and exposes `Show()` / `Hide()` + an `OnClosed` event. `Hide` **is**
the close path — it raises `OnClosed`, and `HubManager` never calls it directly.

- **CampaignMapUI** — the story map, and the only way to start a run. Draws `CampaignSO` as a node
  graph: cleared runs behind you, open ones ahead, locked ones greyed with a "Requires …" line,
  secret branches absent until they unlock. All progression decisions come from `CampaignOps`, all
  styling from `CampaignPresenter`. It does **not** write `Run.json` — it raises `OnRunChosen` and
  the manager does, so there is exactly one writer. Reuses `SphereGridView` as its renderer with its
  own `cm-node--*` state classes. On the inventory frame since 2026-09-30 with a legend and a detail
  column (floors of the run, what a clear opens); `Show(runKey, activeLevelIndex)` needs the level
  for the "Level 2 of 4" line. **It always opens on `DefaultSelection()`** (the run in progress, else
  the first open one) — it used to remember the last node, so Enter could reopen on a locked run. **Every visible run is named under its node** (2026-09-28,
  playtest finding 11) through `SphereGridView.NodeInfo.Caption`, which is **opt-in**: only
  `CampaignPresenter` sets it, so sphere grid nodes stay caption-free. `NodeCaptionTests` pins both
  halves — change one and the other will tell you. **Keys (playtest 4 finding 48):** the arrows move the
  node cursor and the view follows it; **WASD pans and + / - (keypad too) zoom** (`MapViewKeys`, pure;
  `SphereGridView.PanBy` / `ZoomByAtCentre`). Page Up/Down stay the hub's detail scroll. The detail
  column says **"Clearing it: X joins the party"** for a run's `JoinsOnClear` hero not yet owned
  (`CampaignOps.HeroJoiningOnClear`, finding 22).
  **It is an illustrated world map since 2026-11-22** (owner: and it must keep working, the campaign is under
  20% built), so nothing is painted for today's layout. The ground is `CampaignSO.MapGround`, one seamless
  tile repeated under every level plus `CampaignScenery.Margin`; the trees (`MapScenery`) and the rocks and
  ruins of the open moor (`MapSceneryOpen`) are scattered by the pure `CampaignScenery` **one cell at a
  time from a hash of the cell**, with a slow noise deciding woods from moor, so adding a level anywhere
  never moves what already stands; nothing stands on a visible level, its name or a trail
  (`CampaignSceneryTests`). Each level draws its landmark, `CampaignNodeEntry.MapIcon` (a 64px PixelLab
  icon, `Sprites/CampaignMap/landmark_<RunKey>.png`), with its state mark in the corner; with none it keeps
  the circle. The links are dotted trails (`SphereGridView.TrailEdges`) and the art sits on
  `SphereGridView.SetBackdrop`, a layer under the content that pans and zooms with it; both are opt-in, so
  the sphere grid is unchanged. **A new level needs one landmark**: `create_image_pro` 64x64 with
  `landmark_ThresholdEntrance.png` as the style image and the prompt the others used ("... world map
  landmark icon for a dark fantasy RPG overworld, high 3/4 top-down angle, small self-contained icon on a
  little patch of ground, muted earthy colours"), then set `MapIcon`. Everything draws at about 1.25 map
  units per art pixel (ground tile 32px at 40, landmarks 64px at 80-96, scenery `SceneryPixelScale`).
  **Hand-placed features and rivers** (2026-11-22, the owner wants "a sense of different environments"):
  `CampaignSO.MapFeatures` (a sprite, a position, a scale; `Ground` lies flat and centred, else it stands on
  its foot) and `MapRivers` (points and a width, drawn as a Catmull-Rom curve with banks). Both are placed
  in the Campaign Map Editor (**Add Feature** with the sprite beside it, **Draw River**; handles drag, Delete
  removes) from `Sprites/CampaignMap/features/` (a name with `patch` is placed as ground). The scattered
  trees keep off them (`CampaignScenery.Scatter`'s `clear` circles). `CampaignPresenter.BuildBackdrop`
  builds the whole land; the editor draws the same one. **Levels not open yet are not drawn**
  (`CampaignPresenter.ShownOnMap`, `CampaignSO.ShowLockedLevels` off, owner 2026-11-22); the editor's
  Preview fades them by the same rule. **A river wears `CampaignSO.MapRiverStrip`** when set (`Sprites/CampaignMap/map_river.png`, 240x32: a PixelLab stream stretch and its mirror image, so its two ends meet): `SphereGridView.DrawTexturedRiver` resamples the curve and lays the strip along it as a mesh, 30-pixel sections in order, each edge square to the river's direction, the band `RiverBandPerWater` (2.3) times the authored width. A replacement strip must flow left to right, keep its banks at the top and bottom rows and meet itself end to end, and lose any outline column at its ends (the first cut showed a dark seam). **A river can start and end in a cap** (`CampaignMapRiver.Source` / `Mouth`, from `CampaignSO.MapRiverCaps`: a sprite, the way its water runs, source or mouth). Six in `Sprites/CampaignMap/rivercaps/`: mountain springs flowing down / right / left, lakes taking the river from above / the left / the right. Each was made by **inpainting around a real piece of the strip**: a 96x96 canvas with 24 strip columns pasted, turned, at the middle of the joining edge (a source gets the strip's last columns, which end on the column the river starts with; a mouth its first), and PixelLab painted the rest, so the water and banks at the joint are the strip's own pixels. `CampaignPresenter.AddRiverCaps` draws a cap at the strip's pixel scale with its joining edge on the river's end point, runs the river on under the cap's stub and holds it straight for `CapStraight` as it leaves. **A new cap**: the same canvas recipe (keep it square, the stub centred on its edge; do not crop it), then a `MapRiverCaps` entry with its `Flow`. The land reaches past features and river points too (`SceneryArea`).
- **PartySelectUI** (the campfire) — which owned heroes actually march out. Writes
  `PartySaveData.SelectedHeroKeys` through `HeroRoster.SetSelectedKeys`; `DungeonManager.FieldedHeroes()`
  reads it. **On the inventory frame since 2026-09-30** (`cd-inv-window` + `cd-camp-*`): the XP-share
  strip, the roster, a detail column (with a **Combos** section after the equipped abilities, the lot's ladder) and the free XP split (`CampfireOps`).
  A roster row only **selects**; March out / Stay behind / **Lead the party** live in the
  detail column with a `party-reason` line saying why a dimmed one is dimmed — so a stray click never
  benches anyone. **Since playtest 4 (2026-11-10, findings 49, 52-54)** the four seat tiles are gone (they
  showed the lineup a second time, with a tooltip that only repeated the class): the roster is the one
  place, in the roster's own order, **never re-sorted** - marching, benching or leading never moves a
  row under the cursor - with a gold **Leader** badge (`cd-camp-row__lead-badge`) on seat 1. *Lead the
  party* on a benched hero brings them along in front when a seat is free (`CampfireLeadOps`, pure;
  refused while the run locks the lineup). Seat order beyond the leader is no longer shown.
  **The potion belt is no longer here** (owner, 2026-11-27): it moved to the level-entry screen below.
  Every control is a `Button`, so the shared navigator drives it (it is *not* one of
  the screens with its own cursor). Minimum one hero; the cap is `MetaProgressManager.GetPartyCap()`
  (four; the slot purchase is gone). The screen states the XP share as the standing cost of width.
  Reachable from the campfire and from the run-progress screen next to *Enter Dungeon*;
  `_partyOpenedFromProgress` sends Back where the player came from.
  **The lineup locks for the rest of a run** *(2026-10-02)* once its first floor is entered
  (`CampaignOps.LocksParty`: `RunKey` set and a floor generated or cleared) until it is cleared or lost.
  The screen still opens, since the leader and the XP split can still change, but March out / Stay behind dim
  with the reason in `party-reason`, and the run screen hides *Change Party*. A run only picked on
  the map is still open. Swapping mid-run was a cheese: charges are run-scoped, so a fresh hero
  replaced a spent one, and after a mid-floor quit a newcomer resumed at full HP in place of a downed hero.
  Rescues still join mid-run (`TryFieldIfRoom`). They were earned inside the run.
- **The level-entry screen** (`progress-view`, `HubManager.ShowRunProgressPanel`) — one fixed size
  (`.hub-entry`): run name + "Level N of M", a pip per floor (`BuildLevelPips`), the fielded party as
  portrait tiles with HP (`BuildPartyTiles`), **the potion belt** under them, and Enter Dungeon / Change Party / Back in that order (Change Party hidden once the run is
  underway). The arrow cursor arms on Enter Dungeon, not the belt above it (`ArmCursorOnModalScreen`).
  **The belt is packed here since 2026-11-27** (owner: "an easy-to-select option when going into the
  dungeon, just like selecting the heroes"; it was the campfire's). `PotionBeltPanel` (a plain
  view-controller, `progress-belt-0..3` + `progress-belt-picker`): one button per slot bought, a press
  opens a picker of every known type plus Empty, a type in another slot marked and swapped
  (`PotionBeltOps.Assign`, finding 50). The rest of the window is disabled under the picker, and
  `CancelButtonForCurrentView` presses the picker's Back first. Once the run's first floor is entered the
  belt is packed, like the lineup: the slots only say so. The tutorial's `EquipPotion` step points here.
- **MerchantUI** — the Gold sink (gear, and the potion belt: slots, recipes, and each type's capacity and potency, for gold plus materials - `PotionBeltSO`). Which type sits in each slot is picked on the level-entry screen (above). See the Progression guide.
  **On the inventory frame since 2026-09-30**: Buy / Sell / Potion Belt tabs, a hero strip choosing
  who gear is compared against, and a detail column reusing the inventory's grants block
  (`InventoryHubUI.AddItemLines`, `StatCell`, `DeltaCell`, `SetIcon`, `ApplyRarity` are `internal static` for this).
  Same row-selects / detail-acts split as the campfire, driven by the shared navigator.
- **MagicForgeUI** (`Cards/UI`) — the **Forge** (no longer "Ability Forge", 2026-10-29). Three tabs:
  **Craft** (opens first) - the known recipes, each input as have/need, the result's stats from the
  Storehouse's own lines, **Forge** with the reason it is dimmed; rules in `Items/CraftingOps`, the
  transaction `InventoryManager.TryCraft` (gold, then base and materials, then the result; a worn base
  hands its slot to the result). **Combos** - the Essence sink, unchanged. **Abilities** - the read-only
  collection. Undiscovered entries fold into one count row. The town's news pip shows while more
  recipes are known than at the last visit (`MetaProgressSaveData.RecipesViewedCount`). See
  `docs/plans/HUB.md` §7 phase 7. **Requires a `MagicCatalog` in the scene** or it logs a warning and shows empty.
- **InventoryHubUI** (`Items/UI`) — the between-runs bag: Equipment / All / Abilities / Consumables /
  Materials. **All** (2026-10-30) is every piece of equipment the party owns, bag and worn, with no slot
  filter (sorted by slot, rarity, name); Enter equips it on the selected hero through the same path and
  reassign confirmation as the Equipment list, or takes it off if that hero wears it. **Class items**
  (2026-11-14, `ItemSO.UsableBy`): a piece another hero cannot wear is still listed, dimmed
  (`cd-inv-row--unusable`), captioned "Mage only", with no stat chips, a "Usable by" section and note
  in the detail and no stat preview, and Enter does nothing. `InventoryManager.Equip` refuses it
  anyway, so the bot, the sandbox and crafting (a result the base's wearer cannot use goes to the
  bags) all obey one rule. **Every weapon names who can use it** (owner, 2026-11-14: "a mage cannot use a
  sword, a warrior no magic wand"): swords for the Warrior, Paladin and Rogue (she has no Agility weapon
  but her class drop); **bows for the Ranger alone** (owner, same day: Hunter's Shortbow L1, Yew Longbow L3,
  Ironwood Crossbow L4, sold and found like any gear, and the Reedstring Bow, raised to AGI +8 LCK +2 so the
  class drop stays above the shop); **daggers for the Rogue alone** (Cutpurse Knife L1, Twinfang Dirk L3,
  Nightglass Stiletto L4, and Sumpfang raised to AGI +7 LCK +3), beside the swords she keeps; the Slag Cleaver for the Warrior and Paladin; the Initiate Knife for
  the Rogue, Ranger, Warlock and Cultist; staves and sceptres for the Mage, Cleric, Warlock, Cultist and
  Tinkerer; each class weapon for its one hero. `ClassItemTests` fails on a weapon open to everyone and on a
  hero with no weapon outside their rare drop. Gear a save has on someone who may no longer wear it goes
  back to the bags when the inventory loads (`InventoryManager.RebuildEquippedCache`). Shields and armour
  are still open to all. Equipment is managed *only* here. **Redesigned 2026-09-28** into one fixed frame: a header
  band with the tabs, a portrait hero strip (muted, never hidden, on the party-wide tabs), three
  px-wide columns and a per-state hint line. Equipment is **FF-style**: the cursor walks the hero's
  slots, the middle column lists what fits the slot under it — the bag *and* what other heroes wear
  (equipping takes it off them) — and Enter moves into that list, where the detail column shows
  **only what the item changes** ("STR +3", "HP −6"; see *Stat changes* below). **All equipment** is a
  pill-shaped filter toggle in its own bar (`inv-left-filter`) above the "Equipped" header, not a slot
  row (playtest 4 finding 61); it is still the slot cursor's first stop. Esc backs out one layer. Stats are **base + bought grid nodes + gear**
  (`HeroStatCalculator`); the old screen and the campfire used `HeroSO.BaseStats` and understated
  every hero who had spent XP. Abilities are described through `HeroSnapshotUnit`, so the numbers
  are the hero's own. Item wording (slot names, bonus lines, rarity classes, the swap maths) is
  `Items/ItemPresenter` (`ItemPresenterTests`).
- **BestiaryUI** (`Enemies/UI`) — the **Hall of Knowledge** on screen since 2026-10-29 (the lot's
  `DisplayName`; the code, the service and the `bestiary` key keep the old name). Two tabs, Left/Right
  to switch. **Monsters**: on the inventory frame since 2026-09-30, met enemies as rows, the unmet as
  compact unselectable rows at the bottom, a portrait page in two columns. **Recipes**: every recipe
  in its tree (`Items/RecipeTreeOps`), indented under what it is made from; an unfound recipe is a
  **selectable** "???" row in place. **At Hall level 2 that row says where the recipe is found**
  (2026-11-14, `RecipeHintOps.HintLevel`): enemy drops (and salvage), floor clears, room events (a
  floor's `EventRecipes`, an outcome's loot or side-room chest) and quest rewards, worded through what
  the player knows: an unmet enemy is "a foe not yet met", a level the story map does not show as open,
  in progress or cleared "a level not yet reached" with its floor by number (`RecipeHintOps.IsReached`,
  with the real roster, so a hero-gated secret level stays unnamed while the map hides it). One line per enemy naming at most two levels, at most four lines.
  Below level 2 the row keeps the old "found on monsters and on cleared floors" line. Keeps its own
  Up/Down cursor.
- **SphereGridUI** (`Heroes/UI`) — the one place XP is ever spent. On the inventory frame since
  2026-09-30 (portrait strip with banked XP, frontier framing via `SphereGridView.FrameNodes`, a
  detail column with a `grid-reason` line). Keeps its own cursor (it pans content the shared
  navigator cannot see).

## Stat changes: only the change *(owner, 2026-11-10)*

Wherever the hub compares stats - the sphere grid's stat-node detail, the Storehouse's "Stats if
equipped" and its candidate-row chips, the Merchant's "If X wore it" - it shows **only the change**,
signed and coloured: "Strength +3" green, "HP −6" red, unchanged stats left out ("No change to stats"
when nothing moves). Playtest 4 findings 41-43, 65: "Strength 10 13" read as two unexplained numbers.
The one formatter is the pure `UnitStats/StatDelta` (`Format`, `FormatPercent`, `ClassFor`, `Changes`,
`Biggest`; `StatDeltaTests`), drawn through `InventoryHubUI.DeltaCell`; the colours are
`.cd-delta--better` / `.cd-delta--worse` in `CardDungeon.uss`. A stat's hover is `StatCatalog.Explain`
(what it does), never just its name. Plain stat lists (no comparison) still show values. Not converted:
the Merchant's belt upgrade lines ("2 → 3 slots") and the Forge's next-level preview, which are
upgrade ladders rather than stat comparisons.

## The tutorial

`HubManager`'s "THE TUTORIAL" region applies `Assets/Scripts/Tutorial/TutorialOps` to the town: a
**New Game** (`HubManager.RequestNewGame`, set by the title screen) skips the town and goes straight
into floor 1; home again, every lot but the Hall of Progression, the road and Main Menu are
**disabled**, the hall's panel is locked to Build then Enter, and the grid to one node
(`SphereGridUI.SetGuide`). Only `TutorialStarted`/`TutorialFinished` are saved; the step is derived.
Read **`docs/TUTORIAL.md`** before changing any of it — including why `CanPayFor` must use
`InventoryManager.Instance`, not `HasInstance`.

## The tavern is back - as the message board *(2026-11-02)*

**Bounties and quests share the board** (owner, 2026-12-05). What the board drew at random until then is a
**bounty**: three at a time, rerollable, back in the pool once collected. A **quest** (`QuestSO.OneTime`) is
pinned on top of the three from the moment its `RequiredRunKeys` are cleared (that is how it "shows up at a
point in the game"), is listed first with a gold **Quest** mark, has no Reroll, and once collected is recorded
in `QuestSaveData.Finished` and never offered again (`QuestOps.FillBoard` / `Claim` / `Reroll`, `QuestOpsTests`).
It does not take a bounty's slot and does not run the bounties' cooldown clock. A quest pays something that
matters, today a Merchant upgrade material. The code calls both a quest; the screen says which.

| quest | shows up after | asks | pays |
|---|---|---|---|
| The Bone Road | the Sealed Archive (the tavern opens) | the Lich | Trade Writ (Merchant Lv 2), 2 Echo Stones, 150 gold, 40 XP |
| The Ash Caravan | the Drowned March | the Cinder Tyrant | Guild Charter (Merchant Lv 3), 3 Echo Stones, 300 gold, 60 XP |

| What the Robe Remembers | the **Robe of Hidden Potential** is owned (`QuestSO.RequiredItem`) | own the Robe of Awakened Potential (`QuestKind.ObtainItem`) | 2 Echo Stones, 40 XP |

**An item quest** (`QuestKind.ObtainItem`) is done the moment its `TargetItem` is owned, taken or not:
`QuestOps.RecordOwned` runs in `QuestRewards.LoadBoard`, against the kept inventory, so a floor's provisional
find counts once it is banked. The robe is a 25% boss drop of the Sealed Archive's second floor (the boss-drop
rule caps them at 25%); the quest sends the player back at Fear 1 for the Altar of Infusion (Room Events guide).

Each kill quest asks for the next boss on the main line from where it appears, so the level it buys matches how far the
party has come. Wording and rewards are drafts.

**Not the old hero shop.** The owner brought the name back for **hub quests**: `HubService.Tavern`,
the `tavern` lot (after the Sealed Archive, `bld_tavern.png`), and `TavernUI` on `tavern-view` - a list
and a page like the Hall of Knowledge, its own Up/Down cursor, Enter presses the one button.

- **A board of three, drawn from a pool** (owner, 2026-11-02: quests and bounties are one thing).
  `Resources/QuestCatalog.asset` is the pool; `QuestSaveData.Board` holds three keys in slot order,
  filled at random from the quests whose `RequiredRunKeys` are cleared and that are not already up
  (`QuestOps.FillBoard`, run by `QuestRewards.LoadBoard` whenever the tavern opens or news is checked).
- **Reroll** swaps one quest not yet taken for another, in its slot, for `QuestOps.RerollGold` (100,
  flat - a free daily one waits on the player's days). Nothing is spent when nothing else can be drawn.
- **Accept, then turn in** (owner): only what happens after accepting counts; the reward waits at the
  tavern (`QuestState`: Offered, Accepted, Ready). **Collecting recycles the quest**: it leaves the
  board, its progress is dropped, it can be drawn again, and the slot is refilled at once.
- **Kinds** (`QuestKind`, appended only): `KillCount` - a `Target` enemy, a kind (`TargetTraits`), or
  anything when both are empty, optionally `RevisitOnly` (a run played again, `RunFear.IsRevisit`);
  `Wipes` (the party falls, not a quit); `ClearFloors` (stairs taken).
- **Everything counts at once** (owner): `QuestTracker` subscribes to `EnemyDefeated`, `LevelForfeited`
  and `LevelCleared` at `BeforeSceneLoad` and writes `Quests.json` there and then, wipe or no wipe.
  Called-in bodies count too. Rules are the pure **`QuestOps`** (`QuestOpsTests`); the writes are
  `QuestRewards` (a claim is saved before it pays).
- **Rewards:** an item and a count (a recipe already known is skipped), a second item (`RewardMaterial` +
  `RewardMaterialCount`, the **Echo Stone** on every quest since 2026-12-05: 1 for the light ones, 2 for
  Thin the Ranks, the undead and the demons, 3 for the two bosses), gold, and `RewardXp` banked on
  **every owned hero, benched ones included** (`HeroRoster.GrantXpToOwned`). A quest-reward recipe
  counts as a recipe source for `CraftingContentTests`.
- The town's gold pip shows while a board quest is untaken or waiting to be collected.
- **A collected quest sits out** until `QuestOps.CooldownCollections` (3) other quests have been collected
  (`QuestSaveData.Cooldowns`, counted on `Completed`): the bot found the quests that complete themselves
  (kill anything, take the stairs) coming straight back. A slot nothing can fill stays empty.
- **Only doable quests reach the board** (playtest 4 finding 14): a kill quest whose `Target` is a boss
  (or a boss's add) of some campaign run is drawn only while one of those runs can still be played - a
  cleared `Repeatable` run for a `RevisitOnly` quest, else a `Repeatable` run or one not yet cleared
  (`QuestOps.IsDoable`, fed every campaign run by `QuestRewards.CampaignRuns`). One already up that can
  no longer be done leaves the board with its progress, unless it is ready to collect. Enemies the rooms
  spawn, kinds and "anything" are not checked.
- **XP is the small part of a payout** (owner, 2026-11-02): the first draft paid 1,140 XP a hero over one
  bot game, near the ~1,400 the whole campaign pays from kills. Gold and items carry the value now.
- **The pool (2026-11-02, rewards a first draft):**

  | quest | asks | pays | after |
  |---|---|---|---|
  | Rattling in the Catacombs | 5 Skeletons | Bone Scepter recipe, 50 gold, 20 XP | Sealed Archive |
  | The Dead Do Not Rest | 15 undead | 1 Void Shard, 100 gold, 40 XP | Sealed Archive |
  | Pest Control | 10 beasts | 3 Ember Iron, 80 gold, 30 XP | Sealed Archive |
  | The Warden Wakes Again | the Abyssal Warden (Blood Stair or Drowned Chapel; was revisit-only, undoable) | 2 Void Shards, 150 gold, 40 XP | the Threshold |
  | The Mirefather's Due | the Mirefather | 2 Mire Hide, 150 gold, 40 XP | Catacombs |
  | Brimstone Work | 8 demons | 1 Cinder Glass, 120 gold, 40 XP | Drowned March |
  | Learning the Hard Way | 3 wipes | 150 gold, 20 XP | - |
  | The Long Way Down | 5 floors | 200 gold, 30 XP | - |
  | Thin the Ranks | 30 enemies | 150 gold, 20 XP | - |

  **The Echo Stone comes from quests and nothing else** (owner, 2026-12-05): it buys the ability charge nodes
  on the sphere grids (the Heroes guide). `MaterialContentTests.TheEchoStone_ComesOnlyFromQuests` fails if it
  lands on a drop table.

  A quest whose enemies are behind the player (undead in the Ashen Deep) is still doable on a revisit;
  the bot cannot do it, since it never revisits. **The bot plays the board** (`BotHub.Quests`): accepts
  everything, rerolls only revisit quests, and checks every payout against the quest (`BotHubVisit.QuestLog`).

  The Bone Scepter: Oak Staff + 4 Cut Stone + 3 Scrap Iron + 150 gold; +6 INT +5 SPR, for a wizard or
  a cleric. Cinder Glass is otherwise revisit-only, so Brimstone Work is a second way to it.

## The old tavern (the hero shop) is gone

Retired 2026-09-05 with this refactor (`NEXT_STEPS.md` §5b: *"the tavern is gone; heroes are unlocked
through progression only. Gold never buys a hero again."*). The old `TavernUI` and `tavern-view` (the
names were reused for the quest board above), `MetaProgressSaveData.TavernStock`, `ShopPricing.RecruitPrice`, `HeroSO.RecruitCost` and
`HeroRoster.RemoveOwned` are all deleted. `HeroRoster.GetRecruitable` became **`GetUnownedHeroes`** —
it is the "not yet unlocked" set an unlock system wants.

**Heroes are obtained by rescue only** (`RunLevelEntry.RescueHero`), on top of a starting lineup of
exactly one. §5b's unlock half **shipped 2026-09-06**: the record was already there
(`PartySaveData.OwnedHeroKeys`) and the missing piece was that `StartingHeroes` was handing out three
heroes, which made the authored rescues no-ops. `CampaignNodeEntry.RequiresHeroes` now lets a run gate
on owning a hero — `CampaignMapUI` reads the roster and renders the shortfall as a *"Needs in your
roster: …"* line. *"The roster screen needs a home that is not a shop"* is answered: it is the campfire.

What is still open is **where unlocks come from**: rescue is the only source, so four of the seven
heroes are unreachable content. Clearing a run, a room event, a secret node and a boss are all
unbuilt.

One consequence recorded rather than fixed: `BalanceAnalyzer` still models the widest party from the
whole catalog, which the tavern used to justify (a hero was bought with gold exactly as a party slot
is). A hero is a progression *unlock* now — a hard precondition on the frontier rather than a currency
inside it — so that assumption is marked in the code and left for the balance pass, which is paused
until the specialization refactor lands.
