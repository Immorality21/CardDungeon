# The hub becomes a place

Campfire, materials, buildings and a staged unlock of the game — plus the gold sinks that hang off it.

> **Reads with:** [NEXT_STEPS.md](../NEXT_STEPS.md) (the index, and the **do-not-relitigate** list — check it before reopening anything here) · [Specialization](SPECIALIZATION.md) · [Combat Depth](COMBAT_DEPTH.md) · [Hub](HUB.md) · [Balance Open](BALANCE_OPEN.md) · [Polish Content](POLISH_CONTENT.md)

---

### 7. The hub becomes a place — buildings, materials, and a staged unlock of the game

> **Status: phases 1-4 shipped 2026-09-05; phase 6 started 2026-09-17; phase 7 (crafting) started 2026-10-29; phase 5 not started**
> (outlined 2026-09-01, extended 2026-09-04). **Phase 6's open question — what a building *level*
> grants — was answered on 2026-09-17: see "What phase 6 decided" below.** The phases are ordered so
> the game is playable after every one; the open questions at the end decide data shapes that are
> painful to change later.
>
> **2026-09-04 — confirmed and extended.** The whiteboard session endorsed this section as written
> (campfire first, buildings arriving with progression). Two additions: materials also pay for
> **sphere-grid nodes** (§4c), not only for buildings — see the note under machinery piece 4 — and
> **crafting** joins as a deliberately-last phase 7.
>
> **2026-09-05 — materials drop.** Phase 1 is in: ten materials, per-enemy and per-level drop
> tables, a hub Materials tab, and `MaterialYieldModel` measuring the tap. See "What phase 1
> actually landed" below for the measured yields and the two things it settled.
>
> **2026-09-05 — phases 2 and 3, plus a scene split.** `BuildingSO`/`HubSO`/`BuildingOps` +
> `MetaProgressSaveData.Buildings` + 23 tests landed, and the town replaced the ten-button home
> screen. **Every lot shipped built** at this point, behind a single constant, with the gated path
> already under test — phase 4 removed that constant the same day. Two things were added that this section did not plan: the hub
> is its **own scene** (see open question 5, now overturned) and the **tavern retired** with it.
> Open questions 3, 4 and 6 are settled below. See `Assets/Scripts/Hub/CLAUDE.md`.
>
> **2026-09-05 — phase 4, and the town gets painted.** The gates are on: a lot is Absent until its
> `RequiredRunKeys` clear, then Available with a material price, then Built. Placement spends
> materials and an upgrade spends gold, exactly as machinery piece 2 proposed. `BuildingSO` grew a
> **second rectangle** the outline did not anticipate — a draw rect separate from the hit box — so
> silhouettes can overlap while hit-testing stays rectangular, and `HubView` renders backdrop /
> sprites / buttons as three layers. Placeholder art ships (`tools/hub-art/`), the phase-in is the
> USS transition this section specified, and the build is confirmed in the hub as required.
> **What a level *grants* is not decided** — every lot is `MaxLevel 1`, so nothing is on sale that
> buys nothing; `HubState.LevelOf` is the seam waiting for phase 6.

**The vision.** The main menu stops being a menu and becomes **the hub** — a static, authored 2D
layout the player looks at, not a column of buttons. You start with a **campfire and four spots
around it** for heroes, and nothing else. As you go deeper you bring back **raw materials** (wood,
iron, hide — enemy and room drops, not currency), and you spend them to **place buildings**; later
you spend again to **upgrade** them. Every service the hub offers today is behind one of those
buildings: the Tavern, the Forge, the Merchant, the Inventory, the Bestiary, the sphere grid.
Buildings can also act as **gates on the sphere grid itself**.

The purpose is **pacing control**. The first hours become a designed sequence — one system arriving
at a time, each introduced when the player has a reason to want it — and the late game deliberately
**fans out**. That split is also the answer to a balance problem the tool already has: tight
difficulty bands are the right target for a narrow early game and the *wrong* target for a wide late
one.

#### Why this is worth doing

- **Today every system is available in minute one.** `MainMenuManager` shows ten buttons at once — so
  many that home had to become `cd-window--tall` (88%) to fit them. A new player meets the Forge, the
  sphere grid, the Tavern, gear and the Bestiary simultaneously, and none of them is *about* anything
  yet because there is no Essence, no XP, no roster and no gear.
- **It adds the one progression axis the game does not have: content unlock.** Gold, Essence, XP and
  gear are all *power*. Buildings are **access**, which is the only thing that can make the
  designer's "not yet" stick.
- **It gives loot a second job.** `LootRoller` already scales drops by rarity and depth, and
  `BestiaryEntry` already records which loot each enemy has dropped — so "the Cinder Imp drops
  ember-iron and you need ember-iron for the Forge" is a knowledge loop the game can already display,
  for free, the day materials exist.
- **It makes the campfire readable as state.** The four spots should *be* `PartySlots`.

#### The four pieces of new machinery

**1. Materials — items, not a currency.** ✅ **Shipped 2026-09-05, as written.** Materials are
`ItemSO`s with `ItemCategory.Material`: they stack (`MaxStack` 999), drop through `LootRoller`, live
in `InventoryManager`, resolve without scene wiring through the Resources `ItemCatalog`, and appear
in the Bestiary's drop record. `MetaProgressSaveData` was left alone and `PartyResourceType` was not
touched — it is the *in-run* consumable belt.

One thing the outline did not anticipate: `EnemySO.LootItem` was a **single** item, which cannot
carry both a signature weapon and the scrap a monster is made of. It became
`List<LootDrop>` — item, an optional flat `Chance` (0 = the old rarity + depth math), and a quantity
range — rolled entry by entry. That is also what lets a boss guarantee its material and a material
opt out of depth suppression entirely.

**2. `BuildingSO` + `HubSO` + `BuildingOps`.** Follow `CampaignSO` exactly, because it solved the
same problem: one Resources-loaded asset holds every building, its authored position, its per-level
material+gold cost, its unlock requirement and which view it opens; **progress lives in the save**
(`MetaProgressSaveData.Buildings`, same shape as `CompletedRunKeys`); all rules in a pure static
`BuildingOps` — the established idiom, and what makes it EditMode-testable.

**3. The hub screen — a painted town that buildings phase into.** *(Decided 2026-09-01.)* The visual
target is the **Heroes of Might & Magic town screen**. Do **not** build this on `SphereGridView` —
two of that widget's three jobs (edges, pan/zoom) are wrong for a fixed town view, and the third is
not its own: **`DirectionalNav.PickInDirection`** is a standalone static a new `HubView` can call
directly. What a painted town needs that a node canvas does not:

- **A layered composite ordered by document order.** UI Toolkit has no `z-index` — siblings paint in
  add order. `BuildingSO` needs an explicit draw order (or sort by `Position.y`).
- **Per-state art on the building, not in the view.** A sprite per state: **absent** (bare lot),
  **available** (foundation/scaffold — the affordance that makes a material worth wanting), and one
  **per level**. `BuildingOps` decides the state, the view only picks the sprite.
- **"Phase in" is a USS transition, not a new system.** `transition-property: opacity, scale` plus a
  class toggled when the build confirms. This also means **the build must be confirmed in the hub**,
  not silently applied on load.
- **The town scales as one unit or the art desyncs from the hitboxes** — one fixed-aspect container,
  the same reason the map and grid screens are `cd-window--fixed`.
- **Hit-testing is rectangular.** Overlapping silhouettes steal each other's clicks.

**4. Building gates on the sphere grid — cheap in the grid, expensive in the balance model.**
`RequiredBuildingKey` + `RequiredBuildingLevel` on `SphereGridNode` and one clause in
`SphereGridOps.CanActivate`. **The cost is downstream**: `Frontier`, `CheapestFrontierCost` and
`GreedySpend` all sit on top of `CanActivate`, and `GreedySpend` **is** the balance model's spender.
Plan for a small context object threaded through those five methods rather than a fifth positional
argument.

**4b. Material costs on grid nodes** *(added 2026-09-04)*. The same context object carries the
player's material stock, and `SphereGridNode` gains a material cost alongside `XpCost`. This is the
cheap half of a genuinely useful idea: it makes a specialization (§4c) gate on **where the player has
been** rather than on how much they have ground, which is the one thing XP can never express. Two
cautions. First, it puts a *second* currency inside `CanActivate`, and `GreedySpend` — the balance
model's spender — sits on top of it; a node the model cannot afford in materials is a node it will
route around silently unless `InvestmentFrontier` is taught the axis at the same time. Second, it
compounds with `RequiredBuildingKey` above: a node behind both a building and a material is very easy
to author into unreachability, so the "is every magic reachable" check §9b asks for should cover
materials from the day this lands, not after.

#### What this does to the balance tool (the deliberate part)

State it in `BalanceRulesSO` rather than leaving it implicit: **the analyzer's tight bands are an
early-game contract, not a whole-game one.**

- **Tiers 1–2:** current targets stand — 0 criticals, wipe rates inside the clearable band,
  difficulty monotonically rising.
- **Deep tiers:** stop judging on wipe-rate bands and judge on **route count**. A deep floor being
  brutal for one build and easy for another is the *goal*, and the current model reports it as a
  warning.
- **The frontier gains a fourth axis** — party width, grid XP, gold and **hub state**. Buildings are
  a *hard* axis: you cannot substitute XP for a Forge you have not built, so it is a precondition on
  the frontier, not a currency inside it.
- **`RunCurveModel` needs to know which buildings a curve assumes.** Default to "everything built"
  for general reporting and to explicit hub states for frontier work.

#### Suggested phases (each leaves the game playable)

| # | Phase | What lands | Why here |
|---|---|---|---|
| 1 | ✅ **Materials drop** *(2026-09-05)* | `ItemCategory.Material`, ten authored materials, per-enemy `LootTable` **and** per-level `MaterialTable`, Bestiary shows them a row at a time, hub Materials tab, `MaterialYieldModel` + two reachability findings | Pure addition; drop rates measurable before anything depends on them |
| 2 | ✅ **Buildings exist, nothing is locked** *(2026-09-05)* | `BuildingSO`/`HubSO`/`BuildingOps` + `MetaProgressSaveData.Buildings` + `BuildingOpsTests`/`HubContentTests`, **every building pre-built at level 1** | The data model lands under test while the game plays exactly as today |
| 3 | ✅ **The hub replaces home** *(2026-09-05)* | `HubView` + `HubPresenter` in a new **HubScene**; the ten buttons became six lots plus a road; flat placeholder lots, no art needed | Migration risk isolated from gating risk; placeholder art was enough |
| 4 | ✅ **Turn the gates on** *(2026-09-05)* | `RequiredRunKeys` + `PlacementCost` live; campfire **and storehouse** free, Sphere Hall/Bestiary/Merchant offered at once, **only the Forge** behind the tutorial; prices set against the phase-1 yield table | The actual design work, against a hub that already renders |
| 5 | **Grid gates + frontier axis** | `RequiredBuildingKey`, hub state through `SphereGridOps`, `InvestmentFrontier` | Needs 4 authored before it can be tuned |
| 6 | **Upgrades** — *started 2026-09-17: two lots done* | The governing rule (**a level grants access, capacity or information, never a raw stat**), the two shared pieces every later lot uses (`BuildingOps.UpgradeCost`'s escalating price, `BuildingSO.LevelGrants`' promise beside it), the **Ability Forge ladder** (`MaxLevel 3`, 250/500 gold, upgrade ceiling 1 → 3 → 5) and the **Campfire ladder** (`MaxLevel 3`, 300/600 gold; granted XP-split modes until **2026-12-05**, when the splits went free and its levels began telling which abilities combine, §7e below) — which arrived with the **party-slot purchase removed**. Four lots still `MaxLevel 1`. | The long tail; each level is a content dial, not new plumbing — and the dial is the part still to author |
| 7 | **Crafting** — *started 2026-10-29, brought forward by the owner* | Materials spend into items, not only into buildings and nodes. See "What phase 7 landed" below | *(2026-09-04)* Planned last: crafting is a **second drain** on the same drops, and a sink is only tunable once the taps and the first drain are measured. The owner brought it forward on 2026-10-29; the measuring is now the balance pass's job |

#### Open questions — settle these before Phase 2

1. ~~**Do materials survive a wipe?**~~ **Settled 2026-09-05, for free.** Materials ride the ordinary
   loot path, and that path *already* banks on floor clear and forfeits the current floor
   (`InventoryManager.SetDeferSaves` / `CommitInventory`, discarded by `HandlePartyDeath`). No new
   mechanism was needed, and buildings therefore cannot become the death penalty §3b rejected.
2. **Materials or gold — which pays for what?** Recommendation: **materials gate *whether*, gold
   gates *when*.** Placing a building needs a material only found at a certain depth; upgrading it
   costs gold (so gold keeps its §3b tuition role, and §3's "more gold sinks" is answered by a sink
   that scales forever).
3. **Are the campfire's four spots real?** Recommendation: yes — they are `PartySlots`, and buying
   the next slot happens *at the campfire*.
4. ~~**Does the campaign map become a building?**~~ **Settled 2026-09-05: no.** It is the way
   *out*, not a service. **A building must never be able to lock the player out of running** —
   `CampaignAssetTests.Campaign_NeverStrandsASaveWithNothingToPlay` encodes that rule, and
   `HubContentTests.TheStory_IsNotABuilding` now guards the structural half: `HubService` has no
   `Story` member and the road is authored in `Hub.uxml`, not in `Hub.asset`. There is no separate
   "Continue Run" door either — the map already renders the active run as continuable.
5. ~~**One scene or two?**~~ **Settled 2026-09-05: two, overturning this recommendation.** The
   argument for one scene was that a view swap is cheaper, and it was right about that. What it
   missed is the **save-slot picker**: `MenuScene` has to be showable *before* a save file is
   chosen, and it cannot share a document with screens that read the save it has not chosen yet.
   `MenuScene` is now a dependency-free title screen (three GameObjects, no managers, no save
   read) and everything else lives in `HubScene`. The cost was one extra `LoadScene` and repointing
   the two dungeon exits; nothing is `DontDestroyOnLoad` but `MusicPlayer`, so the transition is
   cheap by construction.
6. ~~**What happens to the Bestiary and Inventory?**~~ **Settled 2026-09-05, and they split.** Both
   are lots so the town reads as one place, but the **Inventory is `PlacedByDefault`** — it is the
   player's own bag, and gating it means the loot from run one cannot be equipped. The **Bestiary
   is priced** (4 Scrap Iron, offered from the start): knowledge is a service someone keeps, and it
   makes a good first thing to ever build.
7. **What is the placeholder art plan?** The town is the first part of this game that cannot ship on
   flat-colour UITK panels. Recommendation: author the sprite fields on `BuildingSO` from Phase 2 and
   fill them with flat silhouettes so Phases 3–5 are playable before any real art exists. Decide the
   backdrop's reference resolution at the same time — every authored `Position` is expressed in it.

#### What phase 6 decided (2026-09-17) — the rule, and the Forge as the first lot

**The rule: a level grants access, capacity or information — never a raw stat.** It follows from
what this section already committed to. The frontier gains buildings as a **hard** axis — you cannot
substitute XP for a Forge you have not built — so a building is a *precondition the model tests*,
not a currency inside it. A level that grants power turns gold into power by a second route and
makes `InvestmentPointsPerGold` (repriced in `BALANCING.md` §5q, and on the do-not-relitigate list)
measure the wrong world. Capacity, ceilings, choice and knowledge are all authorable without that.

**The Ability Forge is the first ladder.** `MaxLevel 3`, `GoldPerUpgrade` 250, and a level grants
the **upgrade ceiling** for abilities and combos: **1 → 3 → 5**. Three properties make it the
template rather than a one-off:

- **It gates buying, not what has been bought.** A level already paid for keeps its power forever;
  `GetMagicPowerBonus` does not consult the ceiling. No hub change can reach back into a spell the
  player is already carrying, which is what makes the dial safe to retune later.
- **A full Forge lands exactly on `MaxComboUpgradeLevel`.** The power a finished save can reach is
  *unchanged* — only the ramp is gated — so `RunCurveModel`'s "everything built" default reports
  what it always did, and only partial hub states move. That is precisely what the hard axis is for.
  A test fails if the authored ladder and the code ceiling ever drift apart.
- **The player is told before paying.** Forge header carries the ceiling; a capped ability says
  *"raise the Forge to go further"* instead of showing a dead button.

**Two pieces of shared machinery landed with it.** `BuildingOps.UpgradeCost` makes `GoldPerUpgrade`
the price of the *first* rung and charges a multiple for each one after (250 / 500 / 750) — flat
pricing makes a ladder stop mattering the moment one rung is affordable, and this is the curve
`PartySlots.CostForNext` already uses. `BuildingSO.LevelGrants` carries one authored line per level,
shown beside the price, with `GetLevelsWithNoGrant` failing a build on a rung that never says what
it buys — the mirror of the free-upgrade check.

**The Campfire went differently, and better** *(2026-09-17)*. The plan above was to make the
campfire's level **be** the bought party slot. Playing the idea back found that the purchase itself
was the problem: §5b had already decided *gold never buys a hero*, and buying the right to **field**
one more hero is the same trade wearing a different hat — the last surviving piece of the tavern,
with no fiction attached, which is exactly what §5 of `SPECIALIZATION.md` had been complaining about.
So the purchase was **deleted** rather than relocated: the party is four wide from the first run,
paced by the roster.

That did not flatten the width decision, because the toll was never what made it one — `XpSplit`
divides a kill across the lineup, so a solo hero levels four times as fast as one of four, and that
is paid every run rather than once at a shop. What the fire sells instead is **how the XP is
divided**: level 1 Even, level 2 **Mentor** (a named hero takes a double share), level 3 **Catch Up**
(the double share goes to whoever is furthest behind). Every mode hands out the identical total, so
the fire grants control over a fixed pool and the balance model's XP accounting is untouched — which
is what makes it a legal thing for a building level to grant.

**Two balance consequences, both stated rather than assumed.** Roughly **900 gold of sinks
disappeared** with the purchase (the Forge ladder replaced 750 of it; the Merchant and Bestiary
ladders should cover the rest — §3). And **losability now rides entirely on hero-unlock pacing**:
the standing red in `BALANCE_OPEN.md` §0 is *"sustain pool of 99 (2 heroes + potions)"*, and with a
free cap of 4 the only thing deciding whether tier 2 is survivable is how many heroes have been
rescued by then. Measured, not guessed: the regression failures after the change are **byte-identical**
to before it — still "2 hero(es)", still 158/180/140 against 99 — because the roster, not the cap,
was what limited width there. That makes the four heroes with no unlock source (§5b) a balance
blocker rather than authoring backlog, and it means the analyzer should be modelling **roster size,
not cap**, or it will assume four bodies on floor one.

**One model correction came with it.** `InvestmentFrontier` priced width as *heroes bought past the
base cap*; with nothing bought, that term is zero and every width would cost the same. It now charges
from `PartySlots.FreeWidth` (1, the solo start) rather than the cap — which also fixes a staleness,
since the old base of 2 predated §5b restoring the solo start. The *more* principled model is to
charge width as the XP the split dilutes (four heroes at X XP each is a run that earned 4X), but that
makes the cost a party total and rescales every authored budget in `BalanceRulesSO`, so it belongs to
a measured pass and not to a change that came in behind a hub screen.

#### The Merchant's ladder, and quests beside bounties *(2026-12-05)*

Owner: the Merchant is upgraded with **gold plus unique materials**, some from **one-time quests** that pay a
critical reward and show up at points in the campaign; their task matches the level they buy (harder enemies).
Two rungs now, **about eight more after the demo**, once the content is in. And bounties and quests share the
tavern's message board: the repeatable jobs are bounties, the one-time ones quests.

- **What a level buys: shelf space**, 4 → 6 → 8 pieces of gear (capacity, as this section planned; rarity weights
  untouched). Gold 300 / 600.
- **What it also costs**: the Trade Writ (Lv 2) and the Guild Charter (Lv 3), unique materials only a quest pays.
  `BuildingSO.UpgradeMaterials` is general, so any lot can ask for materials on a rung.
- **The quests**: The Bone Road (after the Sealed Archive: kill the Lich) and The Ash Caravan (after the Drowned
  March: kill the Cinder Tyrant). Pinned to the board, never rerolled, done once.
- **For the eight to come**: one quest per rung, each placed at its point in the campaign with a task one step
  harder than the last (a later boss, a revisit at a Fear level, a hard enemy in numbers). The plumbing needs
  nothing new; it is a material, a quest and a rung each.
- **Balance**: the frontier does not see the hub axis yet, so the bigger shop is not priced in. It is choice, not
  power, so it should matter little.

#### §7e — the campfire tells combos *(2026-12-05)*

Playtest 2026-10-29 (owner): the campfire's upgrades did not make sense. Its levels sold the Mentor and Catch Up
splits for 300/600 gold, but a split only moves XP between heroes, so paying for one read as a tax. Four options
were weighed: no levels at all; **free splits and levels that sell information about the party**; levels that pay
benched heroes a share of XP (bends the "never a raw stat" rule, since it adds XP); the same levels priced in
materials (still a tax). **The owner chose the second.**

- **All three splits are free from the start.** Nothing about how XP divides changed; only the gate went.
- **Level 2, "Tales by the fire"**: a hero's page lists the combos they set off with the party marching out, and
  with which abilities on each side. **Level 3, "Old campaigns"**: the same across the whole roster, benched heroes
  marked resting, so it helps choose who goes. Prices unchanged (300 / 600).
- **A combo never set off keeps its name hidden** ("???") while its abilities are shown: the fire tells what goes
  together, the fight still tells what it does (mystery over hand-holding). This also answers half of the open
  "are combos named when they first fire?" question from the first-time hints: they are named by the fight, and
  the fire is where a player can buy the hint.
- **Known abilities count, not only the carried ones**, since the loadout is picked in town too.
- **What is thin**: there are four combos (Ignite, Freeze, Conductor, Infection), and Dark, Blood and Nature
  abilities combo with nothing, so today the fire says little for a Paladin or a Ranger. It grows with the combo
  list, which is the honest place to add value rather than the fire.

**Still open, in the order they should be picked up.** *Bestiary* (show an enemy's full drop table — information
only, and it serves the material-farming loop this section wants). *Merchant* (stock 4→6→8; leave
the rarity weights alone or gold reaches power again). *Sphere Hall* (**phase 5**, not 6 — it
threads hub state through `SphereGridOps.CanActivate` and `GreedySpend`). The **Storehouse is
deliberately left flat**: `InventoryManager` has no capacity cap, inventing one to have something to
sell would be a nerf dressed as content, and it gets its rungs with crafting in phase 7.

**One thing for the balance pass, stated rather than assumed.** The 250/500 gold prices are
*authored, not measured*. They are a new gold sink competing with gear, and the frontier has not
been taught the hub axis yet, so treat them as a starting point to verify against
`InvestmentPointsPerGold` rather than as a tuned number.

#### What phase 7 landed (2026-10-29) — crafting, first pass

From the owner's playtest notes of 2026-10-29: *"The forge should be all about crafting items from
recipes found. Most recipes come from drops of enemies or completion of levels. Some recipes must be
very rare … Crafting items needs materials, but sometimes also other items"*, and *"When you craft the
forge you unlock 2 or 3 very basic recipes like a basic sword, hat and armor. The rest is found through
drops, level clear and later quests."* Decisions the owner took: a found recipe is **learned forever**,
a craft costs **materials, gold and sometimes a base item**, crafting comes **before** the Hall of
Knowledge, and the first pass is a **small starter set**.

- **A recipe is an item** (`ItemCategory.Recipe`, its fields on `ItemSO`: `CraftResult`, `CraftBase`,
  `CraftMaterials`, `CraftGold`, `KnownWithForge`). So it drops through the ordinary tables, is
  banked on a clear and forfeited on a wipe, and shows on the level-clear screen and in the Bestiary's
  drop record, all without new code. The same reasoning that made materials items.
- **Owning one is knowing it, and it is never used up.** `CraftingOps.IsKnown`. Every drop site
  skips a recipe already known (`InventoryManager.AlreadyKnown`, beside `RunFear.Withholds`), so a rare
  recipe stops taking a drop slot once found.
- **The Forge teaches three**: Simple Sword, Leather Cap, Padded Jerkin (`KnownWithForge`, never in
  a drop table; `CraftingContentTests` enforces both halves).
- **Where the others drop**: Flaming Short Sword (Cinder Imp 8%, Emberfall clear 50%), Bog Hood
  (Mirefather 35%, Bog Shaman 6%), Hexsilk Gloves (Hex Weaver 8%, Chapel of Knives clear 40%), Gilded
  Charm (Gilded Hoarder 20%), Voidforged Blade, the rare one (Lich 10%, Cinder Tyrant 5%). A floor's
  clear drops come from `LevelDefinitionSO.RecipeTable`.
- **Equip straight from the Forge** (owner, 2026-11-15): crafting a piece of gear shows **Equip** beside
  Forge, which opens the Storehouse on it (`InventoryHubUI.ShowFor`): a hero who can wear it (one with
  that slot empty first), its slot, the cursor on its row, so Enter puts it on. Back goes to the town.
- **A base item** is taken from the bags first (the least grown copy), else from a hero, who then
  wears the result in the same slot.
- **Crafted gear is `CraftOnly`**: never in the Merchant's stock or a cache. Its stats sit beside shop
  gear of the same item level, not above it. **The balance model leaves it out**
  (`GearLoadout.Equipment`), because its gear axis is gold buying from the Merchant and it does not
  price materials. Folding crafting into the frontier is open work for the balance pass.
- **Combo upgrades stay at the Forge as they were**; the owner wants to rethink them later.

**The Hall of Knowledge, the same day.** The Bestiary lot and screen were renamed (the code keeps
`HubService.Bestiary` and the `bestiary` key) and gained a **Recipes** tab: every recipe in its tree
under the item it is made from (`RecipeTreeOps`), and a recipe not yet found shown as a selectable
"???" row in its true place. The owner chose that over hiding unfound recipes *"because later, we
can add a hint on that record to guide the player"*.

**Crafting is the main gold sink (owner, 2026-11-01).** The second half of the campaign paid far more
gold than anything could take: 3,237 unspent at the end of a full bot game, against 1,160 to make all
14 recipes. So 14 more, none in the shop: Mire-Hide Coat and Reedbound Boots (Drowned March), Slag
Cleaver, Cinderglass Pendant and Emberplate Hauberk (Ashen Deep), Choir Vestment and Drowned Censer
(Drowned Chapel), Gilded Crown and Hoarder's Grip (Hollow Vault), Sanguine Edge, Warden's Greathelm and
Knife-Saint's Gloves (Blood Stair), Oozebound Waders and Sump Lantern (Seeping Cistern). All come off
floor clears (`LevelDefinitionSO.RecipeTable`, 30-50%), cost 250-600 gold, 6,000 in all, and sit at
item level 5-7, past the shop's top level of 4, each with a reaction. Late recipes priced for early
gold went up: Voidforged Blade 450, Flaming Short Sword 200, Hexsilk Gloves 200, Bog Hood 120.
**The town says one line** once a found recipe is in the bags, until the Forge is opened with one
(`HubManager.RecipeNudge`, `RecipeNudgeDone`). It does not say where recipes come from: that stays the
Hall's hint to come. The texts are agent drafts, not reviewed.

**That hint, ✅ built 2026-11-14:** Hall level 2 (200 gold) makes an unfound recipe's row say where it
turns up: enemy drops, floor clears, room events and quest rewards, never naming an enemy not yet met or
a level not yet reached (`Enemies/RecipeHintOps`, the Hub guide). The texts are agent drafts. *(The
original note:* that hint (where a rare recipe drops), unlocked by **upgrading the
Hall**, which is a level granting *information*, so it fits the phase-6 rule.*)* And **quests** become a
third recipe source.

#### What phase 1 actually landed (2026-09-05) — and the two things it settled

**The two taps, and why they are separate.** Enemies drop **what they are made of**
(`EnemySO.LootTable`); a floor's caches yield **what the place is made of**
(`LevelDefinitionSO.MaterialTable`, via `RoomKindRewards.TreasureMaterials`). That split was not in
the outline and is the most useful thing here: it is what makes a material gate on *where the player
has been* rather than on how long they ground, which is the property machinery piece 4b wants and
the one XP can never express. Materials are excluded from the cache's single **item** slot
(`PickTreasureItem`) — a material is common by design, so leaving them in that one-winner walk meant
the first shuffled material almost always took the slot and a cache stopped producing gear.

**Ten materials.** Five from places — Rotted Timber, Cut Stone, Mire Reed, Slag Coal, Gilded Leaf —
and five from creatures — Scrap Iron, Ember Iron, Mire Hide, Hex Silk, Void Shard. Every boss
guarantees its run's signature material plus Void Shard, which is deliberately the only material
that is *only* ever a boss drop. **Exception since 2026-10-06:** a boss that sits on a *repeatable*
run must not guarantee Void Shard, or that run becomes an infinite tap. The Gilded Hoarder (The
Warrens) no longer drops it, and the Hollow Vault's floor guarantees the shard instead
(`GuaranteedMaterials`); see `REVISITS.md`. No icons yet; the rows render with an empty icon box, which is the
placeholder-art bargain phase 3 already assumed.

**Measured yield** (`MaterialYieldModel`, expected units per campaign at the modelled traversal):

| | total | from kills | from caches |
|---|---|---|---|
| Scrap Iron | 31.7 | 30.5 | 1.2 |
| Gilded Leaf | 17.5 | 16.5 | 1.0 |
| Ember Iron | 12.3 | 11.8 | 0.5 |
| Cut Stone | 9.0 | 5.1 | 3.9 |
| Void Shard | 8.5 | 8.5 | 0.0 |
| Hex Silk | 8.1 | 8.1 | 0.0 |
| Mire Hide | 6.5 | 6.5 | 0.0 |
| Slag Coal | 4.2 | 0.0 | 4.2 |
| Mire Reed | 3.8 | 0.0 | 3.8 |
| Rotted Timber | 3.1 | 0.0 | 3.1 |

**Read that table before pricing anything in phase 2.** Two shapes in it are load-bearing. Scrap
Iron is an order of magnitude more plentiful than Rotted Timber because it hangs off the Floating Eye
and the Dragon, the two enemies in nearly every room — so it is the right currency for a *cheap,
frequent* cost and the wrong one for a gate. And the three cache-only materials are thin for a
reason that is **an authoring gap, not a tuning choice**: six of the fourteen level templates have
`TreasureRooms: 0`, so their `MaterialTable` never rolls. The analyzer now reports each one as an
Economy finding. Raising `TreasureRooms` is the fix, but it is *also* a difficulty lever — a promoted
room comes off the combat count — so it belongs to a balance pass, not to this one.

**A material's odds are authored, not derived.** An entry with `Chance: 0` falls back on
`LootRoller`'s rarity + run-depth math, which suppresses an over-level item — the right rule for
gear and the wrong one for a material that is meant to be found at exactly the depth it is authored
for. `MaterialContentTests` fails if a material drop leaves `Chance` at 0.

Touch points (anticipated): `Assets/Scripts/MainMenu/MainMenuManager.cs` + `Assets/UI/MainMenu/MainMenu.uxml`,
a new `Assets/Scripts/Hub/`, `Assets/Scripts/Progression/MetaProgressSaveData.cs`,
`Assets/Scripts/Items/` (`ItemCategory`, `LootRoller`, `InventoryManager`),
`Assets/Scripts/Enemies/EnemySO.cs`, `Assets/Scripts/Heroes/SphereGridSO.cs` + `SphereGridOps.cs`,
`Assets/Scripts/Heroes/PartySlots.cs`, `Assets/Scripts/Balance/InvestmentFrontier.cs`,
`RunCurveModel.cs`, `BalanceRulesSO.cs`, `docs/BALANCING.md`.

### 3. Sharpen hub sinks

- **More Gold sinks:** permanent **hero training** (base-stat bumps), run **prep/consumables**, and a
  death **safety net** (revive / loot-insurance token).
- **Merchant follow-ups:** auto-restock on run completion; gate rarer stock behind meta-progress.

> **Superseded in framing by §7.** The eventual home for every sink here is a **building** that has
> to be placed and upgraded before it sells anything. Build sinks now, but prefer ones a building
> *level* can later scale (stock rarity, hero tier, upgrade cap) over one-shot purchases.

### 3c. Essence is the revisit currency *(opened and built 2026-10-06)*

**What it was.** A flat 5 Essence on every floor clear, spent only at the Ability Forge to raise one
ability or combo by a level (+2 power). The owner was unsure what it did, which was the finding: a
currency the designer cannot place has no identity to a player either. It was a second XP that paid
per floor rather than per kill.

**Decided (owner, 2026-10-06), and built the same day:**

- **Only revisits pay Essence.** A first clear pays none. A revisit pays
  `MetaProgressManager.EssencePerRevisitLevel` (**12**) per floor, times its reward multiplier
  (Fear level 0 is +25%, each Fear level +10%). A Fear level 0 Drowned March revisit pays about 75.
  The level-clear window shows no Essence row when there is none.
- **It buys Essence-priced sphere-grid nodes.** `SphereGridNode.EssenceCost`, priced at **0 XP**
  (`SphereGridCostCurveTests` enforces it). The first kind is the **awakening**
  (`SphereNodeKind.MagicAwaken`): it names a known ability (`GrantedMagicKey`) and an awakened
  `MagicSO` (`AwakenedMagicKey`) that replaces it in the hero's known list, in the same position and
  at the same charges (`SphereGridOps.KnownMagicForNodes` / `AwakeningsForNodes`). The awakened
  ability is its own asset with **more flair** (owner): the base's effects plus another one, or a
  wider target. Buying one rewrites the base key to the awakened one in `MagicLoadout.json` and in a
  run underway (`AwakeningSaves`), so the slot keeps its place and its spent charges.
- **Combo upgrades stay at the Forge.** A combo belongs to no single hero.
- **The Forge's per-ability upgrades are retired** (owner). The Abilities tab is a read-only
  collection; abilities grow on their hero's grid.
- **Not chosen:** Essence ranks on nodes already bought (a general deepening). Essence buys specific
  things.

**The balance model never buys an Essence node.** It spends XP and has no Essence, so
`SphereGridOps.GreedySpend` and `CheapestFrontierCost` skip them, as the tutorial's guided spend does.
`ProgressionMap` counts an awakening as the source of its awakened ability (with the Essence price on
`MagicSource.EssenceCost`). `BalanceAnalyzer.EvaluateEconomy` was deleted: both of its checks priced
ability upgrades per floor clear.

**First content: the Warrior** (first-draft numbers):

| node | awakens | into | adds | price |
|---|---|---|---|---|
| `warrior-a-awaken` (off Bulwark) | Bulwark | **Unbroken Line** | +2 regeneration a turn to every ally, 3 turns | 100 Essence |
| `warrior-b-awaken` (off War Cry) | War Cry | **Rallying Roar** | +2 Agility to every ally, 3 turns | 150 Essence |

**Still to do:**

- **Awakenings for the other seven heroes**, one or two per grid, at the branch tips. Read the hero's
  vision first.
- **Price them against supply.** `RevisitModel` should report how many revisits an awakening costs at
  each Fear level, and the prices should follow from that rather than from a guess.
- **Other Essence node kinds**, if awakenings prove too narrow (an awakened summon, say).
- **The Essence guide** (`REVISITS.md`, "Still to do").
- **An awakening looks like any other node** (glyph ✧) and sits at a branch tip, often off screen when
  the grid opens. Give it its own look if players miss it.

### 3d. Bounties — a reason to go back *(opened 2026-10-06)*

A hub building (or a Bestiary / Merchant ladder level) that posts **rotating contracts on cleared
runs**: *"clear Rotwater Deep at Fear level 2 with the Rogue fielded"*, *"kill three Bog Shamans in the
Drowned March"*, *"clear the Ashen Deep without a refuge"*. Each pays a **named** reward, usually a
specific material, so the player chooses where to revisit by what they need. It gives revisits a
direction beyond "the run that pays best".

- Fits phase 6's rule: the building grants **access** (contracts), and a level can grant more slots
  or rarer contracts. Contracts never grant raw stats.
- A natural home for **hero-specific** conditions ("bring the Cultist"), which pulls benched and late
  heroes into play without paying anyone for sitting out.
- **Depends on `REVISITS.md`**: there is nothing to contract until cleared runs are repeatable, and the
  condition vocabulary should be shared with revisit Fear level, not built twice.
- Open: how contracts rotate (per run cleared? per hub visit?), whether an unfinished one can be
  abandoned, and whether a contract may ask for something the balance model cannot see (a hero ban).
