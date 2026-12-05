# Hero & Stats System (`Assets.Scripts.Heroes`)

- **ScriptableObjects are the source of truth** for all hero configuration (base stats, the sphere grid).
- **Adding a stat is one `StatType` member plus one `StatCatalog` row.** `StatType` is the single source of truth for *which* stats exist; `StatCatalog` is the single source for everything *about* one — short and display names, recruit-price weight, power-score weight, authoring default, and the canonical iteration order (`StatCatalog.Types`). `StatBlock` is sparse (absent reads 0) so nothing needs back-filling, `ICombatUnit.GetEffectiveStat(StatType)` is the only accessor, and the inspector drawer, analyzer tables, recruit pricing and gear maths are all generated from the catalog. There is no longer a per-stat field on `Stats`, `HeroSO`, `EnemySO`, `LevelConfiguration`, `SimUnit` or the balance model — that used to be eight parallel lists, which is exactly why the caster stats shipped with no level gains.
- **Forgetting the catalog row fails a test *and* logs on load — it does not throw.** A missing row makes a stat **disappear** rather than crash: every loop iterates `StatCatalog.Types`, which is built from the rows, so an uncatalogued stat is invisible to recruit pricing, the power score, the drawer, the tavern/hub stat lines and every analyzer column while still being storable, selectable in dropdowns and summed into gear bonuses. That is the original bug one level up, so it is reported twice: `StatCatalogTests` fails, and `StatCatalogValidator` (`[InitializeOnLoadMethod]`) logs an error naming the stat the moment the code compiles. Before the catalog these were separate hand-kept lists that each failed differently and silently: `ShopPricing` enumerated four stats, so the Acolyte's 26 points of Intelligence and Spirit were free; a stat missing from an analyzer header rendered as `-`; a stat missing from the authoring defaults made a fresh `EnemySO` spawn with 0 HP.
- **One exception to "one member plus one row": `BuffType`.** A stat that should be buffable also needs a `BuffType` member of the same name — `BuffHandlerRegistry` generates the handler from it and *silently skips* a stat without one, so no buff, debuff or Haste-style effect could ever target it. `BuffHandlerRegistry.StatsWithNoBuffType()` reports the gap and `StatCatalogTests` asserts it is empty for every non-pool stat, so it fails a test rather than shipping. Collapsing `BuffType` into `Kind + StatType` would remove the exception; it rewrites every magic and combo asset, so it is deliberately a separate change.
- **`Attack` and `Defense` were renamed to `Strength` and `Endurance`** (2026-08-21) so the six attributes read as a set. `StatType` and `BuffType` members were renamed too (`SpellScalingStat` has since been deleted outright — `SpellEffect.ScalingStat` is a plain `StatType`) — both are serialized **by ordinal**, so the order must never change but the identifiers were free to. Asset YAML keys carry field names, so the hero/enemy `.asset` files were rekeyed in the same pass; miss that and Unity silently resets the values to 0. `HeroAction.Attack`, `EnemyActionType.Attack` and `RoomActionUI.HeroCommand.Attack` are **actions, not stats** — they kept their names.
- **The basic Attack command scales off a per-hero attribute.** `HeroSO.AttackStat` (a `StatType`, default `Strength`) names it, and `ICombatUnit.GetEffectiveAttackPower()` resolves it — so attack power is *derived*, not a stat. Authored: Warrior and Tank Strength, **Scout Agility** (9 AGI over 8 STR), **Acolyte Intelligence** (10 INT over 4 STR). Enemies always use Strength. The resolution rule lives in exactly one place — **`HeroSO.ResolvedAttackStat`** — which `Hero.AttackStat`, `PartyBaseline.AttackPowerFor` and `SaveAudit` all read, so the game and the balance model cannot drift. It folds away the nonsense cases (unset, or a stat that is a *pool* rather than an output) via `StatCatalog.CanScalePower`, not a hand-written check for `MaxHealth`; without that, a second pool stat would let a hero swing off their own resource bar. Note a Strength-*scaled spell* still reads raw Strength, not attack power, so a hero who swings off Agility gets no free spell damage.
- **A ranged hero shoots their basic Attack** *(owner, 2026-11-09)*. `HeroSO.RangedAttack` swaps the lunge in `CombatManager.ExecuteAttack` for a projectile (`ShootAnimation`): `AttackProjectile` (empty = the glowing bolt spells use), `AttackProjectileArtAngle` (which way the art points) and `AttackProjectileColor`. Presentation only; the damage, the simulator and the balance model are unchanged. The Mage (bolt) and the Ranger (Aimed Shot's arrow, 45°) have it.
- **Stats are generic.** `Stats` holds a `StatBlock` (`Attributes`) plus **`Health`**, which is the one value that is deliberately not a stat: every other value is a standing property that gear/buffs/levels modify, while current health is a consumable resource combat spends. `MaxHealth` *is* a stat (gear and levels raise it) and is surfaced as a property because it is read alongside `Health` constantly. **Intelligence** scales arcane spell power, **Spirit** scales restorative and protective spell power **and is the defence against magic** (Endurance defends only against physical since 2026-10-03), **Luck** raises crit (`CombatManager.CritChanceFor`), **dodges physical hits** (`DefenseRules.DodgeChanceFor`) and drives room-event stat checks. All three fold gear exactly like the others, through the single `ICombatUnit.GetEffectiveStat(StatType)` accessor — there are no per-stat getters. What each stat actually *scales* is per-effect authoring, not a rule: see the Cards guide for the current table (Spirit drives Heal; Shield Up is authored on Strength).
- **HeroSO** defines: `Key`, `Label`, `Blurb` (the only player-facing text about a hero — a longer description was considered and dropped 2026-10-03), `Vision`, `RecruitCost`, `Sprite`, `BaseStats` (a `StatBlock`), `AttackStat`, and `SphereGrid` (a `SphereGridSO` — the hero's progression graph). `LevelConfiguration`/`LevelProgression` are gone.
- **`HeroSO.Vision` (`HeroVision`) is what the hero is *meant* to be** *(2026-10-03)* — fantasy, role and scaling stat, signature mechanic, Ultra style plus a list of Ultras (the hero's gauge special attacks — several per hero, not tied to a branch; COMBAT_DEPTH §13, not built), one `BranchVision` per grid branch (what it becomes, the intended kit, the summon), overlaps with other heroes, open questions. Developer-facing, never read by the game. Edit it in **`Tools ▸ Hero Vision`** (`HeroVisionWindow`), which also shows each branch's intent beside what the grid grants today (abilities with scaling stat and XP to reach, summons, stat/resist totals). Branches are matched by the letter in the node keys (`hero-a-3` → `a`); a summon node without one inherits the branch of the nearest lettered node on its path. **Read a hero's vision before authoring their grid, abilities or summons.** Branches have no name field on purpose — specializations are not named.
- **Progression is the sphere grid, not levels.** `SphereGridSO` holds `Nodes` (`SphereGridNode`: stable string `Key` — save data, write-once — `Kind` Stat/Resistance/MagicSlot/**MagicKnown**, per-node `XpCost`, an optional `MaterialCosts`, an `UnlockedByDefault` flag, a `Gains` StatBlock or resistance/slot payload, authored 2D `Position` for the UI, and undirected `Neighbors` key lists) plus a `StartNodeKey`. **All rules live in `SphereGridOps`** (pure, static, scene-free): reachability is start-node ∥ adjacent-to-**active**, `TryActivate` is the validate→spend→append core, `SanitizeActivated` drops unknown keys but keeps unreachable-but-paid nodes, `GreedySpend` is the deterministic budget spend the balance model runs on (cheapest frontier first, ties by node index; with a `baseSlots` argument — every balance caller and the sandbox pass `EquippedMagicState.DefaultSlotCount` — it is **player-like** since 2026-10-22: an ability with no slot to carry it, a second Ultra or a second summon is bought only as a gate, priced as itself plus the cheapest useful node behind it, so the model commits to one branch instead of buying every branch's opener), and `PathTo(grid, key)` returns the shortest walk from the start to a node (tooling — the sandbox's "unlock this branch"; it ignores prices), `StarterBank` (55% of the roster's average lifetime XP) seeds every new recruit — tavern (`HeroRoster.TryAddOwned`), rescue (`Party.AddHero`) and the balance model all call the same function. Covered by `SphereGridOpsTests`.
- **"Active" is not "saved": `SphereGridOps.ActiveNodes(grid, saved)` is what every rule reads.** It
  is the saved keys plus every `UnlockedByDefault` node, deduped. Going through one function is what
  makes a default unlock grant its payload, open its neighbours and refuse to be bought a second time
  without any of those three being remembered separately — and it is why marking an existing node
  default needs **no save migration**: nothing about it is ever written down. `TotalGridCost` is the
  one place that deliberately excludes them, because a node nobody is charged for is not part of what
  the grid costs.
- **`UnlockedByDefault` is how a hero arrives holding something.** **Every hero starts on their first
  ability** *(2026-10-03)*: each grid's signature `MagicKnown` node (`warrior-slash`, `<hero>-sig`) is
  its **`StartNodeKey`**, at the bottom of the spine, free and default — so a brand-new hero can cast on
  their first turn rather than after their first spend. It used to sit third on the spine
  (start → trunk-1 → signature), and being default made it active with the node below it unbought: the
  grid read as if a node had been skipped. Starting *on* the default removes the gap; the old
  `<hero>-start` stat node took the signature's slot (depth 2, priced 30), keys unchanged, so saves
  carry over. The grid shows a magic start as ✦ inside the start ring rather than ★. Three rules:
  **price it 0** (`SphereGridCostCurveTests` fails otherwise, and a non-zero price only misreports
  what the grid costs); it **opens its neighbours**, so the trunk behind it is on the frontier from
  the start; and a `MagicKnown` default has to be marked discovered somewhere other than the buy
  path — `HeroRoster.MarkDefaultUnlocksDiscovered`, called on hub load, or the Forge will refuse to
  upgrade the one spell every hero owns. Arming the other five heroes is one checkbox each.
- **Every hero starts with two abilities; the Mage starts with three** *(owner, 2026-11-01)*. The second
  is a free `MagicKnown` leaf beside the root (`<hero>-*-basic`, the Rogue's `rogue-steal`). The node
  it left on its branch keeps its key and is now an **upgrade of that ability** at the same price
  (`warrior-b-3`, `paladin-c-3`, `cleric-c-3`, `ranger-b-3`, `tinkerer-a-3`, `warlock-b-3`,
  `cultist-b-3`). **The third slot is `<hero>-trunk-slot`, a leaf beside the root**: 20 XP on the depth
  curve, free and default for the Mage. It does nothing until a third ability is learned, 160 XP away.
  Fourth and higher slots are the branches' `MagicSlot` nodes. `tinkerer-trunk-3` and `warlock-trunk-3`
  are stat nodes that took the slot's old place, since the Tinkerer's branches and the Demon Army hung
  off it. `HeroPassKitTests` pins all of this.
- **The late heroes arrive with their trunk built** *(owner, playtest 2026-11-04)*. The Ranger (Drowned
  March), Rogue (Seeping Cistern) and Tinkerer join when the rest of the party already has hundreds of
  XP in its grids, and joining with only the root made them dead weight that punished fielding them. Their
  trunk spine (`trunk-1`, `start`, the third trunk stat node) and `trunk-slot` are `UnlockedByDefault` at
  0 XP: 115 XP of nodes, so they stand at the branch fork with three slots and the `StarterBank` goes
  into a branch. Free nodes must be priced 0 (`SphereGridCostCurveTests`).
- **A node's frontier grows only out of what the hero holds.** Until 2026-09-05 adjacency to the
  *start node* granted reachability whether or not the start had been bought — so a new hero's
  **second** node was purchasable while the first still read as unbought, and the entry node could be
  skipped outright. The start node is still always reachable (a fresh hero needs somewhere to begin);
  nothing else is until a neighbour is active.
- **`MaterialCosts` is a second price a player cannot grind past at the hub.** XP is banked from
  kills and materials only drop in a run, which is what makes materials the right lock for the far
  end of a branch — `warrior-b-cry` (War Cry) is the first one: 350 XP **and** 2 Ember Iron + 1 Void
  Shard. It lives outside `SphereGridOps.CanActivate` on purpose, because the balance model spends
  grids with no inventory to spend from; `HeroRoster.TryActivateNode` checks both prices before
  moving either and puts the XP back if the material spend fails, since the two live in different
  save files. `SphereGridCostCurveTests` fails on a half-authored price line, which would otherwise
  fail *open* and make the node free.
- **Node kinds added 2026-10-04:** `SummonSize` / `SummonPromote` (a squad summon's troop count and
  promotions, `SummonGrant.SizeBonus` / `Promotions`) and **`Ultra`** (teaches `GrantedUltraKey`,
  read by `SphereGridOps.UltrasForNodes` → `Hero.KnownUltras`). An Ultra's transform rides on
  `Hero.FormMaxHealthPercent` / `FormAttackDamageType` (primitives, since Cards depends on Heroes),
  set and cleared by `CombatManager`.
- **Essence nodes and awakenings** *(2026-10-06, `docs/plans/HUB.md` §3c)*. `SphereGridNode.EssenceCost`
  prices a node in Essence, the revisit currency, at **0 XP**. Like materials it lives outside
  `SphereGridOps.CanActivate`: `HeroRoster.TryActivateNode` checks and spends it (and refunds it on a
  failed later spend), `HeroRoster.CanPayNonXpCost` is the screen's and the hub badge's "can pay the
  rest" predicate, and `GreedySpend` / `CheapestFrontierCost` / the tutorial skip Essence nodes, because
  the model has no Essence and a 0 XP node would otherwise be free. The first Essence kind is
  **`MagicAwaken`**: `GrantedMagicKey` (a known ability) becomes `AwakenedMagicKey` (its own `MagicSO`,
  with more flair) in `KnownMagicForNodes`, same position and charges. Buying one rewrites the key in
  `MagicLoadout.json` and in a run's saved slots (`Dungeon/AwakeningSaves`), so the slot keeps its place.
  The awakened ability must be in the `MagicCatalog` prefab, and counts as "on a grid" for the coverage
  checks. The Warrior has two (`warrior-a-awaken`, `warrior-b-awaken`).
- **`MagicUpgrade` - abilities are built around on the grid** *(owner, 2026-10-09)*. A node names an
  ability (`GrantedMagicKey`), an `UpgradeType` and an `UpgradeAmount`: **Power** (+base power on its
  Damage and Heal), **CritChance** (+percentage points, and it can crit at all), **Duration** (+turns on
  every timed Buff/Debuff), **ApplyChance** (+points on its debuffs, capped at 100) or **Charges** (+per
  run). `SphereGridOps.AbilityUpgradesForNodes` sums every bought node per ability into an
  **`AbilityGrant`** and lists it under the ability's **awakening** too, so awakening never takes an
  upgrade away; charges are folded straight into `KnownMagicForNodes`, so every reader of the run
  allowance gets them for free. Everything else is **folded in at the cast** by `EffectResolver`
  (`UpgradesOf` / `ApplyUpgrades` / `CritChanceWith`) into *copies* of the effects - the `MagicSO` is
  shared by every hero and enemy and is never changed. Worked out from the activated nodes each time
  (`Hero.UpgradesFor`, `IAbilityUpgrades`; the hub's `HeroSnapshotUnit` and the model's `SimUnit` answer
  it too), like everything a grid grants. Glyph ▲, kind label "Ability upgrade", title
  "<ability>: +2 power". Priced on the depth curve like any XP node; the balance model buys them.
  **Showcase: the Ranger** - Aimed Shot +2 power and +15% crit (off the signature), Poison Dart +1 turn
  and +15% to land, Volley +15% crit (`ranger-a-volley-crit`) and +1 charge, Hush +15% to land. Other
  heroes' upgrade spurs go through the Hero Workbook.
- **Charge nodes cost Echo Stones** *(owner, 2026-12-05, playtest 2026-11-28 finding 10)*. Every grid has a
  `<ability-node>-charge` spur (`MagicUpgrade`, Charges +1) off most abilities: the root, the second free
  ability, each branch's first ability and the deeper ones (about seven a hero; the Warlock's seven and the
  Ranger's `ranger-a-volley-charge` were there first). Besides XP on the depth curve, each costs **Echo Stones**
  (`MaterialCosts`), a material only tavern quests pay: by the spur's depth 1-3 → 1, 4-6 → 2, 7-9 → 3,
  10-11 → 4, 12+ → 5. Charges are the run's scarce allowance, so the stone keeps them a slow, chosen spend.
  **A new charge node gets an Echo Stone price on the same scale.** No grid sells a summon a second use
  (summons stay once per level). The balance model buys these nodes for their XP alone (materials live outside
  `CanActivate`), so it overstates how many charges a real party holds.
- **`MagicKnown` nodes are the *only* source of magic in the game** *(since 2026-09-04, when Draw was removed — see `docs/plans/SPECIALIZATION.md` §9b)*. A node teaches `GrantedMagicKey` permanently, at `GrantedCharges` per run.

  **Learning is not carrying.** A `MagicKnown` node used to bring its own slot, because under Draw the two were the same thing. Now the grid only grows what a hero *knows*, while slots stay scarce (`EquippedMagicState.DefaultSlotCount`, **2**, plus one per `MagicSlot` node), and the gap between the two is the whole reason a kit is a decision. `SphereGridOps.SlotBonusForNodes` therefore counts **MagicSlot only**; the choice of which known spells fill the slots is made on the hub Inventory screen's **Abilities** tab and resolved by `MagicLoadoutOps.Resolve`.

  Three details that matter. The magic is named by **key, not reference**, because Heroes does not depend on Cards (the dependency runs the other way, and saves reference magic by key too) — resolution happens in `EquippedMagicState.SeedFromLoadout` where the catalog lives. `KnownMagicForNodes` walks the **grid**, not the save, so a hero's known list reads the same however they clicked, which is what makes the loadout auto-fill deterministic. And `GrantedCharges` is the real power dial, not `XpCost`: it is the whole run's allowance of that spell, restored only by resting in a refuge.

  **Learning one asks where it goes** (owner, 2026-11-02): buying a `MagicKnown` node on the hub grid pins the kit the hero carried before as their chosen loadout, then `SphereGridUI.OfferToCarry` offers Equip it / Replace <ability> / Not now (on screen "equip", owner 2026-11-21; the code still says carry) (`MagicLoadoutOps.CarryLearned`). Without the pin, a hero who never chose a kit auto-filled in grid order, and Smite silently pushed the Paladin's heal out. No prompt mid-run or on the tutorial's guided node (a free slot is filled there).

  Every hero's grid authors a cheap **signature** node near the start plus spells further out on each branch. All seven signatures are free and the grid's start node (see `UnlockedByDefault` above), so every hero arrives able to cast. `ElementalContentTests` fails if a grid has no `MagicKnown` node, if a node names a magic that does not exist, **or if any magic in the catalog is on no grid at all** — with no Draw there is no second route, so an unplaced spell is uncastable by anyone.

## The roster is eight, and every grid is authored

**Warrior, Paladin, Cleric, Ranger, Warlock, Tinkerer, Rogue, Cultist** *(2026-09-05; the old Cultist was renamed the Warlock 2026-10-04 — `Key`, asset, grid and node keys `warlock-*` — and the new eldritch-horror **Cultist** joined the roster 2026-10-05, rescued in The Hollow Vault)*. The **Mage** (elemental caster) joined on 2026-10-07: on the `PartyRoster` and rescued on **The Ash Stacks**, the first floor of The Sealed Archive (the first run after the tutorial), as his vision has it. His kit was built on 2026-10-10 (grid, Focus/MultiCast, three summons, see the table); `Sandbox/MageKit.asset` tests it. The Tank, the Acolyte
and the Scout are gone — the Tank was a *destination* mistaken for a hero, and the Cleric and Ranger
are new heroes rather than the Acolyte and Scout renamed. Nothing is seeder-generated any more.

| hero | attack stat | branches (payload only — never named in data) |
|---|---|---|
| Warrior | Strength | health/END + ShieldUp→Bulwark→Ward (+**Take Cover** Ultra, `warrior-a-cover`) · STR/AGI/LCK + Sunder→Cleave→WarCry (+**Flurry** Ultra, `warrior-b-flurry`). Signature: **Momentum** (`HeroSO.Momentum`, Combat guide) |
| Paladin | Strength | **Holy Strike** (root, since 2026-10-26: a Strength-scaled Holy melee hit; Holy Touch was the free start until then) · **Divine Protection** + Ward · **Smite**→Consecrate (since 2026-10-30 he shares nothing with the Warrior: Divine Protection replaced Shield Up, Smite replaced Sunder) · **Holy Touch**→Renew (Holy Touch replaced the self-only Heal on the healer branch, playtest 3 finding 6) — **three**, per §4c. Ultras (2026-10-10): **Divine Intervention** (early on A), **Judgement Day** (B), **Lay on Hands** (C). Awakenings: DivineProtection→**Aegis** (Divine Protection on the whole party), Renew→**Renewal**, Consecrate→**Hallowed Ground**→**Heavenly Fire** (a chain: owning both resolves to the last, `SphereGridOps.AwakeningsForNodes`) |
| Cleric | Spirit | **Mend** (root) · SacredShield→Renew→**Revive** (+Benediction, awakened to Absolution) → **Phoenix** · Sanctuary→Inspire→Quicken → **Guardian Angel** · DivineBolt→Purge→SearingLight → **Archon** — rebuilt to her vision 2026-10-10, three branches on the Paladin's layout; one Miracle Ultra mid-branch on each (Light / Hope / Righteousness). Summon art is placeholder (Galewing, Judgement Seraph) |
| Ranger | Agility | PoisonDart→Volley · Snare→Hush |
| Warlock | Intelligence | BloodPact→LifeTap (awakens to **Dark Pact** → **Dark Pact II**) → **BloodShower** (awakens to **Crimson Rain**) · DrainLife→SiphonSoul (awakens to **Soul Feast**) → **LeechingCurse** · a **+1 charge** ▲ spur off every one of his seven abilities (2026-10-11) · demons — three, re-authored 2026-10-04, workbook pass 2026-10-11. **One summon, the Demon Army, on the trunk; every branch improves it** (C: more troops, Succubi). **Demon Form** (Ultra) on the trunk behind 3 Void Shards |
| Mage | Intelligence | LightningBolt (root), **IceShard and Fireball known from the start** (`mage-ice-basic`, `mage-fire-basic`; all three one target, damage only, owner 2026-10-31; enemies keep `EnemyFireball` and `EnemyLightningBolt`, the old versions) + **MultiCast** Ultra on the trunk (`mage-multicast`) · StormCloak→ChainLightning (awakens to **Tempest**) → **Qyraxis** · IceShard→WaterSplash (awakens to **Deluge**)→FrostCloak → **Glacius** · FireCloak→Fireball (awakens to **Inferno**) → **Ifrit** — built to his vision 2026-10-10. Signature: **Focus** (`HeroSO.Focus`, Combat guide). Summon art: PixelLab, 2026-10-11 (64x64, PPU 38, 5-frame idle; Ifrit has hit frames) |
| Tinkerer | Intelligence | **Disassemble** (root) + Patch Kit · RivetGun (awakens to **Rivet Storm**)→SteamBurst (+ **Auto Turret** summon spur, + its Blind upgrade) → **Warrior Mech** · OilFlask→GearJam → **Oil Spewing Mech** · FlareCannon→IncendiaryBomb (single target; awakens to **Cluster Bomb**, all enemies) → **Flamethrower Mech** — rebuilt 2026-10-07, workbook pass 2026-10-11 (`Sandbox/TinkererKit.asset`); the mechs are Mount Ultras (Magic guide). Her old elemental grid is now the stub `MageGrid` (the Mage is off the roster) |
| Rogue | Agility | **Steal** free beside the root · PoisonDart→AimedShot · SmokeBomb→Hush |
| Cultist | Intelligence | **Writhing Spawn→The Watcher** (horrors beside the party) + Sacrifice · WhisperOfMadness→Dread (+MindRot) → **Abyssal Nightmare** · BloodRite→RiteOfWarding (+DarkCommunion) → **Blood Idol** — added 2026-10-05, rescued in The Hollow Vault |

**Put a spell on a grid only if the hero's stats scale it.** This is the mistake the old roster made
and the single easiest one to repeat: the retired Scout's grid granted `OilSlick`, which scales off
**Intelligence**, and the Scout had 4 — a node that bought nothing. `SpellEffect.ScalingStat` is the
field to check, and `StatType.None` means flat (the cloaks, Ward, Renew, Hush, SmokeBomb), which is
the only kind that suits any hero.

**The Warrior's grid is the shape the others copy.** It is the reference; read it before authoring
another.

**Two destinations, neither of them named.** A four-node trunk everyone walks — health, Strength,
and **Slash at 30 xp** so nobody is ever empty-handed — then a fork into two branches that are
identical in *price* and different in *payload*, which is the whole point: the choice is what you
become, not how much you spend.

| | stats | spells |
|---|---|---|
| branch A (`warrior-a-*`) | MaxHealth, Endurance, Fire + Shadow resistance | ShieldUp → Bulwark → Ward |
| branch B (`warrior-b-*`) | Strength, Agility, Luck | Sunder → Cleave → War Cry |

Read A's payload list and you are looking at a tank; read B's and you are looking at a damage
dealer. **Neither word appears anywhere in the data**, per §4c.

Three things about the shape that are deliberate and easy to undo by accident:

- **The trunk is short and the branches fork early.** `CostForDepth` is superlinear, so every step
  of shared trunk is paid twice over by a player who only ever walks one branch. A first draft ran
  each branch as one long chain from a deeper fork and every destination came out at **3,665 xp** —
  five times the old grid's cheapest tip, against a campaign that pays ~1,423 xp per hero. Forking
  at depth 3 instead brings the ladder to **385 / 980 / 1,625 xp** for a branch's first, second and
  third spell.
- **Width comes from stubs at the same depth, not from longer chains.** `warrior-a-fire`,
  `warrior-b-hone` and the rest hang off the spine as optional single nodes. They add content and
  choice without pushing the destination further out of reach — which a longer chain always does.
- **Each branch ends in a fork, not a point.** Two tips per branch, so §4b has four places to hang a
  summon and does not have to re-cut the graph to find one.

**The Warrior's stat totals are close to the grid he replaced on purpose** (STR 20 vs 21, END 7 vs 7, AGI 6 vs
7, LCK 6 vs 7, HP 44 vs 44, whole grid 5,305 vs 7,095 xp over 31 nodes vs 36). Balance work is
paused until the rest of the specialization refactor lands, so the re-author moved the *shape* and
held the numbers still. What did move is spell access, and that is the intended direction: Draw used
to hand out spells for free and the grid now has to.

It also fixes a standing analyzer warning — the old `warrior-reaver-4` granted Luck +3 against a
base of 5, which is 60% and over the node-gain-shape ceiling. Per-node caps for the Warrior are
**STR ≤5, END ≤2, AGI ≤2, LCK ≤2, HP ≤26** (outputs 50% of base, pools 100%).
- **Spending is hub-only.** `HeroRoster.TryActivateNode(hero, nodeKey)` is the one spend path (the grid screen calls it; `HeroRoster.GetHeroSave` is the screen's read contract). The dungeon only banks XP, which is what keeps `DungeonManager.BestRosterStats` (room-event spawn thresholds) stable across a run. No respec.
- **The grid's look is FFX's sphere grid in our pixel art** *(2026-11-22)*: `SphereGridView.OrbNodes`
  (on for the hub screen and the grid editor, off for the story map) makes each node a glass orb in an
  iron socket, coloured by `SphereGridPresenter.HueClass` (a stat node by its largest gain: HP rose, STR
  ember, END bronze, AGI green, INT blue, SPR cyan, LCK gold; resist steel, slot violet, abilities
  magenta, summons jade, Ultras pale gold). Owned orbs are full colour with a glow, affordable ones still dim glass
  but ringed in their colour, the ring breathing (`sg-pulse` toggled on the viewport), reachable ones dim, locked ones dark;
  walked paths are lit beams. Behind it a PixelLab starry void (`sg_sky`) and a star tile that drifts at
  0.35x the pan. Every piece of art is in USS (`sg-viewport--orbs`, `sg-hue--*`, the `sg-node__*`
  layers in `CardDungeon.uss`) from `Assets/UI/SphereGrid/`. The orb, socket, gloss, halo, sigil and
  star tile are **drawn by `tools/sphere_grid_art.py`, not generated**: the orb is grey and tinted per hue, so a new
  colour is one `sg-hue--*` line (full / mid / dim), never new art.
- **The grid UI** is `Assets/Scripts/Heroes/UI/`: `SphereGridView` (the shared UITK graph renderer — pan/zoom, Painter2D edges — used by the hub screen *and* the editor window), `SphereGridPresenter` (pure state classification + payload text, `SphereGridPresenterTests`), `SphereGridUI` (the hub view-controller, `grid-view` in MainMenu.uxml). Authoring: **Tools ▸ Sphere Grid Editor** (drag nodes, connect edges, payload inspector, preview-at-N-XP). *(`SphereGridSeeder` — the "Generate Starter Sphere Grids" menu item — was **deleted** on 2026-09-05: it emitted the four pre-§5s fan grids, so running it would have overwritten all seven hand-authored ones. Grids are authored in the editor window now, not generated.)*
- **`Key` is the save identifier; `Label` is the display name — never mix them up.** Persistence keys off `HeroSO.SaveKey` (party XP in `Party.json`, `EquippedHeroKey` in `ItemCollection.json`, `EquippedMagic` in `Run.json`); anything on screen uses `HeroSO.DisplayName` / `Hero.DisplayName`. `SaveKey` falls back to `Label` then the asset name, so heroes authored before `Key` existed keep resolving to the save entries they already wrote. **Changing an existing `Key` orphans every save that references the old value** — the keys are `Warrior` and `Tank`; the latter was migrated from a typo'd `Tankj` by renaming the field *and* rewriting every save file that referenced it (`Party.json`, `ItemCollection.json`, `Run.json` and every `Dungeon_*.json`), which is the only safe way to change one.
- **Save data is minimal:** `HeroKey` + `CurrentXp` (the **unspent XP bank**) + `ActivatedNodes` (grid node keys) per hero, plus `OwnedHeroKeys` and `SelectedHeroKeys`, in `Party.json`. `SaveParty()` updates entries **in place** rather than rebuilding the list, because a hero can be owned without being in the current party and a rebuild would discard their record. On load, stats are rebuilt from the ScriptableObject base values + activated node grants (`Hero.InitializeFromSave`, at full health). Pre-grid saves stored lifetime XP in `CurrentXp`; that rename-in-meaning **is** the migration — old XP arrives as a fully-refunded bank with no nodes, no migration code.
- **Effective stats:** `Hero.GetEffectiveStat(StatType)` layers `InventoryManager` raw + percentage item bonuses on top of node-granted base stats, for *every* stat through one method — `GetEffectiveMaxHealth()` is the only named convenience left, because it is read alongside `Health` constantly. `GetEffectiveStat` is the accessor on `ICombatUnit`, and `TurnManager` schedules on `GetEffectiveStat(StatType.Agility)`, so item Agility affects turn order (Enemy returns its raw value).
- **PartyRosterSO** (`SO/Party Roster`) is the authored **catalog** — every hero that *exists*, not what the player *has*. Shared by the in-dungeon `Party` (`DungeonManager`, falling back to its inline `_heroDefinitions`) and the hub (which has no live `Party`).
- **Ownership is separate from the catalog.** `PartySaveData.OwnedHeroKeys` holds the save keys the player actually owns, read/written through **`HeroRoster`** (`GetOwnedHeroes`, `Owns`, `TryAddOwned`, `GetUnownedHeroes`). A new save starts with `PartyRosterSO.StartingHeroes` — the **Warrior alone**, and it must stay that way: the player starts with one hero and unlocks the rest (`HeroUnlockTests.Roster_StartsWithExactlyOneHero` fails otherwise, because a second starting hero is a balance change wearing an authoring change's clothes). Anything in the catalog but unowned is still to be unlocked. Legacy saves are migrated on first read: whoever already had a `HeroSaveData` entry counts as owned, so nobody loses a hero.

  **A hero in `StartingHeroes` cannot also be a captive.** `PlaceCaptiveIfConfigured` skips a hero the player already owns, so listing one in both places silently deletes the rescue — which is exactly what had happened to the tutorial's Paladin until 2026-09-06.
- **Heroes are unlocked, never bought** (`NEXT_STEPS.md` §5b). The only route today is **rescue**: `RunLevelEntry.RescueHero` places a captive in a non-start / non-exit room; freeing them (`DungeonManager.TryRescueCaptive`) adds them to the live party at once and records ownership **deferred**, so it commits on level clear and is forfeited on death exactly like XP. `HeroRoster.TryAddOwned` is the immediate hub-side writer, kept for whatever unlock source lands next. Three captives are authored — the Paladin (tutorial floor 1), the Ranger (The Reedcage, Drowned March floor 2) and the Warlock (the antechamber of The Blood Stair's floor 5 — the only captive-eligible room on that floor, so always the same one); every hero has a source since 2026-09-30 (the Dungeon guide's "Where heroes come from"); the Rogue's sure one is the captive of The Seeping Cistern (2026-10-11).
- **A hero is a key the campaign can gate on.** `CampaignNodeEntry.RequiresHeroes` + `CampaignOps.HeroGateSatisfied`: always all-of, ANDed with the run gate, and **failing shut** when a caller passes no owned set. The hard rule is that a gate must name a hero the player is *guaranteed* to hold on arrival — `CampaignOps.GetGuaranteedHeroKeys` walks only the **required** path, so a captive down an optional branch or behind an `Any` fork does not count, and `GetNodesWithBrokenHeroGates` (swept by `HeroUnlockTests`) fails the build if you gate on one. Static-analysis callers with no roster pass `CampaignOps.IgnoreHeroGate`.
- **Owning a hero is not fielding them.** `PartySaveData.SelectedHeroKeys` is the subset that actually enters the dungeon, leader first, read through `HeroRoster` (`GetSelectedHeroes`, `SetSelectedKeys`, `TryFieldIfRoom`, and the pure `ResolveSelection`). `DungeonManager.FieldedHeroes()` is the one consumer; `InventoryHubUI` deliberately still lists **everyone owned**, because a benched hero's gear still needs managing. An empty list means *not chosen yet* rather than *nobody*, so it falls back to the owned roster clamped to the cap — which is also how a save written before selection existed migrates. Chosen on the hub's **Party** screen (see the MainMenu guide).
- **Party width is four, free, from the first run** *(2026-09-17)*. `PartySlots` is now one constant (`MaxCap` 4). **The slot purchase was removed**, and the reason is that it was the last surviving piece of the tavern: §5b decided *gold never buys a hero again — a hero is access, gated by the campaign*, and buying the right to **field** one more hero is that same trade wearing a different hat. What paces width is the **roster** (rescues and campaign gates), and what prices it is the **XP split** — which was always the real cost, so nothing about the decision flattened when the toll came off. `MetaProgressSaveData.BonusPartySlots` is gone. The cap is still passed *into* `HeroRoster` rather than read there, so selection stays testable and free of the meta-progress singleton.
- **`PartySlots.FreeWidth` (1) is a different question from `MaxCap` (4).** The cap is what the game permits; `FreeWidth` is what a fresh save actually fields — the solo start — and it is what `InvestmentFrontier` charges width from. Pricing from the cap would hand the balance model three heroes nobody went and earned.
- **Party size is the game's strongest difficulty dial** — each hero added roughly halves per-enemy danger (a health bar *and* a turn's worth of damage) **and quarters each hero's XP share**, which is the trade that makes width a choice rather than an upgrade: wide clears faster, narrow levels faster. Keep `StartingHeroes` short, and expect enemy/level tuning to be read against the roster expected at that point in the run, not a fixed party.
- **XP timing:** split **evenly across the whole fielded party** (`Party.DistributeXp` → `XpSplit.Split`) in memory during a dungeon — sourced from **enemy kills** (`EnemySO.XpReward`, granted in `CombatManager.HandleEnemyDeath`, the game's only XP call site) and surfaced in the victory summary; only committed to disk on dungeon clear (`Party.CommitProgress()`). Lost on death — see the Dungeon guide. `Hero.AddXp` is bank-only: stats never move mid-run; growth happens on the grid at the hub.
- **The campfire decides how the XP is divided** *(2026-09-17, `CampfireOps`)*. Three modes, and a campfire **building level** is what grants them: level 1 **Even**, level 2 **Mentor** (a hero the player names takes a double share), level 3 **Catch Up** (the double share goes to whoever has the least banked XP, re-chosen on every award). Mentor and Catch Up are the *same* mechanic differing only in who is picked, so there is one code path and one number to tune (`XpSplit.FavouredShares`, 2). **Every mode hands out the identical total** — favouring is redistribution, never a bonus — which is what keeps the balance model's XP accounting true whatever the player chose, and what makes this a legal thing for a building level to grant at all (access and control, never a raw stat). `Party.DistributeXp` resolves the favoured hero **per award**, because Catch Up's answer changes as the run pays out. Read the mode through `MetaProgressManager.GetXpSplitMode()`, never the raw save field: `CampfireOps.EffectiveMode` refuses a mode the fire does not offer, so a hand-edited save cannot run a mode it never unlocked.
- **Two XP rules that are choices, not consequences** (both in `XpSplit`): the integer-division **remainder is never dropped**, because silently losing up to `partySize - 1` XP per kill would make wide parties worse than the split implies — it goes to the leader on an even split, and to the **favoured hero** when one is named, so a mentor's share is unambiguously the largest at every award size rather than tying with the leader on a small one; and **downed heroes are paid**, unlike FFX, because excluding them punishes the tank role for doing its job. Death's cost stays HP and items.
- **Party heals to full at a run's start only** (`Party.HealAll()` in `DungeonManager.SpawnFreshDungeon`, then `HealthCarry.Restore` on every later floor). A refuge is what gives health back mid-run (owner, 2026-11-01).
- **Party sprite** uses the Leader's `HeroSO.Sprite`. Each hero has a hidden `SpriteRenderer` that becomes visible during combat fan-out.

## Growing a sphere grid

**Node cost is a function of depth, not a free field.** `SphereGridOps.CostForDepth(d)` is
`round5(15 + 3.5 * d^1.9)` — 15 at the start, ~120 six steps in, ~540 at fourteen — and
`SphereGridCostCurveTests` fails if any node in any grid is priced off it. Use
`SphereGridOps.DepthsFrom(grid)` to get each node's distance from `StartNodeKey`.

Why it is superlinear: before 2026-09-02 the whole spread was 15..80 (5x across an entire grid) and
a grid filled in roughly **one pass of the campaign**. Cost rising with depth keeps the first nodes
cheap, so a new hero still feels like it is moving, while the far reaches stay a long-term goal.
Grids are 30–32 nodes and ~5,200 xp today; the campaign pays ~1,423 xp per hero, so a grid takes
about **3.6 passes**. See `docs/BALANCING.md` §5s.

**What the branches are FOR** (`docs/BALANCING.md` §0 rules 2–4, the standing design stance): how a
player spends the grid is meant to matter more than how much of it they own. Going broad buys even
competence; **committing to one branch is meant to pay off by reaching a capability early** — an
Ability or Summon (neither exists yet) that answers a specific boss or obstacle. The two are
**deliberately not balanced 1:1** and must not be tuned toward each other.

Two consequences when authoring:

- **A deep node's payload should eventually be a capability, not a bigger stat.** The deep nodes added
  in §5s are stat nodes wearing thematic names, standing in until summons exist — **two per grid at
  the tips of two branches**, spec in `docs/plans/SPECIALIZATION.md` §4b. It adds `SphereNodeKind.Summon` and a
  `GrantedSummon` field, the same shape `MagicKnown` already uses, so the two tips will want *new*
  node keys rather than repurposed ones.
- **Do not price a deep branch against the balance analyzer.** `SphereGridOps.GreedySpend` buys best
  power-per-XP, which after depth-pricing is always a cheap shallow node — so it is a *breadth* build
  by construction, and it will always report a depth build as strictly weaker. That is the model
  missing a capability it cannot represent, not a design error to fix.

Three rules when adding nodes:

- **Only ever ADD keys.** A node `Key` is a save identifier (write-once, same contract as
  `HeroSO.Key`): renaming or removing one orphans every save that bought it. `XpCost`, `DisplayName`,
  `Position` and `Gains` are all safe to change.
- **Put durability shallow.** A greedy XP spend takes the cheap nodes near the start and stalls
  before it can afford a deep one, so whatever a party *needs* has to live shallow. Health is that
  thing: hero HP is what gives enemy damage room to grow while `MinHitsToKillHero` holds, which is
  the only axis long-run difficulty escalation actually has (§5s).
- **Never put a branch's first stat behind its ability.** Since 2026-10-22 each branch opens on its
  ability (depth 4) and its first stat is a **spur off the trunk hub at depth 4** beside it, the second
  a spur off the stat after the ability (depth 6). Hanging that first stat off the ability instead made
  it cost 155 instead of 65 and pushed the Reedcage from 19% to 89% wipes (BALANCING §5aj).
- **Cross-branch conditions are `RequiredNodes`, not edges.** A node can name other nodes that must
  already be active (`SphereGridNode.RequiredNodes`, since 2026-10-22): it still opens only next to
  something active, and the requirement is a second condition on top. `CanActivate` and `Frontier`
  enforce it, so the hub, the tutorial and the balance spend all obey it. `UnlockPathTo` is `PathTo`
  plus everything the steps require, which is what the sandbox and `BeelineThenGreedy` use. The hub
  shows such a node as **gated** (a gold ring, `sg-node--gated`) with a dashed gold arrow from what it
  waits for - drawn **only while either end is hovered or selected** (2026-10-22: a cross-branch arrow
  drawn all the time ran across the whole screen) - and says "Requires X first." Use it for an optional upgrade on one branch that needs
  another branch's summon, or for a gate that forces two branches. `EveryRequiredNode_ExistsAndCanBeOwned`
  fails on a typo or a requirement loop. The first one is the Warrior's `warrior-b-golem-fury`: an
  optional leaf on the boar branch (depth 12) that needs `warrior-golem` from the other branch.
- **`SummonDamage` (kind 14) is "+N% damage" for a unit summon** (a party replacement, an ally, a
  mech): `SummonGrant.DamagePercent` becomes `OutgoingDamage.AllPercent` on the unit it fields
  (`SummonUnit`, `SimUnit.FromSummon`), which grows its Attack (`OutgoingDamage.AttackFactor`, read in
  `CombatManager.ExecuteAttack` and `EncounterSimulator.ResolveAttack`) and every ability hit
  (`BonusFor`, in `DamageEffectExecutor`). A special attack has no unit; raise it with `SummonPower`.
- **Every node must be reachable.** The grid editor window makes it easy to drop an edgeless node;
  the test catches it, but an unreachable node is content nobody sees.

Layout convention: spine straight down from the start at `x: 0`, 90 units per step; branches
diagonally at `dx 110` for the first step then 95, `dy -55` per step, mirrored to negative `x` for
left-hand branches. Positions are read only by the UI and the editor window — no game rule uses them.
**But a node must never sit on a line it does not end** (`SphereGridLayoutTests`, which also fails
on two crossing lines): an edge is drawn straight, so a node 0-30 px from one reads as a step on that
path. Every grid's trunk ability slot sat exactly on the hub-to-middle-branch line, so it looked like
the gate to that branch while the branch could be bought without it (playtest 3 finding 4). The slot
is a spur at `(60, -375)` now, mirroring the middle branch's first stat spur at `(-60, -375)`.


## Walking the dungeon

Only the leader shows on the map, but any hero can lead, so every `HeroSO` carries `WalkSouth`,
`WalkNorth` and `WalkEast`: the standing frame first, then the walk cycle; left mirrors east.
`Party.Face` and `Party.SetWalking` play them (see the Rooms guide). A hero with none keeps its idle loop
and is only mirrored. A new hero needs them: `docs/PIXEL_ART.md`, *Hero walk cycles*.
