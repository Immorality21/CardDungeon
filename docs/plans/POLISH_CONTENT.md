# Polish, information and content

Everything not on a live thread: battle and room polish, the information the player never gets, and the content-volume gap.

> **Reads with:** [NEXT_STEPS.md](../NEXT_STEPS.md) (the index, and the **do-not-relitigate** list — check it before reopening anything here) · [Specialization](SPECIALIZATION.md) · [Combat Depth](COMBAT_DEPTH.md) · [Hub](HUB.md) · [Balance Open](BALANCE_OPEN.md) · [Polish Content](POLISH_CONTENT.md)

---

### 1. Battle polish — remaining follow-ups

Tiers 1–4 shipped (audio + music bed + volume options; turn indicator, projectiles;
crits, resistance popups, boss telegraphs, combo flourish; victory/defeat framing, zoom-punch,
per-level backdrops). The procedural "breathing" idle (`CombatIdleMotion`) was **removed 2026-09-27**
in favour of per-unit sprite idles, and the stage gained FF ranks and large bosses
(`EnemyFormation`, `EnemySO.CombatScale`). What is left:

- **The art pass** moved to **§21** (2026-09-28), which now holds every outdated sprite together
  with the menu backdrops.

- ~~**Battle layout**~~ *Built 2026-11-01 (owner's FFIV and FFVI references)*: a menu band over the bottom 27%
  (command menu and pickers left, the party one line per hero right), ten new 416x176 backgrounds at the
  heroes' pixel density, wall behind and floor in front, units placed by their feet with ground shadows,
  ranks leaning toward the horizon. Combat guide, `PIXEL_ART.md` §8f. Open: normal enemies are 1 unit
  tall to a hero's 1.5, which reads smaller now that they share a floor (`EnemySO.CombatScale`).

- **A dedicated heal/buff flourish.** Heals still just show green rising text.
- **Element-tinted damage numbers** per `DamageType`, and richer per-element cast visuals. Pair with
  the colourblind check in §19.
- **A bigger on-screen combo banner** beyond the floating name.
- **True desaturate on defeat** needs post-processing.
- ~~**Real per-biome background art**~~ *Done 2026-09-28*: one PixelLab battle background per run
  (`Assets/Sprites/Backgrounds/combat_<biome>.png` — marsh, warrens, vault, ashen, blood) set on every
  level's `CombatBackground`; The Threshold keeps the original hall (`Resources/CombatBackgrounds/battle`).
  Each floor also got a biome-tinted `MapBackdrop` (`Resources/DungeonBackdrops/<biome>.png`, recoloured
  from the seamless bedrock tile rather than generated - generated tiles came back framed).
- **Per-boss music.** A boss theme is game-wide; per-boss would want a field on `RunLevelEntry`
  beside `BossAdds`.
- **Dedicated combat SFX.** The current clips are repurposed interface foley.
- **All motion is procedural.** No Animator anywhere — lunge/flash/shake/floating text via
  `CombatFeedback` + `EffectPresenter`. Sprites are otherwise frozen: **no hit reaction on the
  receiving unit and no death animation.**
- **Hub screens toggle instantly.** Every view swap in `MainMenuManager` is a `display` flip; the
  theme stylesheet already drives the whole game's look from one file, so transitions belong there.

Touch points: `Assets/Scripts/Combat/CombatFeedback.cs`, `Assets/Scripts/Cards/EffectPresenter.cs`,
`Assets/Scripts/Rooms/CombatManager.cs`, `Assets/Scripts/Combat/UI/UnitHealthBar.cs`,
`Assets/Scripts/Combat/CombatStage.cs`, `Assets/Scripts/Audio/`, `Assets/UI/Theme/CardDungeon.uss`.

### 2. Room variety — the branching half has not shipped

> **Moved on 2026-10-30 to [DUNGEON_ROOMS.md](DUNGEON_ROOMS.md)**, which takes the owner's art,
> movement and room-shape asks with it: branching routes are its phase 7, Elite and Shrine kinds and
> visible markers phase 3. The notes below stay as background.

`RoomKind` (Combat / Connector / Treasure / Rest) and stat-driven room events both shipped. Members
exist only when they *do* something — an enum entry no code acts on is the dead content this project
keeps finding. Open:

- **Path/branch choice at generation** (`RoomManager`) so the player picks *which* rooms to enter,
  trading safety for reward. Untouched — **this is the half that makes a level a route rather than a
  sweep**, and it is the largest open item in §2. It also depends on §14's map: a fork the player
  cannot see is not a choice.
- **Elite, Merchant and Shrine kinds.** Elite wants a danger multiplier and a loot table to justify
  it; Merchant wants an in-run shop screen (the hub Merchant is not reusable as-is); a Shrine is a
  refuge with a cost, which `HealthCost` now makes authorable.
- **Marker art.** Both markers are the exit-room sprite under a tint (gold / teal).
- **No per-room kind or event in a manual layout.** `ManualRoomEntry` has neither field, so a
  hand-authored level takes the level's quotas at random like a generated one.
- **The refuge is nearly single-instance content.** Only Upper Halls is long enough to earn one under
  the shipped rule, so `RoomKind.Rest` is reachable on one floor of one run.
- **An event behind a fight is never a decision *before* the fight** — the main bar replaces the
  Fight bar, so a room's event only appears once the room is won. Worth a look if events should ever
  be a way to *avoid* a fight.
- **Nothing stops the same event appearing twice in one level** since the per-level budget was
  dropped for per-event odds. Uncommon at current numbers, but no longer impossible.
- **Only `MustyTome` and `TreasuryHoard` have outcome weight modifiers authored.** The rest are 0 —
  a balancing pass, not a code change.

Touch points: `Assets/Scripts/Rooms/RoomManager.cs` (branch choice), `Assets/Scripts/Rooms/RoomSO.cs`,
`Assets/Scripts/Rooms/UI/RoomActionUI.cs`, `Assets/Scripts/Items/LootRoller.cs`.

### 6. Stats — one open note

The six-stat model, `StatCatalog`, generic `StatBlock` and spell scaling all shipped. One structural
note remains:

- **`BuffType` is a second per-stat list.** Adding a stat is one `StatType` member plus one
  `StatCatalog` row — *except* that a stat which should be buffable also needs a `BuffType` member,
  because `BuffHandlerRegistry` generates handlers from it and silently skips a stat with no match.
  `BuffHandlerRegistry.StatsWithNoBuffType()` reports the gap and a test asserts it is empty.
  **Collapsing `BuffType` into `Kind + StatType` would remove the exception** and rewrites every
  magic and combo asset, so it stays a separate change. §9 adds several non-stat `BuffType` members,
  which makes this collapse *more* attractive, not less — read §9 before attempting it.

### 8. Migrate to the new Input System — *nice to have*

> **Status: considered and deferred (2026-09-01).** Nothing is broken by staying on legacy input, so
> this earns its place only if gamepad support or rebindable controls become a goal (see §19, which
> argues its value is understated).

**Where the project is.** Entirely on the legacy Input Manager, uniformly. Both scenes carry
identical EventSystem GameObjects with `StandaloneInputModule`, `com.unity.inputsystem` is absent
from `Packages/manifest.json`, `ProjectSettings.asset` has `activeInputHandler: 0`, and no script
references `UnityEngine.InputSystem`.

**What it would take.** Four steps: add the package; set Active Input Handling (needs an editor
restart); swap both scenes to `InputSystemUIInputModule`; rewrite five call sites —
`MainCamera.cs:185-198` (WASD pan) and `MenuManager.cs:35` (Escape).

**The one trap.** `Door.cs:76` uses `OnMouseDown()`, and Unity only sends `OnMouseXXX` under the
legacy backend — switching to *New only* silently kills mouse navigation through dungeon doors, with
no error. Either set Active Input Handling to **Both**, or convert `Door` to a `Physics2D.Raycast`.
Prefer the conversion: the doors are the only world-space mouse input in the game, and "Both" leaves
a hidden dependency on a backend nobody thinks is in use.

**What is *not* at risk.** The keyboard cursor. UI Toolkit's key path does not go through the input
module at all — `PanelEventHandler.Update()` reads keys off the IMGUI queue via `Event.PopEvent`,
gated only on `isCurrentFocusedPanel`, which is exactly what `PanelKeyboard.Claim()` arranges. So
`PanelKeyboard`, `KeyboardNavigator` and every screen built on them survive a module swap untouched.

Touch points: `Packages/manifest.json`, `ProjectSettings/ProjectSettings.asset`, both scenes'
EventSystem, `Assets/Scripts/ImmoralityGaming/Fundamentals/MainCamera.cs`,
`Assets/Scripts/ImmoralityGaming/Menu/MenuManager.cs`, `Assets/Scripts/Rooms/Door.cs`.

---

## Information the player never gets *(added 2026-09-03)*

### 14. The dungeon map, the party bar, and the pause menu

Three separate gaps, grouped because a pause overlay is the natural home for the first two.

> **Section 14 is complete. 14b and 14c shipped 2026-09-06; 14a shipped 2026-09-08.**
>
> - **14a:** the floor map, `map-window` in `RoomAction.uxml`, opened with **M** while walking or
>   from the pause overlay's **Map** button. Pure rules in `DungeonMapOps` (+ `DungeonMapTests`),
>   painting in `Rooms/UI/DungeonMapView.cs`. It did **not** reuse `SphereGridView` — see the note
>   at the end of this section for why, and the Rooms guide for the rules.
> - **Fast travel** (user request, same day): clicking an explored room — or arrows + Enter — puts
>   the party there instantly. It deletes the walk back through rooms already dealt with and buys
>   nothing a walk could not: **travel is off entirely while live enemies hold the party's room**
>   (that would be a free Flee) and **no route passes through** an enemy-held room, though one is a
>   legal destination. The arrival runs the ordinary door-walk steps through the route's last door,
>   so the entry door, `PreviousRoom` and the Flee route all end up as if walked.
>
> - **14b:** the party window is up while exploring, rebuilt per room (`ShowPartyStatusOutOfCombat`)
>   and kept alive through the end of a fight instead of torn down. It was the cheapest item in this
>   document and it read exactly as advertised.
> - **14c:** `pause-window` in `RoomAction.uxml`, opened with Escape from the three states the room
>   panel owns the keyboard in. Carries the audio dials — the hub's own `AudioOptionsUI`, reused by
>   element name rather than reimplemented — and a two-press **Leave the Dungeon**.
> - **What quitting mid-run means** *(user decision, 2026-09-06)*. The **run** is left standing —
>   the campaign map offers it as continuable — but the **floor restarts**: every enemy stands back
>   up and the party begins at the entrance, having forfeited the floor's un-banked XP, kill-gold and
>   loot. **The party is what does not reset**: health, charges, afflictions and spent potions all
>   restore, so a hero who went down stays down and a wounded party walks back in wounded. Leaving
>   can never buy back a death or a heal, which is what keeps it "I want to stop playing" rather than
>   a tactic; it is still not a cheaper death (dying deletes the run save) because it buys nothing.
> - **The hole that rule opens, and how it is closed.** A floor that resets puts the *refuge* back,
>   and a refuge plus carried-over health is an unbounded heal loop: heal, quit, heal again. So a
>   restart deliberately keeps everything the floor already paid out — a looted cache stays looted, a
>   spent refuge stays spent, a resolved event stays resolved. The statable rule is **the restart
>   puts the enemies back; it does not put back anything the floor already gave you.** That kills the
>   heal loop and the event re-roll in one. Re-killing respawned enemies is not an XP farm either,
>   because un-banked XP dies with the quit and banking it requires clearing the floor.
> - `HandleQuitToHub` also has to discard pending gold, which is a plain field on a
>   `DontDestroyOnLoad` singleton and would otherwise be banked by the next run's first clear.
> - **Still open here:** §19's motion-reduction toggle has an obvious home now, and the overlay
>   cannot be opened during an enemy's turn (nothing waits for input there).

**14a. ~~There is no dungeon map.~~ ✅ Shipped 2026-09-08.** The three questions it existed to answer
— *where is the exit*, *have I searched everything*, *is this branch a dead end* — are now on screen:
the exit as a `▼` once its room has been entered, the second as a frontier count ("2 ways not yet
taken") that reaches zero, and the third as the shape of the floor drawn to scale. **§2's branch
choice is unblocked** — a fork the player cannot see is not a fork — and the run's *shape* is legible,
which is what makes a 17-room beeline (§0g) read as a decision rather than a corridor.

**The knowledge model was already in the scene and was reused rather than re-derived.** `Room.Reveal`
sets `IsExplored`, and `Room.Hide` keeps a door renderer lit when the room on the *other* side has
been explored; `DungeonMapOps` mirrors both, so the map is exactly as informed as standing in the
room and no more. The reveal is one step deep, content is reported for explored rooms only, and the
status line never names the floor's total room count.

**It did not reuse `SphereGridView`, and this section's claim that "a dungeon map is genuinely the
same widget" turned out to be wrong** — worth recording, because it was stated confidently. A sphere
grid places an *authored* graph in its own coordinate space, which is why it needs pan/zoom to walk;
a dungeon already has real 2D coordinates and every room is a rectangle at a grid position. So the
map fits the room rects to the panel and the floor's shape becomes the information, with no pan/zoom
at all — a map you have to pan is a map you cannot read at a glance. What *was* reused is the idiom:
Painter2D on an authored host element, added into the UXML the same way the hub hosts the grid.

**14b. ~~Party health is invisible while exploring.~~ ✅ Shipped 2026-09-06.** `party-status` in `RoomAction.uxml` is shown by
`ShowCombat` and hidden by `HideAll`, so the panel exists and is deliberately combat-only. But since
the charge/health rework made health a **level-scoped** resource, the whole time the player is
walking the floor — deciding whether to take a fight, spend the refuge, or drink a potion — they
cannot see how hurt anyone is. **This is the single decision the game most wants informed, and it is
made blind.** Small fix, disproportionate payoff; it is the cheapest item in this document.

**14c. ~~There is no in-dungeon pause menu.~~ ✅ Shipped 2026-09-06.** Volume can only be changed in the hub, and there is no
quit-to-hub mid-run. A pause overlay is the home for both, plus 14a and 14b, plus §19's
motion-reduction toggle.

Touch points: `Assets/UI/Rooms/RoomAction.uxml`, `Assets/Scripts/Rooms/UI/RoomActionUI.cs`,
`Assets/Scripts/Rooms/RoomManager.cs` / `RoomNode.cs`, `Assets/Scripts/Heroes/UI/SphereGridView.cs`
(reused as the map renderer), `Assets/Scripts/Audio/AudioOptions.cs`,
`Assets/Scripts/ImmoralityGaming/Menu/`.

### 15. Run summary and statistics

> **First version shipped 2026-10-07.** `RunHistory.json` (`Progression/RunHistory.cs` +
> `RunHistoryRecorder`), written entirely from `GameEvents`: one record per attempt, from a run's
> first floor to a wipe or a clear (leaving the dungeon is a *retreat*, not an end), the last 30 kept.
> What happened (kills, fights, rooms, retreats) counts at once; what was kept (XP, gold, Essence,
> items) waits for its floor to be banked. Shown on the **death screen** (fell on floor N of M, fell to
> whom, this run's kills/fights), the **run-complete panel** (totals) and the **story map** (per run:
> attempts, clears, falls, deepest floor, the last attempt). `RunHistoryTests`. Not done: a hub
> **Records** screen listing every attempt, per-hero numbers, and the analyzer reading it as telemetry
> (`SaveAudit`).

`MetaProgressSaveData` records Gold, Essence, upgrades, the Bestiary and completed runs — **nothing
about how a run went.** The death screen says *"Your Party Has Fallen..."* and stops.

§3b's entire design bets on death being **tuition**, but the game teaches nothing at the moment of
death. A summary that says *floor 3 of 4, killed by Mirefather, 47 enemies felled, you never drew
Ward, you have 340 gold and 4 unspent XP* is what converts a wipe into a hub decision — which is the
loop the whole balance thread is built around.

It is also **free telemetry**. §0g's frontier numbers are all model predictions with no measured
counterpart; a per-run record of *floors reached at what party width and what spent XP* is exactly
the observation that would validate or falsify them. `SaveAudit` already reads live saves for the
analyzer, so the consumer exists.

Scope suggestion: a `RunHistorySaveData` (a bounded list — last N runs) written on death and on
completion, surfaced as (a) an expanded death/victory screen and (b) a hub **Records** view. Keep it
out of `MetaProgressSaveData`, which is already doing several jobs.

Touch points: `Assets/Scripts/Progression/` (new save type + manager hook),
`Assets/Scripts/Dungeon/DungeonManager.cs` (`HandlePartyDeath`, `OnDungeonCleared`),
`Assets/Scripts/Rooms/UI/RoomActionUI.cs` (death/victory windows),
`Assets/Scripts/MainMenu/MainMenuManager.cs`, `Assets/Scripts/Balance/SaveAudit.cs`.

### 16. A compendium — explain the systems

Seven stats, five damage types, resistances, fourteen magic tags, combos, charges, upgrade levels —
and **no player-facing place that explains any of it.** `StatCatalog` already holds a `Description`
per stat and nothing displays it. Nobody is told that Luck drives crit, that Spirit scales healing
and protection, or that resistance applies *before* defense.

The Bestiary proved the pattern (a hub collection screen fed by a pure presenter), so this is mostly
authoring plus a screen. **Systems only, not heroes** *(2026-10-03)*: a hero's player-facing text is
the one-line `HeroSO.Blurb`, and a longer hero description was considered and dropped — do not add one
for this screen. Consider folding it into the Bestiary as a second tab rather than an
eleventh home button — home is already at 88% height with room for about one more button.

Touch points: `Assets/Scripts/UnitStats/StatCatalog.cs` (descriptions exist, unused),
`Assets/Scripts/Enemies/UI/BestiaryUI.cs` (pattern + plausible host),
`Assets/UI/MainMenu/MainMenu.uxml`, `Assets/Scripts/Cards/MagicTag.cs`,
`Assets/Scripts/Combat/DamageType.cs`.

### 16a. Where each monster is found *(playtest 4 finding 13, 2026-11-10: backlog)*

The Hall of Knowledge's Monsters page should say **where an enemy lives**: the levels (runs) and
floors it has been met on, or can be met on. The outside tester wanted it most for the tavern's kill
quests ("5 Skeletons": where are they?). Keep it earned: list only places the party has seen it
(a met-on record per bestiary entry, or the cleared runs whose spawn tables, boss slots and room events
hold it), never a floor not yet reached. Touch points: `BestiaryEntry` (a list of run/level keys met
on), `CombatManager.RecordEnemySeen`, `BestiaryPresenter`, `Enemies/UI/BestiaryUI`, and `TavernUI`,
which could name the place beside a quest's target.

### 16b. A party / status screen *(playtest 4 finding 44, 2026-11-10: backlog)*

One screen showing each hero's stats, gear, abilities, summons and Ultras together, FF's Status
menu. Today that is spread over the Storehouse (stats and gear), the grid (what was bought) and the
campfire (who marches). The tester asked for it outright. Open: whether it is a hub screen, a pause-menu
page in the dungeon (where the party's state matters most: health, charges, afflictions), or both on
one view-controller. Reuse `HeroStatCalculator`, `ItemPresenter` and `AbilityDescriber` so the numbers
match the other screens.

### 20. A tutorial — guide the player through the first hour *(added 2026-09-05)*

> **The first loop shipped 2026-09-29** — New Game goes straight into floor 1, and home again the
> town is locked to the Hall of Progression, then its Build button, then one grid node, then the
> road. What is built, the learnings and the remaining todos (skip/replay, the fork warning, the
> later XP nudge, the in-dungeon half) are in **`docs/TUTORIAL.md`**. Read that first; the open
> questions below are answered there where they have been.

**From the outside playtest (2026-10-30, owner):** lock going back to town until the run is completed,
and split the tutorial into separate runs instead. Going home mid-run invites abuse, confusion (a
run's spent charges showed in town) and bugs. ✅ **Built 2026-10-30**: the Threshold is three runs
(Ruined Passage, Upper Halls, The Threshold), each ending at the hub, so the steps that send the
player home (spend on the sphere grid, equip a weapon) fall between runs; mid-run there is no way to
town at all (see `docs/TUTORIAL.md`).

**The game teaches nothing.** A new player lands in a town with two buildings standing, two plots
waiting and a road, and is told none of it: not that the road is how you leave, not that the
foundations are things you build, not that the timber they will come home with is what builds the
first one. §16's compendium is *reference* — a place to look things up. This is different: a
**directed first hour** that points at the next thing to do.

The hub is what makes this newly tractable, and newly necessary. Its whole purpose is pacing —
one system arriving at a time (`docs/plans/HUB.md` §7) — and a staged reveal that nobody explains
is just a game with things missing from it.

> **Playtest 2026-09-28 confirmed it** (the first fresh-save playtest's finding 5, folded in here): a
> brand-new save lands in the hub with nothing saying what to do, and the only way forward — **The
> Story** — is a small box on the far right edge. The first beat of the tutorial has to be pointing at
> it.

**The opening beat is already built and priced for this**: clearing *Ruined Passage* guarantees
1 Rotted Timber (`LevelDefinitionSO.GuaranteedMaterials`), and the Sphere Hall costs exactly that.
So the first loop the tutorial can point at is closed and cannot fail: *take the road → clear the
floor → come home → build the Sphere Hall → spend the XP you banked*. That guarantee exists
**because** a tutorial needs a promise it can make; see the note under it in the Dungeon guide.

Open questions, roughly in the order they bite:

- **What shape is it?** Contextual prompts on the screen you are on ("this plot can be built —
  you have the timber") are cheaper and less intrusive than a scripted takeover, and fit a hub
  that already knows every lot's state through `BuildingOps.StateOf`. A modal sequence is easier to
  author and easier to resent.
- **Where does progress live?** It is meta, survives death, and reads like `CompletedRunKeys` — so
  `MetaProgressSaveData` with a list of completed steps, and pure rules beside `BuildingOps`.
  **Do not make it a per-run flag**: the first hour spans several runs and a wipe.
- **Can it be skipped, and can it be replayed?** Both, ideally, and the second is what makes it
  testable by hand.
- **What is the step list?** The hub's own unlock order is the spine — campfire and storehouse are
  already yours, the road is the way out, the Sphere Hall is the first thing you build, the Forge
  is behind the tutorial run. Authoring the steps is most of the work; the machinery is small.
- **A step must warn about the fork after The Threshold** *(requested 2026-09-28)*. Clearing the
  tutorial opens several runs on the campaign map at once, and they are **not** all meant to be
  cleared in that order. At least one of them (the Blood Stair, a hand-drawn gauntlet with the
  Warlock as its captive) is borderline impossible for a fresh party, on purpose: it shows early on
  that there are big challenges ahead, and that a strong enough combination of heroes can already
  get surprisingly far. The step goes on the campaign map the first time it offers a choice. It
  should say roughly *"You can choose your own path now — but beware: some roads are far beyond
  you yet. Turning back is no shame."* and it must not read as a bug report ("this run is
  broken-hard").

- **A step must send the player to spend their XP** *(requested 2026-09-28)*. XP is earned from the
  first fight but cannot be spent until the Sphere Hall stands, and nothing says so
  (the 2026-09-28 playtest's finding 10, the rest of which was dropped). After a **fixed number of
  cleared levels** the tutorial tells the player to upgrade their hero and then **walks them through
  it by the hand**: to the Sphere Hall, onto the hero's grid, to the first node they can afford, and
  through buying it. This one is a guided sequence, not a hint, because it is the game's core
  progression and the first time the player meets the grid.
- **Leave the rest a mystery** *(owner's call, 2026-09-28)*. The tutorial covers the few things the
  player cannot progress without — the way out, the XP spend, the fork warning — and deliberately
  **not** everything. Where a material drops, what a building will turn into, what lies down an
  unexplored road: those are for the player to find out. When a new step is proposed, ask whether the
  player is *stuck* without it or merely *uninformed*; only the first earns a step.

**It should be authored content, not code.** A `TutorialStepSO` list — trigger, target, one line of
text — read by a pure `TutorialOps`, is the same shape as `CampaignSO`/`CampaignOps` and
`HubSO`/`BuildingOps`, and it is what keeps the steps re-orderable without a recompile.

Touch points: a new `Assets/Scripts/Tutorial/`, `Assets/Scripts/Progression/MetaProgressSaveData.cs`,
`Assets/Scripts/Hub/HubManager.cs` (the screen most steps point at), `Assets/UI/Hub/Hub.uxml`,
`Assets/Scripts/Dungeon/LevelDefinitionSO.cs` (`GuaranteedMaterials` — the promises a step can make).

---

## Content and production *(added 2026-09-03)*

### 17. Content volume is the biggest single gap

The content-to-systems ratio is the scan's headline finding. Current catalog:

| | count | note |
|---|---|---|
| Magic | 15 + 4 combos | across a 5-run campaign |
| Heroes | 4 | differing only in stats and grid (§13) |
| Enemies | 11 + 2 filler | 8 non-boss enemies sit in a 4× danger band |
| Items | 18 | one `SlotType` (`Hands`) only just filled |
| **Room events** | **6** | **one per stat — they repeat inside a single run** |
| Room templates | 18 | |

**Room events are the worst of these.** They are the main flavour beat and the only non-combat
decision in a floor, and a 4-floor run at ~2 event rooms per floor will show the player most of the
catalog twice. `RoomEventSO` is fully data-driven and the authoring surface is mature (spawn odds,
stat gates, checks, weighted outcomes, level afflictions) — this is pure content work with no code
behind it.

The Elements & Unlocks analyzer tab already flags *unreachable* content; the counterpart finding —
**thin** content — has no check. Worth adding target counts per tier to `BalanceRulesSO` so the tool
reports it, rather than adding content ad hoc.

Also thin and worth naming: **no run declares its own room-event pool**, so every biome draws on the
same six.

### 17a. Music leitmotifs *(playtest 4 finding 66, 2026-11-10: backlog)*

Themes for **bosses, heroes and places**, reused across the score so a melody links them: a boss's
motif under its floor's exploration loop before it is met, a hero's theme when they join and in their
Ultra, a place's motif returning on a revisit. Today the bed is six licensed loops by track kind
(`Assets/Scripts/Audio/CLAUDE.md`, *State of the content*), so this needs commissioned or generated
music and finer `MusicTrack` keys (per boss, per biome) than Hub/Exploration/Combat/BossCombat. Content
work, **after the demo** (owner, 2026-11-13).

**How to source it (looked into 2026-11-13):** PixelLab's MCP makes music (`create_music`,
`make_music_loop` for loop points), and `create_music`'s `restyle_song_id` replays a song's melody in a new
style, which is a leitmotif workflow: one theme per boss or hero, restyled per mood. It needs **PixelLab
Tier 2** ($24/month, +$12 over the current Tier 1; also adds sound effects and 3,000 more generations a
month); the try was refused on Tier 1, nothing charged. Output is MP3: convert to OGG for
`Assets/Audio/Music/`. Alternative: Suno Pro (about $10/month, commercial rights; its free tier is
non-commercial, fine for trying motifs). No free option is safe for a sold game.

### 22. Localization follow-ups *(added 2026-10-30, done 2026-11-01)*

Done 2026-11-01: damage types (`DamageTypeNames`), buffs and statuses (`BuffNames`) and traits
(`UnitTraitOps.DisplayName`) have one named source each, and grid nodes name what they teach. Plurals and
articles moved into the table (`enemy.<key>.plural`, `summon.<key>.plural`, `summon.<key>.indefinite`), and
a run record holds enemy save keys, so it reads in the current language. `StatusLine` no longer edits a
handler's text. `LocFollowUpTests`. Left, and small: the describer still trims a popup's "!" (`TrimEnd`), and
the Texts window's Unused filter cannot see keys built entirely at runtime, so name keys in full or end a
stem with a dot.

### 21. Art pass — menu backdrops and every outdated sprite *(added 2026-09-28)*

One pass, because it is one budget (PixelLab generations) and one style to keep consistent.

~~**Menu backdrops**~~ *Done 2026-09-28*: the title screen, the level-entry screen and the story map
now sit on PixelLab paintings (`Assets/UI/Backdrops/`), set as `.cd-bg--title` / `--level-entry` /
`--story-map` on the `bg` element — the title in `MainMenu.uxml`, the other two by
`HubManager.RefreshBackdrop` off which view is up.

**Sprites** *(moved here from §1)*. New PixelLab sprites with 3-frame idles so far: Paladin, Rogue;
Abyssal Warden, Cinder Tyrant, Dark Jailor, Drakeling (was Dragon), Cinder Imp, Bog Shaman, Slag
Hound; plus the summons (Bloodfang Boar, Cairn Golem) and the room markers (campfire, open chest).
Still to do:

- ~~**Five enemies have no idle frames and stand completely still**~~ *Done 2026-09-29*: Gilded
  Hoarder, Mirefather, Gilded Mote, Hex Weaver and Stone Sentinel were **redrawn** in the PixelLab
  style (they were the old flat hand-drawn art, so animating them as they were would have kept them
  off-style) and each has a 3-frame idle at 4 fps. Every enemy in the game now animates.
- ~~**Mirefather and Gilded Hoarder render at 1 unit**~~ *Done 2026-09-29*: both are 64 px at
  **38 PPU + `CombatScale` 1.8**, measured at 3.03 units in combat — the Warden's size, twice a hero.
- ~~**Five heroes kept the original flat style**~~ *Done 2026-09-29*: Warrior (#8 of 12), Cultist
  (#1 of 6), Cleric (#3 of 3, cream-and-gold hood, mace and holy light), Ranger (#2 of 3, open face
  and a readable longbow) and Tinkerer (#1 of 3, goggles, ponytail, wrench and gadget) were redone
  in the PixelLab style, matched to the Rogue: **big heads**, muted palette. All seven heroes are now
  one style. Every generated idle past the first frame changed the face on the four latest, so their
  loops are rest / 1 px breath / one safe frame (the recipe and why in `docs/PIXEL_ART.md` §3, §5).
- ~~**Item icons are placeholders in bulk**~~ *Done 2026-09-28*: all 30 items have their own PixelLab
  icon (the ten materials had shared one log, the potions a spell icon). Recipe in
  `docs/PIXEL_ART.md` §3; `ItemPresenterTests` guards against a shared icon creeping back.
- ~~**The Dark Jailor is 64 px although it is not a boss**~~ *Done 2026-09-29*: redrawn at 32 px /
  32 PPU with a new idle (same file GUIDs and slice IDs). Its palette moved from violet to black
  plate with molten orange cracks, which suits its Fire attack — say if you want the violet back.
- ~~**The hub town was still the September placeholders**~~ *Done 2026-09-30* (owner: "the visuals
  for the hub buildings are not in line with the rest of the game"): the six buildings, the unbuilt
  plot, the backdrop and a new signpost for the road are PixelLab art in the 3/4 view, drawn at an
  exact 3× (`docs/PIXEL_ART.md` §8c). Not animated yet — the forge fire, the orb and the campfire
  are the obvious candidates for a 3-frame loop.
- PixelLab can also animate attacks and hits (`animate_image` with an action), which would answer
  §1's "no hit reaction, no death animation" without an Animator.

Workflow, sizes and the three-frame loop: `docs/PIXEL_ART.md`. **Budget:** the PixelLab account was on
its free trial with **3 generations left** after 2026-09-28; a pass this size needs the daily allowance
or a subscription (that doc's §8 has the free fallback).

**Also parked here, not art:** the window/exe name. Project Settings `productName` is still
"Untitled Roguelike dungeon" while the title reads *Immoral Dungeon*. The name is not final, and
`productName` also decides `persistentDataPath` — changing it moves the save folder, so it needs a
migration that carries `savedata/` across. Do it once, when the name is settled.

### 18. Item and consumable depth

**18a. Gear is a flat stat stick.** `ItemSO` is `Bonuses` (Raw or Percentage) + `Resistances`. No set
bonuses, no on-hit procs, and — most importantly — **no trade-off items.**

Now that §5p/§5q made gear a real balance axis (the frontier's third), *"+6 Strength, −3 Agility"* is
the cheapest possible way to turn gear from a checklist into a choice: it needs no new field at all,
just a negative `ItemBonus`, and it immediately interacts with the CTB turn order. Verify the
frontier's `GearLoadout` greedy spend handles negative bonuses sensibly before authoring any — a
greedy ranker that sums weighted stats will handle it correctly, but it has never been given one.

Set bonuses and procs are larger and want their own decision. *(Procs have their hook point since
2026-10-07: an item's `TriggeredEffect` reactions - see `plans/EVENTS.md`. Authoring one is content
now, not engineering.)*

**18a-sets. Set bonuses — deferred (owner, 2026-10-07: not sure they make sense; first asked for
2026-09-28).** If they come, "while N of the set are worn" is a condition on a trigger source or a
milestone-like rule on the item, not a system of its own (`plans/EVENTS.md` §3). The first set exists, but
only as authored items. **Shadowweave** is four Rare, ItemLevel-4 pieces:

| piece | slot | grants |
|---|---|---|
| Shadowweave Cloak | Chest | *(the original piece)* |
| Shadowweave Hood | Head | +4 AGI, +1 LCK, +12 HP, Shadow 15% |
| Shadowweave Gloves | Hands | +3 AGI, +2 LCK, +8 HP, Shadow 10% |
| Shadowweave Treads | Legs | +4 AGI, +10 HP, Shadow 10% |

They share one look: black cloth with magenta trim, all four icons from PixelLab. The original
"cloak" sprite was really a hooded cowl, so it moved to the Hood, and the Cloak got a new draped
mantle with a gem clasp (2026-09-28). Each description
ends "One of four Shadowweave pieces." **Nothing in code knows they belong together yet.**

To make the set real:
- **Model.** Add a `SetKey` to `ItemSO`, or better a `ItemSetSO`. The `ItemSetSO` would list its
  pieces plus bonus tiers such as 2-piece and 4-piece, each tier a `StatBlock` and/or resistances.
- **Rules.** A pure `ItemSetOps.ActiveBonuses(equipped)` folded into the hero's derived stats. Keep
  it where `HeroSnapshotUnit` and the frontier's `GearLoadout` can both see it, so the "if equipped"
  preview and the balance analyzer stay honest.
- **Inventory UI.** The Storehouse detail pane gets a "Set: 2/4" block listing the tiers, lit when
  active. The equip preview must include a tier gained or lost by the swap.
- **Balance.** A tier bonus is a gear-axis multiplier. Measure it through the investment frontier
  (`BALANCING.md`) before picking numbers, and consider trimming the pieces' own stats to pay for it.
- **Procs** (see above) are the natural 4-piece reward once the hook point exists.

**18b. Consumables.** `CureStatus` shipped with §9; **`Revive` shipped 2026-12-06** (the Revive Potion: a
belt type known from the Merchant's first upgrade, 25% max health, works in a fight on that fight's fallen
and while walking on anyone down; a revive spell outside combat waits on magic outside combat).
`RestoreToFull` is still missing and pairs with §3's death safety-net sink.

> **Healing was repaired 2026-09-17** — see `docs/BALANCING.md` §5v. The potion was not weak, it was
> **never correct to use**: 5 HP flat against an average ordinary hit of 8.9, spent as a *whole
> combat action*, so drinking one lost the party health on net. `ItemSO` gained `ConsumablePercent`
> so a heal scales with the bar it is poured into, the belt potion is now 2 + 30% (10 HP on the
> measured 26 HP bar) and a **Greater Healing Potion** (3 + 45%) was authored above it. The analyzer
> gained the missing **floor** check — it guarded only `MaxSingleHealFraction`, so it read a useless
> potion as healthy restraint.
>
> **Two follow-ups this leaves.** A full-restore **Elixir** conflicts with `MaxSingleHealFraction` by
> design (its texture is scarcity, which the rule does not model), so the better third rung is
> probably **party-wide healing** — modest per hero, clearly worth a turn at four bodies, never near
> the single-hero ceiling. That needs a new `ConsumableEffectType` plus targeting. And the
> availability half below is now the *binding* constraint on how often potions get used: the basic
> one is free and auto-topped every dungeon, but the Greater tier is loot-only until the Merchant
> can sell consumables.

**The bigger gap is that consumables cannot be bought at all.** `MerchantUI.GenerateStock` filters
`i.Category == ItemCategory.Equipment`, so every consumable in the game reaches the player only
through a loot roll or a room event. That makes the potion belt and the new Antidote Salve pure luck
rather than preparation — and preparation is exactly what §3 wants more Gold sinks for. A consumables
tab on the Merchant is a small change with a direct line to the retry economy (§3b): restocking before
a re-attempt is the most natural gold sink the game could have.

Touch points: `Assets/Scripts/Items/ItemSO.cs` / `ItemBonus.cs` / `ConsumableEffectType.cs`,
`Assets/Scripts/Items/LootRoller.cs`, `Assets/Scripts/Balance/GearLoadout.cs`,
`Assets/Scripts/Rooms/CombatManager.cs` (consumable use path).

> **Decided 2026-11-01 (owner): the belt is free and restocks when a run starts from town.** The point is
> that players use their potions and want more potion upgrades, so it never becomes a stock to buy. Drinkable
> while walking too (`PotionWindow`). What follows is the question as it was opened.

**18c. The potion belt — overhaul or re-evaluate** *(opened 2026-09-28, owner's call)*. The belt is
a free top-up: `DungeonManager.SpawnFreshDungeon` calls `InventoryManager.TopUpConsumableToCap` to
fill the basic potion to the cap `PartyResourceManager` holds (which the Merchant raises). It is
awkward in three ways, and the owner wants it looked at as a whole rather than patched:

- **The refill is invisible and unsaved.** It runs while inventory saves are deferred, so it lives in
  memory until the level is cleared. The level-clear summary had to special-case it
  (`DungeonManager._levelStartGrants`), or every floor listed its own refill as potions *found*.
- **It probably does not survive leaving the floor.** Only a *fresh* spawn tops up; a resumed or
  restarted floor does not, and `HandleQuitToHub` reloads the inventory from disk — which never held
  the refill. **Unverified**: confirm before designing around it.
- **Free, topped-up and auto-sized sits awkwardly beside everything else**: the Greater tier is
  loot-only, the Merchant sells no consumables (above), and §5h already retracted belt *size* as an
  attrition lever. Options range from "the belt is a real stock you restock at the Merchant" (a gold
  sink, §3/§3b) to "a fixed per-run allowance, saved like charges".

Decide what the belt *is* before touching the numbers.

- **What the outside tester could not tell** (playtest 4 findings 50 and 51, folded here by the owner
  2026-11-13): nothing says what the belt is, nothing shows that potions can be swapped between slots
  (it works), and nothing says the belt is the **whole party's**; only the Merchant greying out every hero
  hints at it. (The "Empty" slot that did nothing is fixed: since 2026-11-11 any belt slot
  opens a potion picker.)

- **First step, 2026-11-27 (owner): the belt is packed on the way in.** It left the campfire for the
  level-entry screen, under the party, so it is chosen every run at the moment it matters
  (`Hub/PotionBeltPanel`, the Hub guide). What the belt *is* is still the open question above. Explaining the belt belongs in this revisit, once the belt's design is decided.

**18d. Gear restrictions — who may wear what** *(opened 2026-10-29, owner)*. Today any hero can equip
any item: `SlotType` is the only gate, so the Mage can wear Steel Plate and swing a Tower Shield. The
owner wants gear to belong to heroes: plate is not for a mage, and a mage wears cloth and carries wands.

**Model (proposal).**
- **An equipment type on every item.** It is a new enum, finer than `SlotType`: armour by weight
  (`Cloth`, `Leather`, `Mail`, `Plate`), weapons by kind (`Sword`, `Axe`, `Mace`, `Dagger`, `Bow`,
  `Staff`, `Wand`, `Tome`, `Gadget`, ...) and off-hands (`Shield`, `Focus`). `SlotType` still says
  *where* an item goes; the type says *who* may use it. The default is **`None`, which anyone may
  wear**, so untagged items and jewellery (`Necklace`, charms) stay universal and nothing breaks
  before the content is tagged.
- **Eligibilities on the hero.** `HeroSO` gets a list of the equipment types the hero may use, for
  example Mage = Cloth + Wand + Staff + Tome + Focus, Warrior = everything up to Plate + Sword/Axe/Mace
  + Shield. Use a list or a `[Flags]` enum, not a per-class table, so another source can add an
  entry later.
- **One pure rule.** Add `GearRules.CanEquip(hero, item)` in `Items/`. Every path that equips an item
  asks it: the Storehouse, the swap preview, the Sandbox setup, the Merchant's "who can use this"
  hint and the balance model's `GearLoadout`. No caller checks the type on its own.

**Things to decide (owner).**
1. **Hard lock or penalty?** Either ineligible gear cannot be equipped at all, or it can be worn at a
   cost (−Agility, a spell-failure chance). A hard lock is simpler and clearer.
2. **Can the grid grant an eligibility?** A "Heavy Armour Training" node on the Paladin's or
   Warrior's grid would make eligibility a specialisation choice (§4c). It also fits the
   `SphereNodeKind` pattern. If yes, the list on `HeroSO` is the *base* and `Hero` computes the
   effective set.
3. **How fine?** Four armour weights plus about ten weapon kinds, or a coarser Light/Medium/Heavy plus
   Melee/Ranged/Arcane? Finer types say more about each hero but take more authoring work.
4. **Existing saves.** An already-equipped item that becomes ineligible either goes back to the
   Storehouse when the save loads, or stays on until it is swapped. Unequipping is the honest choice.
   Log it once so a playtester is not surprised.

**What it touches.**
- **Balance, most of all.** `GearLoadout`'s greedy spend currently gives every hero the best item
  per slot. With restrictions, a hero has a smaller pool, so the gear axis of the investment frontier
  shrinks for some heroes (casters lose the high-HP armour). Re-run the frontier and
  `BalanceRegressionTests` after tagging (`BALANCING.md`). Expect the casters to need their own good
  cloth and wand pieces.
- **Loot and the Merchant.** If drops and stock ignore the party, a solo Mage keeps finding plate.
  Either weight `LootRoller` and `MerchantUI.GenerateStock` toward the types the current party can
  use, or accept the dead drops and make sure they sell for something.
- **UI.** The Storehouse greys out an ineligible row for the selected hero and says why, in one line
  ("Plate: Warrior, Paladin"). The item card lists its type.
- **Content.** Tag the existing items (Steel Plate, Tower Shield, Oak Staff, the Shadowweave
  set, ...) and fill each hero's list from their vision. Check the Hero Workbook's gear tab first,
  because it already pairs gear with heroes.

Touch points: `Items/SlotType.cs` (sibling enum), `Items/ItemSO.cs`, `Heroes/HeroSO.cs` / `Hero.cs`,
`Items/InventoryManager.cs` + `InventoryOperations`, `Items/UI/InventoryHubUI.cs`,
`Items/ItemPresenter.cs`, `Hub/MerchantUI.cs`, `Items/LootRoller.cs`, `Balance/GearLoadout.cs`,
`Sandbox/SandboxSession.cs`.

### 19. Shipping surface

Small individually; collectively this is what stands between the project and a build someone else can
play.

- **No quit and no credits.** No `Application.Quit` call anywhere and no quit button in
  `MainMenu.uxml`. A Windows standalone build can currently only be closed with Alt+F4.
- **No graphics or accessibility options.** Options is audio-only. Notably the game now has camera
  shake, zoom-punch and hit-stop with **no way to turn them off** — that is an accessibility need,
  not a preference. Pair the motion-reduction toggle with §1's element-tinted damage numbers, which
  want a colourblind check at the same time. Resolution/fullscreen and text size belong here too.
- **No save management.** One save, no slots, no reset-progress, no NG+. Starting over means
  hand-deleting `savedata/`. `FileHandler` writes to a fixed directory, so slots would be a path
  prefix.
- **Gamepad is closer than §8 implies.** `DirectionalNav` + `KeyboardNavigator` already make every
  screen cursor-navigable by design — that is the hard part, and it is done. §8 prices the migration
  as "nice to have"; for gamepad specifically the remaining work is mostly a mapping job on top of
  architecture that already exists, so **§8's value is understated.**
- **No CI.** The EditMode suite is ~813 tests and runs headlessly in about a second
  (`ExecutionSettings.runSynchronously`, `docs/GAMEPLAY_VALIDATION.md` gotcha 12). A pre-commit hook
  or CI step is nearly free and would have caught the 46-failure rot described in the ledger before
  it reached 46.
- **Localization.** All strings are hardcoded in C# and UXML. Not urgent — but the cost grows
  linearly with §17, so it is a *decide now, do later* note: if strings are ever going to move to a
  table, the cheapest moment is before the content pass, not after.

---
