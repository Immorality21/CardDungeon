# Magic System (`Assets.Scripts.Cards`)

> The namespace and folder are still named `Cards` for historical reasons. There has
> never been deck building or a card collection; what the folder holds is spells,
> their effects, and the slots a hero carries them in.

> **Draw was removed on 2026-09-04** (`docs/plans/SPECIALIZATION.md` §9b). For about
> two weeks this was an FFVIII-style system: the player extracted magic from enemies
> mid-combat, and a kit was something a run accumulated. Every spell a hero can cast
> now comes off that hero's **sphere grid**, and the kit is chosen at the hub. Sections
> below say what each part used to do where it explains the shape it has.

## Spell power scales off a caster stat

`SpellEffect.Power` is a **base**; `SpellEffect.ScalingStat` (a **`StatType`** — there is no separate spell-scaling enum any more, and `StatType.None` means flat power) names the caster stat added on top, resolved through `SpellScaling.CasterContribution` so damage, healing, buffs and anything added later scale identically instead of each executor re-deriving it. **Which stat is per-effect data, not a rule** — a Buff can scale off Strength and a Damage effect off Agility if that is what the magic is. Current authoring: elemental damage on Intelligence, Heal on Spirit, Poison Dart on Agility, Slash / War Cry / Shield Up on Strength.

**Damage and heals add the stat in full; buffs and debuffs add a quarter of it** (`SpellScaling.BuffContribution` / `BuffScalingDivisor`). A buff's `Power` is a flat delta applied to a stat, not a damage number — a +3 Strength buff is already +30% on a 10-Strength hero, so adding a caster's Spirit in full would swamp the stat being buffed. The divisor is one constant if that trade needs revisiting.

**Inspector:** `MagicSOEditor` draws the effects list field-by-field, so a new `SpellEffect` field is invisible until it is added there *and* the `elementHeightCallback` line counts are bumped — that is how `ScalingStat` first shipped unseen. `MagicComboSOEditor` deliberately does **not** draw it, and says so in its header.

`SpellScalingStat.Attack` is deliberately the enum's zero value: before caster stats existed every damage effect used `caster.GetEffectiveAttack() + Power`, so magic authored then keeps its exact numbers until it is re-pointed. **Some effects stay flat** (`flatPower`) — their power comes from the definition, not from whoever triggered them. Two callers pass it: a combo's bonus effects (the power is the combo's, not the caster's) and a room event's outcome (there is no caster at all — see `Assets/Scripts/Rooms/CLAUDE.md`).

Consequence worth knowing: a damage spell in the Warrior's hands is now much weaker than it was (Intelligence 3 vs Attack 10) and much stronger in the Acolyte's (Intelligence 10). That is the intended differentiation, but it means *who casts* now matters and the starting party is a poor caster.

## `PowerMode`: what a Power *means*

`SpellEffect.PowerMode` decides how `Power` is read, and `SpellPower` is the one place that resolves it — the same role `SpellScaling` plays for the caster contribution.

| Mode | Damage / Heal | HealthCost |
|---|---|---|
| `BasePower` (0, default) | `Power` + the caster's `ScalingStat` | — |
| `Flat` (1) | exactly `Power` | exactly `Power` |
| `PercentOfMaxHealth` (2) | `floor(target.MaxHealth × Power/100)`, floor of 1 | `floor(caster.MaxHealth × Power/100)`, floor of 1 |
| `PercentOfTargetStat` (3) | **Buff only**: `floor(target's own effective stat × Power/100)`, floor of 1 (`SpellPower.PercentOfStat`). A newer percentage buff on the same stat **replaces** the older one (`CombatBuffTracker.ApplyPercentBuff`); flat buffs still stack on top | — |

Four rules worth knowing:

- **`BasePower` is 0**, so every asset authored before the field existed keeps its exact numbers. The mode is purely additive.
- **The percentage always applies to the unit the effect lands on** — the target for Damage/Heal, the caster for HealthCost. It reads `GetEffectiveStat(MaxHealth)`, so +MaxHealth gear counts.
- **`PercentOfMaxHealth` takes no upgrade bonus.** `EffectResolver.ApplyPowerBonus` returns the effect untouched: `+2` per upgrade level on a percentage would read as percentage *points* and double a 10% spell at max upgrade.
- **Buff and Debuff magnitudes ignore the mode — except `PercentOfTargetStat` on a Buff** (2026-09-28, for summons), which reads `Power` as a percentage of each target's own stat. Otherwise their `Power` is a stat delta, not a health number; the ability inspector does not draw the field for them.

The `flatPower` argument the executors already took (a combo's bonus effect, a room event's outcome) means the same thing as `Flat`, and deliberately does **not** override a percentage — a percentage effect has no caster contribution to suppress in the first place.

## `HealthCost`: spells that cost blood

`SpellEffectType.HealthCost` charges the **caster** health, ignoring defense, resistance and the upgrade bonus — upgrading a spell must never raise its price. **Blood prices are the Warlock's** (and the Cultist's rites) *(owner, 2026-10-10)*: the cloaks (`FireCloak` / `FrostCloak` / `StormCloak` / `Ward`) used to cost 10-20% of the caster's health and no longer do - on a defensive spell it read as far too harsh, and a charge is price enough. Don't put a health cost on a non-Warlock ability.

- **Costs resolve last.** `EffectResolver.Execute` runs two passes, benefits then costs. A cost authored first would take the caster down before the buff it paid for was applied — and `BuffEffectExecutor` skips dead targets — so the card would charge for nothing. Ordering it in the resolver means the card works however it is authored.
- **The cast is gated, not survivable.** `SpellPower.CanAfford` refuses a magic whose total cost is `>=` the caster's current health, and `MagicSelectionUI` greys the row out and shows the price beside the charges. This is why there is no death-mid-cast problem: `ExecuteCastAction` has no death handling, so a caster who killed themselves would stop acting with no log and no visual. `HealthCostEffectExecutor` keeps a **1 HP floor** as a safety net for the same reason.
- **The price is deterministic** — `max(1, floor(MaxHealth × Power/100))`, no randomness — so the number the UI quotes is the number the executor charges. `SpellPower.TotalHealthCost` reads the same `UnlockLevel` gate the resolver does.

## `TurnDelay`: pushing a unit back on the clock *(2026-10-01, Exatrix)*

`SpellEffectType.TurnDelay` moves each target's CTB counter back **at once** by `Power`% of **its own**
full turn (`TurnManager.Delay`) - a real delay, where Slow only stretches the turns after the next.
**Capped**: a counter never holds more than `TurnManager.MaxDelayedTurns` (2) of the unit's turns, so
delay buys at most one whole turn and never a lock; at the cap the hit floats "Can't delay further".
It needs the fight's clock: **`EffectResolver.Clock`**, set by `CombatManager` (combat start) and the
simulator's encounter loop. A resolver without one (room events, the sim's shared enemy-cast
resolver) leaves it inert and silent. No caster stat and no upgrade bonus go into it; the inspector
hides Scaling Stat for it.

## `Drain` and `RestoreCharge`: the Warlock's verbs *(2026-10-04)*

- **`SpellEffectType.Drain`** heals the **caster** `Power`% of the health the cast took — summed off
  the result's damage entries (`EffectEntry.Landed`, the hit less any overkill: finishing a 2 HP enemy
  with a 30 damage bolt drains off 2), so it composes with any Damage effect: Drain Life is Damage +
  Drain 50. A drain that heals nothing (caster at full) floats nothing. `EffectResolver.Execute` runs **three** passes now: benefits, then drains (so a
  drain reads the whole cast's damage whatever the authoring order), then costs. No upgrade bonus, no
  caster stat; floor of 1 when anything landed, clamped at max health. **`SpellEffect.DrainToParty`**
  *(2026-10-11, Soul Feast)* heals every living unit on the caster's side the full drained amount
  (not a split), read off **`EffectResolver.LivingAllies`** (set by `CombatManager` to `HeroSideUnits()`
  and by the simulator to the standing heroes, like `FallenAllies`); with no side known it heals the
  caster alone. The inspector draws it as "Shared With Party" on a Drain.
- **`BuffType.Leeched`** *(2026-10-11, the Leeching Curse)*: a debuff whose `Power` is a percent. Its
  handler stores it through `ApplyOverTime` - the record that carries an amount and a source (the
  curser) - but is not an `IOverTimeBuffHandler`, so it never ticks. **`LeechTracker`** (built per fight
  beside the `RetaliationTracker`, live and in the simulator) heals the curser that share of every
  Attack/Ability hit his side lands on the cursed unit (at least 1; ticks, prices and reactions don't
  feed it; a fallen curser gets nothing), as a reaction announced "Leeching Curse". A status: curable,
  immune-able, a magenta cross on the HP bar, "Leech" in the Bestiary. `CombatBuffTracker.GetStatus`
  reads the record.
- **`SpellEffectType.RestoreCharge`** gives `Power` charges back to one of the target's ability
  slots (Life Tap). Which slot is `SpellcastAction.ChargeSlot` — the player's pick from the picker
  `MagicSelectionUI.ShowChargeChoice` opens — or `AnyChargeSlot` (-1): the most-spent one. A pick only
  counts for a single target; a party-wide restore takes each target's most-spent slot and passes
  quietly over full heroes and anything with no slots (`IChargeBank.Carries`). **`SpellcastAction.CastSlot`
  is never refilled**, picked or not — its charge is spent after the effects resolve, so refilling it
  would make the cast free. The executor reads the action through **`ICastAwareEffectExecutor`**, which
  the resolver prefers when an executor implements it, rather than parking per-cast state on the
  shared resolver. Charges live
  behind **`EffectResolver.Charges`** (`IChargeBank`; `EquippedChargeBank` over the run's
  `EquippedMagicState`, set by `CombatManager` at combat start), the same shape as `Clock`. With no bank
  it is inert and silent — room events and the balance model. The rules are pure statics on
  `EquippedMagicState` (`RestoreCharges`, `MostSpentSlot`, `RestorableSlots`). **The picker never
  offers the slot the cast comes out of** (a Life Tap refilling itself is a free cast) and greys the
  ability with "nothing spent" when there is nothing to refill, rather than charging its price for
  nothing. Charges are a run resource that only a refuge restores, so price a restore in health.

## `Disassemble`: the Tinkerer takes a machine apart *(2026-10-07)*

`SpellEffectType.Disassemble` (`DisassembleEffectExecutor`): each target that is
`UnitTraits.Mechanical` rolls once against `DisassembleOps.Chance(kills, isBoss)` - **25% + 5% per
Bestiary kill of that enemy, at most 90%, halved on a boss**. A success puts it down through
`HealthOps.Set(..., HealthCause.Disassemble)`, so it is an ordinary kill credited to the caster, and
`CombatManager.HandleEnemyDeath` rolls its `EnemySO.SalvageTable` on top of its loot for that cause.
A failure floats "Failed (25%)"; a target that is not a machine, "Not a machine". `Power` is unused.
The kill count comes from **`EffectResolver.KillsOf`** (the Bestiary, set by `CombatManager`; null
elsewhere, which reads every machine as never defeated - the cautious odds the balance model uses),
and the roll from **`EffectResolver.Roll`** (null = `Random.Range(0f, 1f)`; tests pin it).

## The last workbook pass: Rogue, Ranger, Warrior, Cultist *(2026-10-11)*

New verbs, all appended to their enums:

- **`SpellEffectType.Steal`** (`StealEffectExecutor`, `StealOps`): odds 40% + 2% per Luck (buffs
  included), capped at 90%, halved on a boss; `Power` adds percentage points after the cap (Grand Heist's
  100 = certain). A success calls **`EffectResolver.StealFrom`**, which `CombatManager.StealFrom` answers:
  once per enemy per fight (`_robbed`), one random line of its drop table at its smallest quantity
  (a revisit's withheld materials skipped), else half its kill gold; a called-in body has nothing.
  Paid as `EconomySource.Kill`. Without the hook (tests, the balance model) a success takes nothing.
- **`SpellEffectType.FightGoldBonus`** (Fence): `EffectResolver.AddGoldBonus` raises the fight's
  `_fightGoldBonus` (largest wins, no stacking); kill gold and steal gold pay `StealOps.WithBonus`.
- **`BuffType.Confused`** (Mass Hysteria, Terror): on a confused enemy's next turn
  `CombatManager.ExecuteEnemyTurn` removes it and, at `ConfusedBuffHandler.Chance` (50%), swings at a
  random ally instead of acting. Curable. Not in the simulator.
- **`BuffType.Marked`** (Hunter's Mark): the percent rides in `CombatBuff.Amount` and is **subtracted in
  `CombatBuffTracker.GetResistanceBonus`** - a negative resistance to everything, so every damage path
  honours it with no code of its own. **`SpellEffect.BonusVsStatus`** earns `BonusPercent` against a unit
  carrying that status (Flushing Shot, Bite, Pack Hunt on a Marked target), the way `BonusVsTrait` does
  for a kind of unit; **`SpellEffect.BonusPerDebuff`** earns it once per debuff (`DebuffCount`, at most
  3 - Eviscerate). `SpellEffect.BonusFactor` is the one place both are read.
- **`BuffType.Hidden`** (Vanish): `CombatManager.TargetableHeroes` leaves a hidden hero out of what the
  enemy planner and the fallback target pick from (everyone again if all are hidden). Not curable. A heavy
  blow wound up on a hero who then vanishes re-aims at delivery, like one aimed at a hero who fell
  (`ExecuteEnemyHeavyAttack`, 2026-10-25).
- **`BuffType.Evasive`** (Shadowstep: 1 for 3 turns; Smoke and Mirrors: 99 for 1 turn on the party): the
  next `Amount` physical blows miss outright, spent by `EvasiveBuffHandler.TryEvade` in
  `ExecuteAttack` and `EffectResolver.HitFilter` before Luck's dodge. Floats "Evade".
- **`BuffType.DivineProtection`** *(2026-10-30, the Paladin's Divine Protection and Aegis)*: the next
  `Power` (at least 1) damaging hits on the unit - blows and abilities, any element - are **negated
  outright**, for `Duration` of its turns. It lives on `CombatEvents.Protections` (`Combat/ProtectionTable`,
  timed like a barrier) and is spent in `HealthOps.Damage` *before* any barrier, so the live fight and
  the simulator both honour it; ticks and prices never spend it (`ProtectionTable.Negates`). The hit
  reports `HealthChange.Negated` and floats "Protected". A buff, not a status: not curable, a gold
  shield on the HP bar, cleared by a Revive. **`SpellEffect.BonusVsTrait` matches any one of its
  traits** (`UnitTraitOps.HasAny`), so Smite's Undead|Demon earns the bonus on either.
- **`BuffType.DeathMarked`** (Death Mark): every damaging hit on the unit crits - abilities that cannot
  crit included (`RollCrits` adds it first) - at `CritRules.MarkedMultiplier` (1.6 + 0.5).

Verified in play 2026-10-11 through `Sandbox/HeroPassKit.asset` and `Sandbox/RogueKit.asset` with a
scripted driver: Steal/Mug/Grand Heist loot, Fence's gold, Hunter's Mark + Flushing Shot, Grey Fang, Iron
Charger, Murder of Crows, Golden Ferret's Luck, Dark Twin's Twin Strike, Death Mark's 2.1x crit, Mass
Hysteria (a hound hit its ally), Pin Down, Rain of Arrows, Pack Hunt, Earthsplitter. The new summons'
art is PixelLab (2026-10-11).

**Vanish, Shadowstep and Blood Moon seen in play 2026-10-17** (`Sandbox/RogueKit.asset`, the hounds given
+40 Agility so they act between her turns - even a partly grown Rogue has 46 to their 4). That pass found
**Vanish did nothing**: the live enemy turn built its planner context from `HeroSideUnits()`, and only
`PredictIntent` used `TargetableHeroes()`, so the intent icon honoured Hidden and the swing did not. Fixed
in `ExecuteEnemyTurn`; afterwards six enemy turns with the Rogue hidden all went to the Cultist. A charge
locked on her *before* she vanished still landed (`ChargeTarget` is stored) - re-aimed since
2026-10-25 at the owner's request. Shadowstep's Evade spent on a hound's basic attack; Blood Moon's percent STR/INT buff reached
both heroes and cost 30% of the Cultist's bar. The balance model does not know Hidden.

## Resistance buffs

The five resistance `BuffType`s were a **no-op** until 2026-08-25: `ResistanceBuffHandler.Apply` was an empty method, so a cloak showed "+40 FireResistance" and changed nothing. They now go through `CombatBuffTracker.ApplyResistance` / `GetResistanceBonus`.

- The bonus is **not** written into the unit's `Resistances` list. That list outlives combat (innate + gear), so a temporary entry there would need its own expiry bookkeeping and would leak into the next fight. It rides on `CombatBuff` (`IsResistance` + `ResistanceType`) instead and ticks down through the existing `TickBuffs` path.
- `GetResistanceBonus` **sums and does not cap**: three 40% cloaks reach 120%. The clamp lives in `DamageCalculator`, over innate + gear + buff together, and >100% is absorption on purpose.
- Every damage path passes it: `DamageEffectExecutor`, `CombatManager.ExecuteAttack` (and its `ShowEffectiveness` popup, or the popup would disagree with the number), and `EncounterSimulator` so the balance model does not drift.
- Resistance buffs are authored **unscaled** (`ScalingStat = None`). The Power is a percentage; adding a quarter of the caster's Spirit would make how much a cloak defends unpredictable.

## Status effects: over-time damage, regeneration and Silence

`BuffType` carries three kinds of entry — stat changes, elemental resistances, and **status effects**.
The status half grew on 2026-09-03 from `Frozen`/`Slow`/`Haste` to add `Burning`, `Poisoned`,
`Bleeding`, `Regenerating` and `Silenced`.

**An over-time effect is an ordinary status effect whose handler also implements
`IOverTimeBuffHandler`.** That is a *second* interface asked for by a cast, not four more members on
`IBuffHandler`, so none of the five pre-existing handlers changed. `OverTimeBuffHandler` is one
parameterised class registered four times, the same shape `ResistanceBuffHandler` and `StatBuffHandler`
already use. The per-turn amount rides in the existing `CombatBuff.Amount`, so `CombatBuff` gained no
field — exactly how `IsResistance` reuses it for a percentage.

**`CombatBuffTracker.ResolveOverTime` owns the arithmetic and applies the health change**, returning
`OverTimeTick`s for presentation. Both `CombatManager` (turn start and `EndOfTurnUpkeep`) and `EncounterSimulator` call
it; a second implementation is how the balance model would drift from the game, which is the lesson
the resistance bonus already taught.

| | element | Endurance | doused by | notes |
|---|---|---|---|---|
| `Burning` | Fire | applies | Ice | mirrors Frozen/Fire; resistances and absorption apply |
| `Poisoned` | Normal | **bypassed** | — | the answer to a target the defense curve has made immune to flat damage |
| `Bleeding` | Normal | applies | — | nothing in the project resists Normal. Every hero bleed names the ability's damage stat as its `ScalingStat`, so it grows at the debuff rate (a quarter of the stat, 2026-11-01); poison and burn are still flat |
| `Regenerating` | — | — | — | heals, clamped to effective max health |

Five rules worth not re-deriving:

- **Ticks fire on the victim's own turn — harm at the start, help at the end** *(2026-09-29)*.
  `IOverTimeBuffHandler.Timing` (`TickTiming`) is derived from the direction: Bleed, Poison and Burn
  fire at the **start** of the victim's turn, before it acts and before a freeze is checked, so a
  lethal tick **denies the action** (the turn ends there — `CombatManager`'s loop and
  `EncounterSimulator` both `continue`). Regeneration fires at the **end**, so it restores what the
  turn cost. Durations still count down at the end, after every tick, so "3 turns" is three ticks
  and a buff with one turn left still gets its last one. The same split as Slay the Spire, Darkest
  Dungeon and D&D 5e; FFX (which this used to follow) ticks everything at the end.
  `ResolveOverTime(unit, timing)` is what the game calls; the one-argument overload resolves both,
  start then end, and exists for arithmetic tests. `OverTimeTimingTests` pins it.
  Per-victim-turn rather than a global clock because the turn *is* the unit of time in a CTB
  system — Haste and Slow change how often something burns for free.
- **Anything a unit lands on itself during its own turn skips that turn's upkeep** (2026-09-28).
  `CombatBuffTracker.BeginTurn(unit)` opens the turn, and every apply or refresh on that same unit
  marks the entry `SkipNextUpkeep`: no over-time tick and no duration tick at the end of the turn it
  was cast. Without it a 3-turn self-buff (War Cry, the Bloodfang Boar on its own summoner) lasted
  two of the caster's turns and three of everyone else's. `CombatManager` and `EncounterSimulator`
  both call `BeginTurn`; a caller that never does (tests, `RoomEventRunner`'s scratch tracker) gets
  the old behaviour. Entries on *other* units tick as before.
- **Reapplying refreshes, it does not stack.** The stronger per-turn amount and the longer duration
  both win. Stacking magnitude would turn every fight into a race the closed form cannot price —
  `BalanceMath` needs an expected damage per application, and an unbounded stack has none.
  `ApplyStatusEffect` refreshes for the same reason (it used to append, which drew two icons and made
  a cure report the status twice).
- **The power arrives signed and is used as a magnitude.** `DebuffEffectExecutor` negates before
  calling, so a poison authored as a Debuff arrives negative and a regeneration authored as a Buff
  arrives positive — both mean "this much per turn". Direction is the handler's `Heals`, never the
  sign, so no authoring choice can produce a poison that heals.
- **A tick can kill**, and runs the same death path a killing blow does: the tick goes through
  `HealthOps`, which raises `UnitDefeated` credited to `CombatBuff.Source` (whoever applied the effect),
  and `CombatManager.ResolveDeaths` handles it like any other death.
- **An absorbed element heals through the tick path too** (`ApplyDamageTick` → `ApplyHealTick`), the
  same rule a cast follows above 100% resistance.

**Status immunities** *(2026-09-29)*. `EnemySO.StatusImmunities` lists status effects that never take
hold — the Stone Sentinel does not bleed. The check is **one line in `CombatBuffTracker`**
(`ApplyStatusEffect` / `ApplyOverTime` return early through `StatusImmunity.IsImmune`), so casts,
summons, items and `EncounterSimulator` all honour it; `Enemy` and `SimUnit` both implement
`IStatusImmune` off the same definition. The Buff/Debuff executors check it too, only to float
**"Immune"** instead of a status label — otherwise an immune target reads as a cast that did nothing.
The damage part of a cast still lands. Only status types can be named (`StatusImmunity.IsStatus`);
stat changes are answered by stats, and `StatusImmunityTests` fails on an asset that lists one.
**Shown once one has been defeated**: the Inspect page and the hub Bestiary list them under
"Immune to" (`BestiaryPresenter.ImmunityLines`). Before the first kill *every* enemy shows one
`???` row, immune or not, so the row itself leaks nothing; after it, an enemy with no immunities
has no section. The Stone Sentinel is immune to Bleed and Poison. **An immunity can also come from what
a unit is** *(2026-10-11)*: a `UnitTraits.Bloodless` enemy never bleeds (`StatusImmunity.TraitImmune`,
folded into `DefinitionImmune`, which `Enemy` and `SimUnit` both call), and `ImmunityLines` lists it
like an authored one.

**Status wards on gear** *(2026-11-14, the owner's "items grant immunity")*. `ItemSO.StatusWards` is a
list of `StatusWard { Status, Percent }`: **100 is immunity, less cuts the chance** the affliction
lands by that share (a 75% poison against a 50% ward lands 37.5%, and a ward cuts even a certain
debuff). Wards from several pieces add up to at most 100 (`StatusWards.Total`, read through
`InventoryOperations.StatusWard`). **Only afflictions can be warded** (`StatusWards.IsAffliction`:
Frozen, Slow, Burning, Poisoned, Bleeding, Silenced, Blinded, Leeched, Confused, Marked, DeathMarked):
a ward on Haste would only refuse a friend's help. `Hero` answers `IStatusResistant` from its equipped
gear and `IStatusImmune` at a full ward, so immunity stays the one earlier check; the partial ward is
rolled in **`AfflictionRules.Lands(percent, target, type)`**, which `DebuffEffectExecutor` calls, and so does `LevelAfflictionTracker.SeedCombat` for a room event's level curse (a full ward is refused by the tracker either way; the event's report line still announces the curse). Stat
cuts and an enemy's Debuff *action* (a stat cut) are never warded. The balance model mirrors it:
`PartyBaseline` fills `SimUnit.GearWards`, but gear with wards is drop- or craft-only today, so no
reference party wears any yet. Shown as chips on the item ("Immune to Poison", "Resists Blind 50%",
`ItemPresenter.StatusWardLines`), and summed per hero in the Storehouse stat panel under "Status wards" ("Poison Immune", "Blind 50%"), with the change a piece would make while previewing it (`InventoryHubUI.BuildWardGrid`). The first five pieces, each tied to one enemy: the **Antivenom
Charm** (Poison, the Mother Ooze 25%) and **Weaver's Veil** (Blind and Silence 50%, the Hex Weaver 4%)
drop as they are (`ItemSO.DropOnly`: never sold, never in a cache); the **Cantor's Torc** (Silence, the
Barrow King's recipe 30%), **Tourniquet Gauntlets** (Bleed, the Dark Jailor's recipe 15%) and
**Grave-Salt Greaves** (Slow, Freeze 50%, the Lich's recipe 25%) are crafted. `StatusWardTests`,
`CraftingContentTests.EveryDropOnlyItem_IsDroppedBySomething`; `Sandbox/WardKit.asset` puts a Warrior
in the Charm and the Veil against two Hex Weavers.

**Silence gates casting and nothing else.** A silenced hero's Magic command is disabled
(`RoomActionUI.BuildCommandMenu`), a silenced enemy's `CastMagic` actions become ineligible
(`EnemyActionPlanner.HasSomewhereToLand`, so an all-cast enemy falls through to its default rather than
winning a turn and doing nothing), and `EncounterSimulator.TakeHeroTurn` honours it so the model does
not read a silenced party as still casting. Attack, Item and Inspect stay open, so a silenced hero
still has a turn worth taking rather than three turns of Skip. *(Draw used to be the deliberate
exception here — blocking the player's only acquisition verb for three turns cost far more than
blocking three casts. There is no acquisition verb any more.)*

**Blind is the miss status** *(owner, 2026-10-09)*. `BlindedBuffHandler`: a blinded unit's physical
hits miss 50% of the time (`DefenseRules.RollMiss`, before the dodge — see the Combat guide), magic is
untouched. It never skips the turn. Curable, immune-able, a crossed-eye icon. **Smoke Bomb** (Rogue) is
the first source: every enemy, 3 turns, 50% each — it used to be a party Agility buff. The **Hex
Weaver**'s Blind is its own enemy-only copy, **Blinding Hex** (`MagicSO.EnemyOnly`, see the Enemies
guide), cast weight 0.5, so the Rogue's Smoke Bomb can be retuned without moving it.

**Every debuff is a chance** *(owner, 2026-10-09)*. `SpellEffect.ApplyChance` (percent, default
`AfflictionRules.Certain` = 100) is rolled once per target by **`AfflictionRules.Lands`** in
`DebuffEffectExecutor`, after the immunity check, so casts, combos, summons, reactions and enemy spells
all honour it; an enemy's own Debuff action has `EnemyActionEntry.ApplyChance`, rolled by
`CombatManager` and the simulator. Stat cuts and statuses alike, damage-over-time included. A failed
roll on a cast that was only the debuff floats grey **"Unaffected"**; a failed rider on a hit that
already landed (Slash's bleed) passes quietly. The describer adds ", 60% chance" to any debuff under
100. The owner's numbers (2026-10-09): Poison Dart 75%, every bleed 60%, every Silence 50%, the
Freeze combo 50%, Smoke Bomb 50%; Mind Rot and the stat cuts are still 100%. Buffs never
roll. Tests swap `AfflictionRules.Roll`.

**The cure loop.** `ConsumableEffectType.CureStatus` + `CombatBuffTracker.CureStatusEffects` + the
**Antidote Salve** (drops from the Floating Eye). `BuffHandlerRegistry.IsCurable` lists what a cure
removes **in one place**, because "harmful" is a design judgement rather than a handler property —
`Haste` and `Regenerating` are status effects too, and a cure that stripped the party's own buffs
would be a trap. Without a cure an enemy's damage-over-time is a one-way ratchet, which reads as unfair
rather than tactical.

**An over-time effect must never become a level affliction.** `LevelAfflictionTracker.Add` rejects
them outright and logs an error. Afflictions are re-seeded into every fight at `CombatDuration` (9999)
and saved with the dungeon, so a poison there would be a permanent per-turn drain on the same
level-scoped health pool, and a cure would clear it only until the next room re-applied it.

## Magic definitions & effects

- **MagicSO** (ScriptableObject, `SO/Magic`): defines a magic with `Key`, `DisplayName`, `Description`, `Icon`, `TargetType` (`MagicTargetType`: Enemy/Ally/Self/AllEnemies/AllAllies), `Rarity` (`MagicRarity`), `Effects` (list of `SpellEffect`), `Tags` (list of `MagicTag`), `TagDuration`. Pure data — no acquisition/slot logic.
- **SpellEffect**: `EffectType` (`SpellEffectType`: Damage/Heal/Buff/Debuff/**HealthCost**/**TurnDelay**/**Drain**/**RestoreCharge**), `Power`, **`PowerMode`**, `ScalingStat`, `DamageType`, `BuffType`, `Duration`, `UnlockLevel`, **`ApplyChance`** (Debuff only). Copy one with **`Clone()`** — the three hand copies (`ApplyPowerBonus`, two in `SummonOps`) each dropped a field the day one was added.
- **`MagicSO.RandomHits`** *(2026-10-11, Rivet Storm)*: more than 1 and the ability fires that many shots, each at a random standing enemy picked afresh (`CombatManager.ExecuteCastAction` loops `ResolveCast`; the simulator's `ResolveHeroCast` mirrors it). One charge pays for every shot; each shot lays tags and may combo like a cast. Author it `AllEnemies` so no target is asked for; the text reads "3 shots, random enemies" (`AbilityDescriber.TargetLabel(MagicSO)`).
- **A debuff authored at `ApplyChance` 0 is dormant** *(2026-10-11)*: `DebuffEffectExecutor` skips it silently and the describer leaves it out until an upgrade raises its odds (the Auto Turret's Blind).
- **`MagicSO.CanCrit`**: its damage can crit (`CritRules`, see the Combat guide). Otherwise only a hero whose grid bought a crit upgrade for it crits with it. The ability text adds the caster's real chance (", 40% crit") to the damage line, or ", can crit" with no caster.
- **Ability upgrades from the grid** *(2026-10-09, the Heroes guide)*: `EffectResolver.Execute` asks the caster for its `AbilityGrant` (`UpgradesOf`) and folds it into **copies** of the effects - power through the same `ApplyPowerBonus` path the old Forge bonus took, then `ApplyUpgrades` (turns on timed Buffs/Debuffs, apply chance on Debuffs), and the crit bonus into `RollCrits`. `AbilityDescriber` folds the same grant in, so the picker and the hub Abilities tab show the upgraded numbers. Ultra castables, enemies and combos have no grant; a **unit summon** answers `UpgradesFor` from its summoner's `SummonGrant` (`SummonOps.UpgradesFor`, the `SummonApplyChance` node - see Summons).
- **The catalog is 31 magics, and 14 of them exist because a hero needed them.** A spell is only worth a grid node if the hero's stats scale it — `SpellEffect.ScalingStat` — so each new hero came with the spells its stat line could actually use. **Check the scaling stat before putting a spell on a grid**: the retired Scout's Intelligence-scaled `OilSlick` on a hero with INT 4 was a node that bought nothing.

  | added for | spells |
  |---|---|
  | Warrior (2026-09-04) | **Cleave** (STR, AllEnemies, Physical) · **Sunder** (STR, damage + Endurance debuff, Metal) · **Bulwark** (STR, AllAllies Endurance — the mirror of War Cry) |
  | Paladin / Cleric (2026-09-05) | ~~Smite~~ (removed 2026-10-10; the Cleric's Divine Bolt replaced it - a new **Smite** came back 2026-10-30 as the Paladin's own: STR, Holy, one enemy, Strike, can crit, +50% vs Undead or Demon) · **DivineProtection** (2026-10-30, the Paladin's, replacing his Shield Up; awakened to **Aegis**, the same on the whole party) · **Consecrate** (SPR, Holy, AllEnemies) · **Benediction** (SPR, AllAllies heal) · **HolyTouch** (SPR, SingleAlly heal; the Paladin's free starting signature until 2026-10-26, now the first ability of his healer branch at Heal's power, 6) · **HolyStrike** (STR, Holy, one enemy, Strike, can crit - the Paladin's starting signature since 2026-10-26). Plain **Heal** (self only) is `EnemyOnly` now and lives in `Enemies/Abilities`: the Mirefather still casts it, no hero does |
  | Ranger / Rogue | **AimedShot** (AGI, single) · **Volley** (AGI, AllEnemies) · **Snare** (AGI, Agility debuff) · **Backstab** (AGI, damage + Bleeding) · **SmokeBomb** (Blind on every enemy, 50% each — a party Agility buff until 2026-10-09) |
  | Warlock | **Bloodbolt** (INT, Shadow, costs 8% max health) · **Blood Pact** (was Sacrifice: INT+STR on an ally for 15% max health) · **Drain Life** · **Life Tap** · **Siphon Soul** (2026-10-04) · **Blood Shower** (INT, Shadow, all enemies, 12% health - replaced Cinderstorm, now the Cinder Tyrant's `EnemyOnly` spell) and the awakenings **Dark Pact** / **Dark Pact II** (Life Tap restoring 2 / 3), **Crimson Rain** (Blood Shower + 60% Bleed) and **Soul Feast** (Siphon Soul, drain shared with the party) and **Leeching Curse** (the drain tip, which replaced Oil Slick - now the Dragon's and Hex Weaver's `EnemyOnly` spell) (2026-10-11) |

  Several carry combo tags deliberately: Cleave is Physical (Infection) and lays it on the *whole room*, Sunder is Metal (Conductor; Smite was too until it was removed). And the holy line is why the Mirefather and the Abyssal Warden are now **weak to Holy** while the Stone Sentinel resists it — a damage type nothing reacts to is arithmetically inert, which `ElementalContentTests` fails on.
- **MagicCatalog** (singleton): scene-wired `List<MagicSO>` of every magic in the game, keyed by `Key`. Used to resolve saved magic keys when restoring equipped slots, and to list the ability collection in the hub Forge. **Edit `_allMagic` on `Assets/Prefabs/MagicCatalog.prefab`, not on the scene instance.** It is a prefab instance in *both* scenes, and overriding the array *size* on an instance grows it with **nulls** — which is how the cloaks first shipped castable in combat but unresolvable from a save and invisible in the Forge. `ElementalContentTests.EveryMagicAsset_IsInTheCatalogPrefab` fails on both mistakes now.

## Knowing, carrying, and charges

Three separate things, and keeping them separate is the whole of this system's shape.

| | what it is | where it lives | who changes it |
|---|---|---|---|
| **known** | every spell this hero has learned | activated `MagicKnown` sphere-grid nodes | buying a node, at the hub |
| **carried** | which of them fill their slots | `MagicLoadout.json`, resolved by `MagicLoadoutOps` | the player, on the hub Spells tab |
| **charges** | how many casts are left this run | `EquippedMagicState`, saved in `Run.json` | casting spends; a refuge restores |

**Knowing is not carrying.** A `MagicKnown` node used to bring its own slot, because under Draw the
two *were* the same thing — magic went into a slot the moment you took it. Now the grid only grows
what a hero knows, while slots stay scarce: `EquippedMagicState.DefaultSlotCount` is **2**, plus one
per `MagicSlot` node. A hero who could carry everything they know is not specialising, they are
accruing, and `MagicSlot` nodes would be buying nothing.

**`MagicLoadoutOps.Resolve(known, chosen, slots)`** is the one rule that turns the first two into the
third, and it has one wrinkle worth not re-deriving: **a stored choice is exact; no stored choice
auto-fills.** A hero who has never opened the Spells tab still walks in armed, because a spell node
the player paid for that does nothing until they visit another screen reads as a bug. But once they
*have* chosen, the choice is taken literally, empty slots and all — the alternative (always
backfilling free slots from the known pool) is incoherent: with two slots and two known spells,
unequipping one would silently put it straight back, so the screen would refuse to do what it had
just shown the player doing. **An explicit empty choice stays empty** (owner, 2026-10-30): the player
may put away every ability a hero knows, and that hero carries none. The distinction lives in the
save: `MagicLoadoutSaveData.ChosenFor` returns `null` for a hero with no entry (never chose, auto-fills)
and the entry's list, possibly empty, otherwise. A choice that names keys but **only** keys the hero no
longer knows — every one retired by a grid re-authoring — still falls back to the auto-fill: that is
not the player deciding to go unarmed, and an old save must not send someone in empty-handed. Mid-run
nothing changes: a spell the run holds still cannot be put away (`ToggleMidRun`).

**A charge spent is gone until the party rests.** `RefillCharges` runs on the **first floor of a run**
(`RefillsOnLevelStart`) and in a **refuge** (`RoomKind.Rest`, via `RoomActionUI.ApplyRest`) — not per
level, not per fight.

It used to run at the start of every combat, and that single line was the game's difficulty: with
three heroes at four slots each, the party walked into every room with a dozen casts *including two
free Heals*, so a floor's damage could never accumulate. A whole run could be cleared without the
party's health trending downward — measured, after a full playthrough reported as "a breeze": 63
simulated encounters, win rate 1.00 on every one, worst room in the game ending at 70% health. See
`docs/BALANCING.md` §5f.

Two consequences worth holding on to:

- **The refuge is the refill**, and it is deliberately the *same* one-shot room that heals the party.
  Draw used to be the in-run refill, and removing it left magic a strictly finite run allowance with
  no way back at all. Hanging the top-up on the refuge keeps it a place the player has to find and
  spend rather than a rule about levels, and puts charges in direct competition with health.
- **The closed-form balance model got more accurate for free.** `BalanceMath` deliberately prices
  basic attacks only; with magic finite, basic attacks really are the mainstay, so the run curve is no
  longer measuring a different game.

## Summons (`Cards/Summons/`) — docs/plans/SPECIALIZATION.md §4b

- **Once per level, until it falls** *(owner, 2026-11-08)*. Every summon has `BaseCharges` 1 and no grid sells
  another (`SummonCharge` nodes are gone from every grid, the enum member stays for serialization); a run
  ("level" on screen) gives one use, refuges refill nothing. Every unit-building summon (`ReplaceParty`,
  `JoinParty`, squad troops) is authored at `TurnsActive` = **`SummonOps.UntilDefeated` (99)**: it stays until
  it falls, is dismissed or the fight ends, and `Describe` says "stays until it falls". The old nodes kept
  their place and price: a unit summon's **+1 turn** node became **+health** (`SummonPower`, the size of its
  existing power node) and its **+1 charge** node **+25% damage** (`SummonDamage`); a special attack's
  **+1 charge** became a second power node (the Murder of Crows, with none, a second +1 turn). The grid
  says what a `SummonPower` node grows in plain words (playtest 4 finding 23,
  `SphereGridPresenter.SummonPowerLine`): a unit summon's health as a share of the summoner's
  (`grid.payload.summon-health`), a special attack's first effect (or party effect) by kind - "Quake
  hits 4 harder", "heals 10% more of max health" (`grid.payload.summon-power.*`). `SummonContentTests`
  guards all of it.
- **Signatures recharge** *(owner, 2026-11-08)*: `SummonSO.SignatureCooldown` (default 3, 0 = once per
  summoning) - used on arrival it is back on the summon's 4th own turn. `SummonStay.TurnsUntilSignature`
  drives the greyed "★ Quake (2)" row (`room.command.signature-wait`); the simulator shares `SummonStay`, so it
  re-casts on the same clock. **Every unit summon also got one more move** (Claude's drafts, approved by the
  owner): Golem Boulder Toss, Seraph Wings of Mercy, Archon Dawnward, Exatrix Dread Howl, Dark Twin Smoke
  Step, Ifrit Flame Mantle + a Claw attack, Succubus Life Kiss, Grey Fang Pack Howl, Watcher Unmake,
  Writhing Spawn Feed (`Summons/Abilities/`, icons borrowed from related abilities). **Which move a unit
  summon uses is one pure rule, `SummonMovePolicy.Pick`** (2026-11-13), played by the bot and the balance
  simulator alike: Signature when ready, else a mend at 45% health or under, a buff/debuff not used in its
  last 3 turns, a damaging move (the all-enemies one against several), else Attack. Until then the simulator
  played Signature and Attack only and priced the moves at nothing.
- **`SummonSO`** (`SO/Summon`): key, name, creature `Sprite` + optional `AnimationFrames`, `Kind`
  (`SpecialAttack`, `ReplaceParty` and **`JoinParty`**, all built), `TargetType`,
  `Effects` (ordinary `SpellEffect`s), `BaseCharges` and `Facing` — art is drawn facing right (the
  enemies); `Party` mirrors it and turns the lurch toward the heroes, for a summon that buffs or heals
  (the Bloodfang Boar). **`Resources/SummonCatalog.asset`** resolves
  keys; `SummonContentTests` fails on an unlisted asset, a node naming an unknown summon, an upgrade
  for a summon its grid never teaches, or a summon no grid teaches.
- **Learned from the grid, never from a loadout.** `SphereNodeKind.Summon` teaches `GrantedSummonKey`;
  `SummonPower` / `SummonDuration` / `SummonCharge` add `SummonAmount` to it
  (`SphereGridOps.SummonsForNodes` → `SummonGrant`). **Always carried** — no ability slot.
- **`SummonOps`** folds the grant into copies of the effects and builds a throwaway, tagless,
  `summon:`-keyed `MagicSO` so it resolves through the same `EffectResolver` with no combo and no
  Forge bonus. **`SummonState`** (`DungeonManager.Summons`) holds charges on the ability economy: full
  at run start and **not** refilled at refuges (owner, 2026-11-04: too strong), carried in `Run.json` / the dungeon save. **`Run.json` is merged
  per hero after the opening floor** (`SummonState.MergeSaveData`): overwriting it dropped a benched
  hero's entry, and `Restore` starts a hero it cannot find at full, so sitting one floor out refilled
  the summon. `SummonSlot.IsImplemented` still gates on the kind, so a kind added later greys the
  command rather than spending a charge on nothing.
- **Combat:** the **Summon** command (the one exception to "the menu does not grow") appears only for a
  hero who knows a summon, greys out when spent or **Silenced**, and uses the turn.
  `CombatManager.ExecuteSummonAction` → `SummonPresenter` (creature on stage ~3.5 s, animation,
  lurch + roar) + the `summon-banner` UI → effects. **The command always opens the summon picker**
  (`MagicSelectionUI.ShowSummonList`), **even for one summon** *(owner, 2026-10-04, like FFX — the
  same rule as the Ultra list)*: the footer says what it does before a run's charge is spent.
- **The party-replacing kind (`ReplaceParty`, the Cairn Golem).** Extra `SummonSO` fields:
  `StatPercents` (a `StatBlock` of percentages of the summoner's base + gear stats), `TurnsActive`,
  `Actions` + one `Signature` (ordinary `MagicSO`s), `CopySummonerResistances`. `SummonOps.StatsFor`
  builds the snapshot (no combat buffs, no afflictions, `SummonPower` adds **HP-ratio points**),
  `TurnsFor` the stay; `SummonStay` counts its own turns (the immediate arrival turn is turn 1, a
  Frozen turn counts), the once-per-summoning Signature and why it left. Live: `Combat/SummonUnit`
  (a MonoBehaviour so the HP bar, flash and lunge work unchanged), and in `CombatManager` —
  `HeroSideUnits()` is **the one** answer to "who are the heroes" (enemy planning, AoE, random
  targets, telegraph markers, the defeat check); arrival suspends the party on the `TurnManager`,
  inserts the summon to act next and **re-aims every stored `ChargeTarget`** at it; its death, turns
  running out, Dismiss or victory call `EndSummon`, which resumes the party at its frozen counters.
  **Overkill is swallowed** by construction — nothing can target the party while it is out. No Flee
  (`CanFlee`). Its abilities resolve on the Boar's path: no Forge bonus, no tags, no combos.
  Presentation: the party is **hidden** (`CombatStage.HideParty`, `UnitHealthBar.Hidden`), the
  summon gets the Boar's intro then strides into the hero column (`SummonPresenter.Arrive`), and
  `SummonSO.ArrivalSound` is an optional clip. The sim mirrors it with `SimUnit.FromSummon` +
  `SimReplacement`, summoning when an enemy winds up (or at once when nothing in the room
  telegraphs), Signature first then Attack. `SummonReplacementTests` covers both halves.
- **A power upgrade raises the first effect only** *(2026-09-30)*. `SummonOps.EffectsFor` adds
  `SummonGrant.PowerBonus` to `Effects[0]` - the headline a power node is priced against - and a
  duration upgrade to every timed effect. Effects read `Power` in different units: before this the
  Dawn Stag's +10 for its 40% heal would also have turned a 3-a-turn regeneration into 13. **Author
  the effect the power node is meant to raise first.**
- **Threat** *(2026-09-30)*. `SummonSO.ThreatMultiplier` / `BonusThreat` are an ability's threat
  settings for the summoning itself, credited by `CombatManager` around the Summon action like any
  other (damage and healing it caused, plus the bonus). That is how the **Aegis Lion** taunts: 60 flat
  threat to the summoner, which biases the rest of the fight toward them and never guarantees it
  (`ThreatTable`). A party-replacing summon's own abilities carry their own `MagicSO` settings.
  **The balance model still targets evenly** (§11's open follow-up), so a taunt's value is invisible
  to it: the model sees only the Lion's Endurance.
- **The authored summons** (all learned one step past a branch tip, 410 / 475 / 540 / 615 XP like the
  Warrior's, a Void Shard price on the summon and the charge node):

  | hero | branch | summon | kind | does |
  |---|---|---|---|---|
  | Warrior | B (damage) | **Bloodfang Boar** | special attack | every enemy **bleeds** (2 + STR, 3 turns); the party gets +50% own Strength for 3 turns (`PartyEffects`, which the power node grows) |
  | Warrior | A (defence) | **Cairn Golem** | replaces the party | a wall: 250% HP, Quake (damage + Slow) |
  | Paladin | A (Divine Protection, Ward) | **Aegis Lion** | special attack | the Paladin: +50% own Endurance for 3 turns, and **+60 threat**; the party gets a 10% barrier for 3 turns |
  | Paladin | B (Smite, Consecrate) | **Judgement Seraph** | replaces the party | a **hitter**: 120% HP, 180% STR, 70% END; Radiant Cut (Holy, one enemy) + Judgement (Holy, all) |
  | Paladin | C (Heal, Renew) | **Dawn Stag** | special attack | every hero healed 40% of their health, then regenerates 3 a turn for 3 turns |
  | Ranger | A (Poison Dart, Volley) | **Galewing** | special attack | a hawk: 2 hits of the Ranger's Agility on every enemy, then -3 Endurance for 2 turns |
  | Ranger | B (Snare, Hush) | **Exatrix** | replaces the party | a shade, medium: 150% HP, 130% AGI; her Attack is **Rend** (damage + turn delay), Signature **Nightfall** (damage + Agility cut, all) |
  | Mage | A (storm) | **Qyraxis** | special attack | a lightning bird: 2 Lightning hits (2 + INT) on every enemy, then -3 Agility for 2 turns |
  | Mage | B (frost) | **Glacius** | special attack | a frost bear: one claw (5 + INT Ice) at a **picked enemy** that lays **Ice** (Water then sets off Freeze), and a **barrier of 5% of health** on the whole party - its power node grows the barrier (`PowerRaisesPartyEffects`); the claw also **Slows** its target for 2 turns |
  | Mage | C (fire) | **Ifrit** | replaces the party | 150% HP, 300% STR; plain Attack + **Ifrit's Flame** (Fire + Burn); no Signature - its big move is **Hellfire** (10 + INT Fire, all) cast as it leaves, fallen, dismissed or out of turns (`PartingAbility`) |
- **Every special attack has a second half** *(2026-11-28, playtest finding 9, `BALANCING_HISTORY.md` §5bg)*: the owner's
  vision half plus an extra on the other side, so a once-per-level button weighs something next to a replacer. The rows
  above carry the Warrior's, Paladin's and Mage's; the rest: **Phoenix** Fire + Burn on every enemy before it revives and
  heals; **Guardian Angel** heals one picked hero to full (`SingleAlly`, the list asks) before its barrier and Endurance;
  **Golden Ferret** Hastes the party (+3, first, so its power node grows it, +2 a node) as well as Luck; **Murder of Crows**
  pecks (1 + AGI) every enemy it blinds; **Abyssal Nightmare** adds a Shadow hit (1 + INT). Some are situational on
  purpose (owner: summons are not all compared equally). Where the vision half moved to `PartyEffects`,
  `PowerRaisesPartyEffects` keeps its power node growing the same number.
- **The ally kind (`JoinParty`, the Warlock's Imp and Succubus — 2026-10-04).** The same unit as a
  replacement (`SummonUnit`, `StatPercents`, `TurnsActive`, `AttackAbility`, `Signature`, its own menu),
  but it fights **beside** the party: `CombatManager._allies`, placed by `CombatStage.PlaceAllies` in a
  vanguard column in front of the heroes (`HeroFormation.AllyLayout`, at a hero's 1.5 scale — its art
  is hero-sized, 32 px at PPU 32). It joins `HeroSideUnits()` — enemy planning, AoE, heals, threat —
  but **not** `HasAliveHeroes`: an ally alone is not a party. **One of each kind per summoner** (since 2026-10-05,
  `AllyOf(summoner, summon)`): calling the same summon again sends the first home, a different one joins
  beside it. Three optional fields extend a summon: `RandomTargetEffects` (a special attack's extra half
  that lands on one random target - the Abyssal Nightmare's Silence), `RotateActions` (the Attack row
  cycles through `Actions`, one per turn, labelled by the ability's name - the Blood Idol's rites) and
  `SummonerHealthCostPercent` (a blood price, paid as it answers, refused when it would kill -
  `SummonOps.HealthCost`/`CanAfford`, shown in the summon list). It arrives with the replacement's animation and acts next (turn 1 of its stay). It
  leaves (`EndAlly`) when its health or turns run out, on Dismiss, **when its summoner falls**
  (`HandleHeroDeath` → `EndAlliesOf`), when a `ReplaceParty` summon arrives (a replacement fights
  alone), and at the end of the fight. A summon ability aimed at `AllAllies` now reaches the whole hero
  side (`SummonAbilityTargets`). When one leaves, the rest glide to close the column
  (`PlaceAllies(..., arriving)`). The sim mirrors it in **`Balance/SimAllies`** (pure, tested
  directly): called for any ally summon its summoner has not got out, plays Signature then Attack, enemies pick from
  heroes + allies, party-wide heals and buffs reach them, and `AfterTurn` runs on **every** turn path —
  a summoner killed by a start-of-turn tick takes their ally that same turn.
- **Squads (the Demon Army — 2026-10-04).** A `ReplaceParty` summon with `SquadTiers` brings
  several troops instead of being the unit: `SummonOps.SquadFor` = `SquadSize` + `SummonSize` nodes
  (capped at `MaxSquadSize`, 4 — the hero side has four slots), all of the weakest tier, then each
  `SummonPromote` raises the weakest troop one tier, front rank first. Each troop is its own `SummonSO`
  (stats as ratios of the summoner's, Attack, Signature once per troop) on the **squad's** stay
  (`SummonUnit.Create(troop, grant, summoner, turns)`); a `SummonPower` node adds HP-ratio points to
  every troop. `CombatManager._squad` replaced the single `_summon` — a Golem is a squad of one. Troops
  stand in the hero formation (`CombatStage.PlaceSquad`, hero scale), rise together (only the first
  roars), the front troop acts at once and the rest join the clock; one that falls or runs out of
  turns leaves alone (`LeaveSquad`), the last one out brings the party back (`EndSummon`), and
  **Dismiss sends the whole squad home**. The sim's `SimSquad` mirrors it. Troops are in the summon
  catalog; `SummonContentTests` counts them as taught through their squad.
- **The Cleric's effects** *(2026-10-10)*. Three `SpellEffectType`s, one target type, one buff and a
  field, all appended: **`Revive`** (`ReviveEffectExecutor`: a fallen hero stands up at `Power`% of
  max health through `HealthOps` with `HealthCause.Revive`, then `UnitRevived` goes out and the fight's
  owner puts them back on the clock - `CombatManager.HandleRevived`, the simulator's subscription. A
  single-target cast aims at **`MagicTargetType.FallenAlly`** (the picker lists `GetFallenHeroes`, the
  row greys "nobody fallen"); a party-wide cast revives everyone in `EffectResolver.FallenAllies`.
  **Only heroes who fell in this fight** can be reached - one down from an earlier room is off the
  stage). **`Cure`** (`CombatBuffTracker.CureDebuffs`: curable statuses and stat cuts, `Power` of them
  or all at 0). **`Execute`** (destroys a target at or under `Power`% health, of
  `SpellEffect.BonusVsTrait` if set, never a boss). **`SpellEffect.BonusVsTrait` + `BonusPercent`**
  grow a Damage effect's raw hit against that kind (Purge doubles on Undead). **`BuffType.Barrier`**
  puts points on `CombatEvents.Barriers` (`Combat/BarrierTable`), soaked in `HealthOps.Damage` before
  the bar - hits, casts and ticks, never prices; authored with `PercentOfMaxHealth` it is that share of
  each target's own bar. The simulator casts a Revive first whenever someone fell. The undead
  are the Catacombs set (Enemies guide), where Purge doubles and Miracle of Righteousness executes. A
  revive never reaches a hero given to a Sacrifice (`CombatEvents.Sacrificed` - gone, not fallen), and a
  revived hero stands up clean (`CombatBuffTracker.ClearUnit`, `BarrierTable.Clear`, Momentum reset).
  **Picking one ally works everywhere the player aims** *(2026-10-10)*: an ability (`FallenAlly` /
  `SingleAlly`), an **Ultra** (`UltraOps.NeedsTarget` now covers a Strike at one ally or one fallen ally -
  the Ultra list asks "Revive whom?" through `CombatManager.UltraTargets`, the same step a Sacrifice uses),
  a **special-attack summon** (`SummonOps.NeedsTarget`, the summon list asks, dimmed "nobody fallen"), and a
  **party-replacing summon's ability** (a hero revived while the party is replaced waits off the stage and
  returns with it). Enemies cannot revive: a fallen enemy is paid out and removed (`EnemyMagicPlan`).
  **The Revive Potion** *(2026-12-06)* shares the stand-up step: `ReviveEffectExecutor.StandUp` (clean, bar
  set through `HealthOps`, `UnitRevived` raised) is called by the effect, by the fight's Item command
  (`CombatManager.DrinkRevive`, aimed through `GetFallenHeroes`, the item row greys "nobody fallen") and by
  the walking party's potion window (no fight, so no trackers or event).
- **The Paladin's Divine Intervention** *(2026-10-10)*: two effect types. **`Intercept`** - the caster
  covers each ally target (`GuardTable.Cover`: single-target blows land on the caster until the caster's
  next turn) and takes `Power`% less from every hit for a turn. **`Retaliate`** - arms
  `CombatEvents.Retaliations` with a strike (`Power` + `ScalingStat` as `DamageType`), fired once by
  `RetaliationTracker` at the first enemy whose blow lands on (or is soaked by) the bearer before its next
  turn, as a reaction (`HealthOps.ReactionScope`, raised as `ReactionResolved` "Retribution"). Built per
  fight in `CombatManager` and the simulator. The ally picker never offers the caster for an Ultra
  that intercepts (`UltraOps.ProtectsOthers`; the sim's `ChosenAlly(..., notSelf)` agrees). **Since 2026-11-21 Divine Intervention covers the whole party** (owner: too weak on one ally): `TargetType` AllAllies, so no picker; the executor skips the caster, who braces and strikes back. The owner asked for "the next physical hit"; a cover takes
  every single-target blow, physical or magic, until the Paladin acts again - a first draft. **On screen** (2026-11-22): a redirected blow flares a gold shield on him (`SpellVfx.Covered`), and Retribution is a reaction with `ReactionResolved.Strikes` set, which `CombatManager` queues instead of floating at once: `PlayStrikeBacks` (end of every blow, and after every action before deaths resolve) waits out his flinch, lunges him at the attacker, then presents the hit, with the attacker's plate held at its pre-strike health (`HealthDisplay.HoldAt`) until then.
- **Ultras (`Cards/Ultras/`, COMBAT_DEPTH §13 — 2026-10-04).** `UltraSO` (`Resources/UltraCatalog`),
  taught by `SphereNodeKind.Ultra`, used from the **Ultra** command once the hero's gauge is full.
  **The command always opens the Ultra list** (`MagicSelectionUI.ShowUltraList`, via
  `CombatManager.RequestUltraList`) **even for one** — the owner's call, like FFX's Overdrive menu:
  the footer says what it does before the gauge is spent.
  **The gauge** (`UltraOps`, reworked 2026-10-30): per hero, **kept for the run** -
  `UltraGaugeState` on `DungeonManager.UltraGauges`, carried in `Run.json` (merged per hero like
  summon charges) and the dungeon save, empty on a run's first floor; `CombatManager` reads it when a
  fight opens and writes every change back (`SetUltraGauge`). It fills on **damage taken, damage dealt
  and healing done**, one rule for every hero (the Mage's MultiCast stays on Focus): `UltraOps.Credit`
  turns each `HealthChange` into weighted health for the hero hit (`TakenWeight` 0.75 since 2026-11-21, was 1: a tanking Warrior filled it every fight and Flurry came round too often; a blood price
  included) and the hero who caused it (`DealtWeight` 0.5 on the other side, `HealedWeight` 1 on their
  own); forms, potions, Sacrifices and clamps fill nothing. `UpdateUltraGauges` settles it once per
  turn against the hero's max health: `FillShare` (60%) of the bar in weighted health fills it. Using
  an Ultra empties it, and what that Ultra itself dealt is dropped. A fallen hero keeps their gauge
  and gains nothing. Measured 2026-10-30: about one Ultra per fight for the whole party across the
  campaign's floors - a full gauge every 2-3 fights per hero on the two-hero Threshold, 3-4 later.
  **The starting Ultra is free** (owner, 2026-10-30): one `UnlockedByDefault` Ultra node per hero
  hangs off the signature node; the rest stay bought on their branches. One kind, **`Transform`**
  (Demon Form): for `Turns` of the hero's turns after the one it is used on, `MaxHealthPercent` more
  health **keeping the share filled** both ways (`UltraOps.KeepShare`), basic Attack in
  `AttackDamageType`, the form's `Abilities` **appended after the real slots** on the Ability list
  (`MagicSlot.Unlimited`, "∞" — an index past the hero's slots, so `TryCast` spends nothing), and its
  `FormFrames` on the hero. It ends early when the hero falls and at the end of the fight. Ultra
  abilities are like summon abilities — never on a grid or in `MagicCatalog`
  (`UltraOps.AbilityKeys`, excluded by the content tests and the balance collector).
  **A second kind, `Strike`** (2026-10-04): `Effects` on `TargetType`, resolved once through a
  cached tagless `ultra:`-keyed castable (`UltraOps.CastableFor`) - a summon's special attack in
  Ultra form. The Ultra list has no target picker, so a single-enemy Strike hits the weakest enemy.
  The Warlock's **Rain of Fire** and **Soul Harvest** are Strikes. A Strike may land **several times** (`UltraSO.Hits`), each hit picking its
  targets again from whoever stands (`UltraOps.StrikeTargets`, shared with the sim), and with
  `RandomTargets` a single-enemy Strike picks a random enemy per hit instead of the weakest - the
  Warrior's **Flurry** (4 hits, branch B). **A Strike can leap and slam** (2026-11-21, Earthsplitter): with `UltraSO.LeapSlamFrames` (wind-up, swing, slam, hold) the hero jumps to the arena's middle (`CombatStage.CenterX`), lands in the slam pose while `ImpactFrames` play at their feet, the hits resolve, then they jump home (`CombatManager.LeapAndSlam` / `LeapHome`). Art: `Heroes/warrior-slam.png` (48x48, PixelLab animate_image) and `Ultras/earthsplitter-slam.png` (PixelLab VFX workbench, effect "Earthsplitter Slam"); `Sandbox/Earthsplitter.asset` shows it. The Paladin's **Divine Intervention** uses the same leap (2026-11-22, playtest: show him stepping in): `Heroes/paladin-intercept.png` (guard pose) and `Ultras/divine-intervention-landing.png` (a gold pillar and ring; a tall effect's ground point sits at the frame's centre, since the impact is centred on the feet); `Sandbox/PaladinKit.asset`. **Any Ultra can wind up** (2026-11-21, the Mage's MultiCast): `UltraSO.WindUpFrames` is a pose played once and held while `WindUpEffectFrames` play at the hero's feet (pivot = the ground point), for `WindUpSeconds` (1.2), before it goes off (`CombatManager.PlayWindUp`, called from `ExecuteMultiCast`). Art: `Heroes/mage-multicast.png`, `Ultras/multicast-charge.png` (PixelLab effect "MultiCast Charge"); `Sandbox/MeleeAndMultiCast.asset`. Each hit is shown by `UltraSO.Delivery` + `HitIcon` + `HitArtAngle`, copied onto the castable (2026-11-04: Flurry slashes with Slash's art as a Strike, Rain of Arrows flies Aimed Shot's arrow; with no `HitIcon` a hit is the plain bolt). His **Take Cover** (branch A) is a Strike on the party
  of `BuffType.Guarded` 30 for 1 turn: a resistance to **every** element, Normal included
  (`CombatBuffTracker.ApplyResistanceToAll`), so every damage path that already passes
  `GetResistanceBonus` cuts the hit with no new plumbing; a gold shield on the HP bar. **The balance sim models Ultras**
  (`Balance/SimUltras`, same `UltraOps.Credit` rule off the fight's stream): the gauge lives on the
  hero (`SimUnit.UltraGauge`), so a floor carries it from room to room (each floor still starts it
  empty); policy = use the first Ultra the turn the gauge is full; while transformed, cast the form's
  damaging ability every turn; forms come off between rooms. `FloorOutcome.AverageUltrasUsed` counts
  them.
  **A third kind, `Sacrifice`** (the Cultist): the Ultra takes a target (`UltraOps.NeedsTarget` - the
  list opens a "Sacrifice whom?" picker, `CombatManager.SacrificeTargets`, never offering the last
  hero standing). The hero falls for the floor and `UltraSO.Creature` rises in their spot, built off
  *their* stats (`SummonUnit.Create(creature, null, victim, ...)`), its Attack picked from
  `UltraSO.StatAbilities` by their highest stat (`UltraOps.PickStatAbility`, held on the unit via
  `SummonUnit.OverrideAttack` / `AttackAbility`). It is a **stand-in**, and its role is the list it is
  in (`CombatManager._standIns`, beside the guests in `_allies`), not a flag: not bound to a summoner,
  not re-laid-out with the ally column, Skip instead of Dismiss (`CombatManager.CanDismiss`), and it
  steps out *with* the party when a replacement summon arrives (`CombatStage.HideUnits`). The victim
  falls through `HealthOps.Set` and `ResolveDeaths`, credited to the Cultist. The defeat check stays
  heroes-only. Sim: `SimAllies.ArriveStandIn` (guests and stand-ins in two lists there too), policy in
  `SimUltras.SacrificeVictim`.
  **A fourth kind, `Mount`** (the Tinkerer's mechs, 2026-10-07): `UltraSO.Mech` (a `JoinParty`
  `SummonSO`) is assembled where the hero stands and she climbs in - she is hidden (sprite and bar,
  `CombatManager.SetRiderShown`) and the mech plays `SummonSO.MountedFrames`, the mech with her drawn
  aboard. It is one of `_allies` (its own menu, enemies may hit it, it goes when she falls) and is
  also in `CombatManager._mounts`, which changes three things: it **takes every blow aimed at her**
  (`CombatEvents.Guards`, see the Combat guide), it **acts at once and then straight after each of her
  turns** (`TurnManager.Follow` - no clock of its own), and it has **no turn limit** (it stays until it
  breaks or the fight ends; using the Ultra again rebuilds it). It is kept out of the vanguard column
  (`ColumnAllies`). **A party-replacing summon replaces it too** (owner): it steps out with the party
  through `HideUnits`, frozen behind her suspended clock, and comes back ridden; other guests are sent
  home as before. Sim: `SimAllies.ArriveMount` / `MountOf`, `DismissAll` skips mechs, and
  `SimUltras.Ready` holds the gauge while she already rides.
- **Ultra presentation** *(playtest 2026-11-22: most Ultras had no flair beside Divine Intervention and
  Earthsplitter)*. Every Ultra now has its own look, all data on `UltraSO`: `FlashColor` (the screen
  flash; transparent keeps the old crimson), `TargetFrames` (drawn frames played once on every target
  of the first hit, `TargetFramesLead` before it lands, on the feet or `TargetFramesCentred`, over or
  `TargetFramesBehind` the unit - through `SpellVfx.Overlay`, sized to the unit) and a wind-up circle
  (`WindUpEffectFrames`, now played before a Strike and a Transform too, not only MultiCast). Two new
  deliveries: **`Fall`** drops the hit art from above (`ImpactFrames` burst where each lands - Rain of
  Fire, Rain of Arrows, Pin Down) and **`Drain`** pulls `MagicSO.TravelArt` (a soul wisp) out of each
  target back into the caster (Soul Feast, Siphon Soul, Drain Life, Soul Harvest). A Ground delivery with
  no frames lands the hits together with nothing flying (Judgement Day and Miracle of Righteousness, whose
  look is their target frames). The art is PixelLab VFX-workbench presets recoloured (`Sprites/Ultras/
  ultra-*.png`, `sigil-*.png`, each frame pivoted on the effect's ground point), first drafts the owner
  will adjust after playtesting. **Demon Form** (`FormWaivesBloodPrices`, `FormOnlyBloodAbilities`): every
  blood price is 0 while it lasts (`IBloodPriceWaiver`, read in `SpellPower.ResolveHealthCost`, so the
  quote and the charge agree) and the Ability list keeps only the hero's health-cost abilities plus the
  form's own, Chaos Bolt and **Abyssal Wave** (Shadow, all enemies, Burst), and the Summon command greys "In form" (`FormBlocksSummons`; items stay open, owner). The hidden slots are passed as
  empty so every real slot keeps its index. The Warlock acts again at once after taking it
  (`TurnManager.ActsNext`). A stunned turn counts as one of the form's turns (owner: fine). **Soul Harvest**,
  the Ultra, is now clearly above Soul Feast, the spell it mirrored: 8 + INT Shadow on every enemy, 60% drained
  to the whole party (was 4 + INT and 50% to the Warlock alone, weaker than the spell's 35% to everyone).
- **Squad entrance** *(2026-11-22)*: a squad comes through `SummonSO.PortalFrames` (the Demon Army's hell
  gate) one troop after another, each leaping to its spot (`SummonPresenter.ArriveSquad`); they used to
  rise together at the centre and overlap. The Imp's area attack is **Ember Spray** now (key
  `ImpHellfire` kept), and its icon an ember rather than the Imp itself.
- **The Mage's summon fields** *(2026-10-10)*: `SummonSO.PartyEffects` (a special attack's second half on
  the summoner's whole side, `SummonOps.BuildPartyCastable`) + `PowerRaisesPartyEffects`; `SummonSO.Tags`
  (a special attack with `UsesTags` lays them and may set off a combo, live and in the sim); a
  **single-enemy special attack asks for its target** (`SummonOps.NeedsTarget`, the summon list's enemy
  picker, weakest enemy as the fallback); and `SummonSO.PartingAbility`, cast at the enemies by a unit
  summon as it leaves while any stand (`CombatManager.QueueParting`/`ResolveParting`, before the turn
  closes; the sim's `AfterReplacementTurn`; not for `JoinParty` in the sim yet). `SummonContentTests`
  accepts a parting blow in place of a Signature. **A parting summon holds the stage until its blow has
  landed** (owner, playtest 2026-11-04: Hellfire went by too fast to see): `QueueParting` tells its caller
  not to send it off, `ResolveParting` names the blow over it, plays `SummonSO.PartingFrames` once and
  holds them (`PartingSeconds`, 1.1 s; Ifrit's are a PixelLab eruption, `Ifrit_parting_0..6`), lands the
  blow, then runs `SummonPresenter.Depart`. A party it replaced steps back in only after that
  (`_restorePartyAfterParting`). **Hellfire erupts on the enemies** (owner, same playtest: no fire on them):
  `MagicSO.ImpactFrames` are drawn frames that `EffectPresenter` raises on every target hit at once,
  through `SpellVfx.Erupt` (a column rising out of the floor, 1.5x the body, 12 fps, fading on its own),
  and the hits land together `EruptLands` in. It needs no caster and replaces the Delivery's effect, so
  any ability can use it. Hellfire's are a PixelLab flame loop, `Hellfire_fx_0..6`.
- **The Tinkerer's Auto Turret** *(2026-10-11)*: a `JoinParty` summon with **`SummonSO.ActsAlone`** - its turns need no orders: `CombatManager`'s loop skips `OnHeroTurnStarted` (no menu, so no Dismiss) and casts its `AttackAbility` at a random enemy. 50% of her health, 70% INT, 3 turns, 2 charges; `TurretShot` (2 + INT) carries a **dormant** Blind (0%) that the grid's **`SphereNodeKind.SummonApplyChance`** node (+35) wakes: `SummonGrant.ApplyChanceBonus` reaches its abilities through `SummonUnit : IAbilityUpgrades` (the sim's `SimUnit.FromSummon` fills `AbilityUpgrades`). The sim already plays allies without orders. `SummonContentTests` asks an acts-alone summon for an Attack instead of a Signature.
- **A summon's abilities can lay tags** *(2026-10-07)*: `SummonSO.UsesTags` makes
  `ExecuteSummonAbility` (and the sim's `TakeReplacementTurn`) pass the tag tracker and combo detector,
  and marks triggered combos discovered - so the Oil mech's oil and the Flamethrower mech's fire make
  **Ignite**. Off for every other summon, which still resolve tagless. A mech's Attack and Signature
  are listed by `UltraOps.AbilityKeys`, so they never count as a hero's magic.
- **A replacement's own Attack** *(2026-10-01)*: `SummonSO.AttackAbility` (optional, a single-enemy
  `MagicSO`) is what its Attack command does instead of the plain Strength swing. The row still says
  *Attack*, **Silence never closes it** (`ExecuteSummonAbility` exempts it), the sim swings it, and
  `SummonOps.AbilityKeys` lists it with the other summon abilities.
- **A summon's abilities are not a hero's magic.** They are `MagicSO` assets, so every "is this
  learnable?" check must leave them out through `SummonOps.AbilityKeys`: the balance collector, the
  catalog/grid tests, and `SummonContentTests.SummonAbilities_AreNeverAHerosMagic` (never on a grid,
  never in `MagicCatalog`, so never in the Forge). They live in `ScriptableObjects/Summons/Abilities/`.
- **Balance model:** simulated heroes carry summons (`SimSummonSlot`), the Adaptive/MagicFirst policy
  holds the charge for the floor's hardest room (`EncounterSimulator.PickSummonRoom`), and each
  finale's frontier also has one sweep **per summon** (`FloorFrontier.BySummon`) in which that summon's learners beeline to it
  (`SphereGridOps.BeelineThenGreedy`). Materials are not priced there.

## Equip / Cast

- **EquippedMagicState**: per-hero fixed set of `MagicSlot { MagicSO Magic; int Charges; int MaxCharges }`. Owned by `DungeonManager.MagicState`.
  - `SeedFromLoadout(heroes, chosenFor, resolve)` — fills each hero's slots from their chosen loadout resolved against what their grid teaches, at the charges the granting node authored. Called at **run start**, for a single hero on the mid-run rescue path, and for **every fielded hero on each later floor and each resume** (2026-10-02), so a spell learned or a slot bought between floors fills the empty slot at full charges instead of the hub saying "Carried" over a 0/0 slot. Never overwrites a slot that already holds something, and skips a key the catalog cannot resolve rather than throwing.
  - `TryCast(heroKey, slotIndex)` — spends a charge (returns false if empty/no charges).
  - `RefillCharges()` — refills all slots to max. Run start (`RefillsOnLevelStart`) and refuges, nowhere else.
  - `HasAnyCastable`, `GetSlots`, `AddHero`, `GetSaveData`/`Restore` (in-run charge state, persisted via `MagicSlotSaveData`).
  - Slot count is **per hero**: `DefaultSlotCount` (2) + that hero's activated `MagicSlot` nodes (`Hero.BonusMagicSlots`).
  - **Gone with Draw:** `DrawInto` (nothing puts magic in a slot mid-run any more), `FirstEmptySlot` (it existed for the draw-placement picker), and `Merge` (the cross-run slot merge — see Persistence).
- **Flow** (in `CombatManager`, see the Rooms guide): a hero turn offers Attack / **Magic** / Item / Inspect / Skip.
  - **Magic (cast)** → pick a charged slot → pick target(s) → resolves through the shared effect engine, then spends one charge.
  - There is **no acquisition verb left in combat**. That is the accepted bill of §9b, and it is why `docs/plans/COMBAT_DEPTH.md` §10 (Defend) is the most urgent backlog item: it is the turn-economy decision Draw used to supply.
- **Enemies cast from their own spell list.** `EnemySO.Spells` (was `DrawableMagics`) is purely the monster's repertoire now, reached by a `CastMagic` action on its `EnemyBehaviorSO` and resolved through this same `EffectResolver`. It spends **no** charges, applies **no** upgrade bonus or level (so `UnlockLevel > 0` effects are skipped), and passes **no** tag tracker or combo detector. See `Assets/Scripts/Enemies/CLAUDE.md`.

## Discovery & upgrades

- **Discovery** is permanent (stored in `Meta.json` via `MetaProgressManager`, survives death). A magic is discovered the first time **some hero learns it on their sphere grid** (`SphereGridUI.OnActivate` → `MarkMagicDiscovered`); a combo the first time it **triggers** (`EffectResolver.ApplyCombo` records the key in `EffectResult.TriggeredComboKeys`, and `CombatManager` marks each discovered after a cast). Drives the Forge collection grid.

  The trigger used to be *drawing* the magic, and the record did double duty: it also masked entries on the Bestiary and in the Draw picker. Those two questions came apart when Draw went. This record means **"the player owns this spell"** and gates the Forge; what an enemy has been *seen to cast* is `BestiaryEntry.ObservedSpellKeys`, kept per enemy — see the Enemies guide. Keeping them separate is what keeps the Forge's collection to spells the player can actually cast.
- **`MagicComboCatalog`** (mirrors `MagicCatalog`): the single source of truth for the combo list, scene-wired in **both** scenes. `CombatManager` builds its `ComboDetector` from it (falling back to the serialized `_cardCombos`); the hub Forge lists combos from it. **Edit `_allCombos` on `Assets/Prefabs/MagicComboCatalog.prefab`, not on a scene instance** — same trap as `MagicCatalog`, and it bit the same way: the list shipped with **Freeze twice and Infection missing**, so the Forge showed a duplicate tile and *Infection could never fire in combat at all*. A missing combo is silent, because `ComboDetector` simply never matches it. `MagicComboCatalogTests` now fails on a duplicate, a gap, an empty slot or a key clash.
- **Level-gated effects:** each `SpellEffect` has an `UnlockLevel` (0 = always). `ApplyCombo` skips a combo's bonus effects above the combo's upgrade level (level supplied via a `comboLevelLookup` delegate so the resolver stays unit-testable) and folds in the flat power bonus. `EffectResolver.Execute` still takes a magic upgrade level and bonus, but **every hero cast passes 0 since 2026-10-06**: the Forge no longer upgrades abilities (`docs/plans/HUB.md` §3c — Essence is the revisit currency and an ability grows on the sphere grid), so an **ability** effect with `UnlockLevel > 0` never fires. Combo upgrades are the Forge's only upgrade — see the Progression guide.

## Effect engine (untouched by the Draw removal — reused verbatim)

- **EffectResolver** (was `CardEffectCalculator`): executes a `SpellcastAction { MagicSO Magic; caster; targets }` via the strategy pattern (`IEffectExecutor` per `SpellEffectType`). Handles combo detection and combo bonus effects. `Execute(..., powerBonus)` folds the meta magic-upgrade bonus into a *copy* of each Damage/Heal effect (Buff/Debuff power unaffected; `MagicSO` never mutated). A trailing **`powerScale`** multiplies that same copy's Power, applied after the bonus: it is 1 for every hero cast and exists for **enemy** casts, whose spells scale with their level's `EnemyTuning.Difficulty` (see the Enemies guide). Buff/Debuff power is left alone by both, because it is a stat delta rather than a damage number.
- **Combo system**: `MagicComboSO` (`RequiredTags` + `BonusEffects`), `ComboDetector`, `MagicTagTracker` (active tags on units with durations).
- **Buff system**: `CombatBuffTracker` (stat buffs + status effects with turn durations); `BuffType`; handlers under `Buffs/` via `BuffHandlerRegistry`.
- **Effects/**: `IEffectExecutor`, `EffectExecutorFactory`, `Damage/Heal/Buff/DebuffEffectExecutor`.
- **EffectResult** / **EffectPresenter**: floating-text presentation of a cast's results. **How a hit arrives is `MagicSO.Delivery`** *(2026-10-07)*: `Projectile` (default, 0 - every older asset keeps its bolt) flies the icon from the caster (Fireball, arrows, darts, shadow bolts); `Strike` draws the icon across the target where it stands, no flight (Slash, Cleave, Sunder, Backstab, Consecrate, Purge, and the melee summon/Ultra abilities). `Beam` (2026-11-02, the Floating Eye's laser) is a straight line from caster to target that lands at once, and `Burst` (Shockwave, asset `Screech`) swells the caster and sends rings out before every target is hit in the same moment; both are coloured by the first damage effect's element and skip the cast glow (`SpellVfx.Beam` / `SpellVfx.Burst`). **`Ground`** (2026-11-22, playtest: no projectiles on a quake) plays the ability's `ImpactFrames` flat at every target's feet at once (`SpellVfx.GroundImpact`, 2.6x the body's width, behind it) and the hits land together; an Ultra copies its own `ImpactFrames` onto the castable for it (Earthsplitter), and a special-attack summon takes `SummonSO.Delivery` / `ImpactFrames` (the Iron Charger). Summons default to Projectile, the plain bolt. Presentation only. A projectile turns to face where it flies, which assumes the art points **right**; **`MagicSO.ProjectileArtAngle`** says where it really points (Aimed Shot's arrow 45, Volley and Cinderstorm -90) and is subtracted. **Set it whenever an ability gets a new projectile icon** - an arrow drawn diagonally flies sideways otherwise. A killing hit plays its delivery and impact too - both used to be gated on `IsAlive`, and since damage is applied before presentation, a lethal cast showed nothing and the unit simply dropped.

## UI (`Cards/UI`)

- **MagicSelectionUI** (was `CardSelectionUI`): the in-combat picker, and now also the enemy knowledge page. Three panels: one lists the hero's equipped slots (name + charges) for casting; one picks a combat unit (cast target, attack target, or Inspect subject); and `#inspect-panel` is the **Inspect** page itself, rendered through `BestiaryPresenter`/`BestiaryLineView` (see the Enemies guide). Attack targeting also routes through this component. Inspect is the odd one out in that it **submits nothing** — it hands the turn straight back (see the Rooms guide), and its page is read-and-dismissed rather than cursor-navigated, so every confirm/cancel key closes it. Rows are a **cursor-driven selection list** styled like the command menu (`.cd-sel-row` + `▸`), navigable by keyboard/controller (Up/Down/Enter/Esc) — its panel root is made `focusable` only while a picker is open (see the focus-ownership invariant in the Rooms guide). **Single-target bypass:** with only one valid target, Cast/Attack skip the target picker and act directly (fewer clicks). **The list has a description footer** (`#list-desc`): the selected row's text, following the cursor and the mouse. For an ability it is `AbilityDescriber.Full(..., withDescription: false)` — **no flavour text in combat** (owner, 2026-10-07: in-combat text stays minimal; the authored `Description` shows on the hub screens), only lines generated from the effects: who it hits, damage/heal *before* defense with the caster's stat folded in, **the hero's raw Attack beside any damage** so the comparison the player is making is on screen, and each status with its duration (and a gloss for Frozen/Slow/Haste/Silenced, whose names do not say what they do). Generated rather than authored so it cannot drift from the spell; `AbilityDescriberTests` fails on any catalog spell that describes no effect. Items show their `Description`, summons `SummonOps.Describe`. *(The three-mode Draw flow — `DrawTarget` → `DrawChoice` → `DrawPlacement` — was deleted with the mechanic.)*
- **MagicForgeUI** (was `CardUpgradeUI`): the hub "Forge" — Abilities / Combos tabs on the inventory frame (2026-09-30): the *known* entries as a list, undiscovered ones folded into one count row, the chosen one's detail always beside it. **Only combos upgrade** (with Upgrade and the reason it is dimmed); the Abilities tab is a read-only collection since 2026-10-06. Effect text is **`AbilityDescriber.ForgeLine`** (no caster: it names the scaling stat, and previews the next level's number), so the Forge and the combat picker cannot word the same spell differently. See the Progression guide.
- **The loadout screen is not here.** Which known spells a hero carries is chosen on the hub **Inventory** screen's **Abilities** tab (`Items/UI/InventoryHubUI`), beside their gear — both are between-run equipment decisions. The tab shows the slots as pips, what is carried, and each ability's effect worked out for that hero; when the slots are full it says which pick a new one would put away (`MagicLoadoutOps.Toggle` drops the oldest). The Forge is a *collection*; the loadout is a *kit*.
- **Mid-run the hub shows the run's kit, not the loadout** (2026-10-02). `MagicLoadoutOps.RunKit(runEntry, known, chosen, slots)` is the next floor's slots: the run's own (`RunKitSource.Load`, which reads the paused floor's save when there is one and `Run.json` otherwise), spent charges and all, then loadout picks in the empty slots at full charges. It mirrors `Restore` + `SeedFromLoadout`. A spell the run holds reads "In this run" and cannot be put away until the run ends; `MagicLoadoutOps.ToggleMidRun` only moves the free slots. Otherwise swapping a spent spell for a fresh one between floors would be the charge cheese the party lock closed. The Storehouse and the campfire both read it.

## Persistence

Two files, and they hold different things.

- **`Run.json` / the dungeon save** hold the live slots **and their spent charges**, so a run carries
  its magic across floors and a mid-level resume restores it exactly. Lost with the run on death.
- **`MagicLoadout.json`** holds the player's **choice**: a `HeroMagicLoadout { HeroKey, EquippedKeys }`
  per hero. Written straight from the Spells tab, not deferred to a level clear — a loadout is a
  preference rather than a gain, so dying must not cost the player their equipment layout.

**This changed on 2026-09-04.** `MagicLoadout.json` used to hold whole slot states, banked on level
clear and **merged** per hero (`EquippedMagicState.Merge`), because Draw meant a kit was something a
run accumulated: it had to survive to the hub or it evaporated, and a run only knew about the heroes
it fielded, so overwriting would have stripped a benched hero. Magic comes off the grid now and
nothing in a run changes what a hero knows, so there is nothing to bank — `Merge` and
`DungeonManager.CommitMagicLoadout` are both gone. A hero who buys a `MagicSlot` node between runs
keeps everything and simply gains room; `Restore` walks `min(saved, current)` slots. See the Dungeon
guide.

## Enum ordinals: inserting a member is not a shift-by-one

`StatType`, `BuffType` and `SpellEffectType` are all serialized **by ordinal** into magic, combo,
hero, enemy and item assets. Appending is free. Inserting or reordering means rewriting every asset
that stores the enum, and the remap is **not** uniform if members go in at different points.

This bit `BuffType` once and is worth remembering: adding `None = 0` *and* the three caster stats
(`Intelligence`/`Spirit`/`Luck`, inserted after `Agility`) shifted the low members by **+1** and
everything from `FireResistance` up by **+4**. A migration that applied a flat +1 left
`FreezeCombo`'s `Frozen` (old 8) pointing at `LightningResistance` (new 9) — whose handler is a
deliberate no-op, so the Freeze combo silently stopped doing anything and nothing failed. When you
touch one of these enums, write the old→new map out member by member and verify the assets after,
rather than reaching for an offset.

`BuffHandlerRegistry.Get` now returns **null** for an unhandled type instead of throwing, and every
caller treats null as "inert". `BuffHandlerRegistry.Unhandled()` lists types with no handler, which
is the hook for reporting them rather than discovering them mid-combat.
