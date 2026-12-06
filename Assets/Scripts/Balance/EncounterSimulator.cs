using System.Collections.Generic;
using Assets.Scripts.Cards;
using Assets.Scripts.Cards.Buffs;
using Assets.Scripts.Cards.Effects;
using Assets.Scripts.Combat;
using Assets.Scripts.Enemies;
using Assets.Scripts.Enemies.Behaviors;
using Assets.Scripts.Items;
using Assets.Scripts.Progression;
using Assets.Scripts.Rooms;
using Assets.Scripts.UnitStats;
using UnityEngine;

namespace Assets.Scripts.Balance
{
    /// <summary>
    /// How the simulated party plays. Comparing outcomes across policies is what exposes a shallow
    /// encounter: if <see cref="AttackOnly"/> does as well as <see cref="Adaptive"/>, the fight has no
    /// decisions in it, however well-tuned its numbers are.
    /// </summary>
    public enum SimPolicy
    {
        /// <summary>Basic attacks only, focus-firing the weakest enemy. The floor.</summary>
        AttackOnly,

        /// <summary>Always cast when a charge is available, ignoring the situation. Tests raw magic value.</summary>
        MagicFirst,

        /// <summary>Heal when hurt, cast when it helps, attack otherwise. Stands in for competent play.</summary>
        Adaptive
    }

    /// <summary>Knobs for a simulation batch.</summary>
    public class SimSettings
    {
        public int Trials = 200;
        public int Seed = 20260819;
        public int MaxTurns = 300;
        public SimPolicy Policy = SimPolicy.Adaptive;

        public int PotionCount;
        public int PotionHealAmount;

        /// <summary>Combos the resolver may fire; pass the project's combo assets to model them.</summary>
        public List<MagicComboSO> Combos = new List<MagicComboSO>();

        /// <summary>Fraction of max HP below which the Adaptive policy reaches for a heal.</summary>
        public float HealThreshold = 0.45f;

        /// <summary>Potions kept for the floors ahead (<c>PotionUse.MayDrink</c>).</summary>
        public int PotionReserve;

        /// <summary>Revive Potions carried (2026-12-06). The Adaptive policy pours one on the first hero
        /// to fall, in a fight or between rooms: there is no reserve, a fallen hero is the emergency.</summary>
        public int ReviveCount;

        /// <summary>Share of max health a Revive Potion stands a hero up with, in whole percent.</summary>
        public int RevivePercent;

        /// <summary>Off to measure what Ultras are worth to a floor.</summary>
        public bool UseUltras = true;

        /// <summary>
        /// Whether heroes may summon (section 4b). On a floor the charge is held for the hardest
        /// room; in a single encounter it may be spent at once. Off gives the "without summons" reading.
        /// </summary>
        public bool UseSummons = true;
    }

    /// <summary>Aggregated results over a simulation batch.</summary>
    public class SimOutcome
    {
        public SimPolicy Policy;
        public int Trials;
        public int Wins;
        public int Stalemates;

        public float AverageTurns;
        public float AverageEndHealthFraction;   // over winning trials
        public float AverageHeroDeaths;
        public float AveragePotionsUsed;
        public float AverageRevivesUsed;
        public float AverageCastsUsed;
        public float AverageSummonsUsed;

        public float WinRate => Trials > 0 ? (float)Wins / Trials : 0f;

        /// <summary>
        /// A single comparable score: win rate weighted by how much health the party keeps. Two
        /// policies that both win 100% of the time are separated by what the win cost them, which is
        /// what makes the dominant-strategy comparison meaningful.
        /// </summary>
        public float Score => WinRate * (0.5f + 0.5f * AverageEndHealthFraction);
    }

    /// <summary>
    /// A headless run of the real combat loop. It reuses <see cref="TurnManager"/>,
    /// <see cref="DamageCalculator"/>, <see cref="CombatBuffTracker"/>, <see cref="EffectResolver"/>,
    /// <see cref="MagicTagTracker"/>, <see cref="ComboDetector"/> and the actual
    /// <see cref="EnemyActionPlanner"/>, so enemy decision-making, buffs, combos and
    /// damage are the game's, not a copy.
    ///
    /// What it re-implements is the turn *loop* in <see cref="CombatManager"/> (a coroutine on a
    /// MonoBehaviour, so it cannot be called from here) and the player's choices, which are a UI in
    /// the real game. Those two are the drift risk: <c>EncounterSimulatorTests</c> pins the simulated
    /// hit against <c>CombatManager</c>'s formula to catch it.
    ///
    /// Known simplifications, all deliberate:
    /// <list type="bullet">
    /// <item>A hero's slots are whatever they start the fight with. Nothing acquires magic mid-fight
    /// any more (Draw was removed 2026-09-04), so this is now exact rather than a simplification —
    /// but note charges are only restored by resting in a refuge, which the floor sim models and the
    /// per-room sim does not.</item>
    /// <item>Fleeing is never attempted.</item>
    /// <item>Every simulated fight starts on <b>full</b> charges. The game no longer does that -
    /// charges are a run resource, refilled only on the first floor - so a per-encounter simulation
    /// is an <b>optimistic</b> reading of any fight after the first: it grants magic the real party
    /// may have already spent. Reading a whole floor's attrition needs the run curve, not this.</item>
    /// </list>
    /// </summary>
    public static class EncounterSimulator
    {
        /// <summary>
        /// Shared resolver for enemy casts. <see cref="EffectResolver"/> holds no per-fight state
        /// (just its executor factory), so one instance is safe and saves threading it through
        /// the enemy turn the way the hero turn threads its own.
        /// </summary>
        private static readonly EffectResolver CastResolver = new EffectResolver();

        public static SimOutcome Run(
            PartyBaseline party,
            IList<SimUnit> enemyTemplates,
            SimSettings settings)
        {
            var outcome = new SimOutcome { Policy = settings.Policy };
            if (party == null || party.Size == 0 || enemyTemplates == null || enemyTemplates.Count == 0)
            {
                return outcome;
            }

            // Keep the caller's random stream intact: the whole batch runs on a fixed seed so the
            // same assets always produce the same numbers.
            var savedState = Random.state;
            Random.InitState(settings.Seed);

            float turnTotal = 0f;
            float endHealthTotal = 0f;
            float deathTotal = 0f;
            float potionTotal = 0f;
            float reviveTotal = 0f;
            float castTotal = 0f;
            float summonTotal = 0f;

            try
            {
                for (int trial = 0; trial < settings.Trials; trial++)
                {
                    var result = RunOne(party, enemyTemplates, settings);
                    summonTotal += result.Summons;

                    outcome.Trials++;
                    turnTotal += result.Turns;
                    deathTotal += result.HeroDeaths;
                    potionTotal += result.PotionsUsed;
                    reviveTotal += result.RevivesUsed;
                    castTotal += result.Casts;

                    if (result.Stalemate)
                    {
                        outcome.Stalemates++;
                    }
                    else if (result.PartyWon)
                    {
                        outcome.Wins++;
                        endHealthTotal += result.EndHealthFraction;
                    }
                }
            }
            finally
            {
                Random.state = savedState;
            }

            if (outcome.Trials > 0)
            {
                outcome.AverageTurns = turnTotal / outcome.Trials;
                outcome.AverageHeroDeaths = deathTotal / outcome.Trials;
                outcome.AveragePotionsUsed = potionTotal / outcome.Trials;
                outcome.AverageRevivesUsed = reviveTotal / outcome.Trials;
                outcome.AverageCastsUsed = castTotal / outcome.Trials;
                outcome.AverageSummonsUsed = summonTotal / outcome.Trials;
            }
            outcome.AverageEndHealthFraction = outcome.Wins > 0 ? endHealthTotal / outcome.Wins : 0f;

            return outcome;
        }

        /// <summary>Runs all three policies over the same encounter, for the dominant-strategy check.</summary>
        public static Dictionary<SimPolicy, SimOutcome> RunAllPolicies(
            PartyBaseline party,
            IList<SimUnit> enemyTemplates,
            SimSettings settings)
        {
            var results = new Dictionary<SimPolicy, SimOutcome>();
            foreach (SimPolicy policy in System.Enum.GetValues(typeof(SimPolicy)))
            {
                var perPolicy = new SimSettings
                {
                    Trials = settings.Trials,
                    Seed = settings.Seed,
                    MaxTurns = settings.MaxTurns,
                    Policy = policy,
                    PotionCount = settings.PotionCount,
                    PotionHealAmount = settings.PotionHealAmount,
                    ReviveCount = settings.ReviveCount,
                    RevivePercent = settings.RevivePercent,
                    Combos = settings.Combos,
                    HealThreshold = settings.HealThreshold,
                    UseSummons = settings.UseSummons
                };
                results[policy] = Run(party, enemyTemplates, perPolicy);
            }
            return results;
        }

        private class TrialResult
        {
            public bool PartyWon;
            public bool Stalemate;
            public int Turns;
            public int HeroDeaths;
            public int PotionsUsed;
            public int Casts;
            public int Summons;
            public int Ultras;
            public float EndHealthFraction;

            /// <summary>Revive Potions in hand: set by the caller before the fight, read back after it
            /// (a floor carries what is left to the next room).</summary>
            public int RevivesLeft;
            public int RevivesUsed;

            /// <summary>Set by the encounter loop so scoring does not have to re-walk the enemies.</summary>
            public bool EnemiesAlive;
        }

        private static TrialResult RunOne(PartyBaseline party, IList<SimUnit> enemyTemplates, SimSettings settings)
        {
            var heroes = party.CloneUnits();
            int potionsLeft = settings.PotionCount;
            var result = new TrialResult { RevivesLeft = settings.ReviveCount };
            RunEncounter(heroes, enemyTemplates, settings, ref potionsLeft, result, settings.UseSummons);
            ScoreEncounter(heroes, result);
            return result;
        }

        /// <summary>
        /// One fight against hero instances the <b>caller</b> owns. Nothing in here resets health,
        /// potions, charges or the dead - that is deliberately the caller's business, which is what
        /// lets <see cref="RunFloor"/> run several of these in sequence off a single pool. Turns are
        /// capped per encounter but accumulated onto <paramref name="result"/>.
        /// </summary>
        private static void RunEncounter(
            List<SimUnit> heroes,
            IList<SimUnit> enemyTemplates,
            SimSettings settings,
            ref int potionsLeft,
            TrialResult result,
            bool summonsAllowed)
        {
            // Room-local: when each summoner last summoned, so a buff is waited out before re-casting.
            var lastSummonTurn = new Dictionary<SimUnit, int>();

            var enemies = new List<SimUnit>();
            foreach (var template in enemyTemplates)
            {
                if (template != null)
                {
                    enemies.Add(template.Clone());
                }
            }

            var units = new List<ICombatUnit>();
            foreach (var hero in heroes)
            {
                units.Add(hero);
            }
            foreach (var enemy in enemies)
            {
                units.Add(enemy);
            }

            // The fight's event stream, exactly as CombatManager builds it: every health change and
            // every death is raised through HealthOps here too, so a reaction subscribed to it runs
            // in the model as it runs in the game.
            var events = new CombatEvents();
            var buffTracker = new CombatBuffTracker { Events = events };
            // The Warrior's Momentum, worked off the same events as in the live fight.
            new MomentumTracker(events, buffTracker);
            var tagTracker = new MagicTagTracker();
            var comboDetector = new ComboDetector(settings.Combos ?? new List<MagicComboSO>());
            var resolver = new EffectResolver { Events = events };
            // The shared enemy-cast resolver has no per-fight state but this one; it is put back below.
            CastResolver.Events = events;

            var turnManager = new TurnManager();
            turnManager.SetBuffTracker(buffTracker);
            turnManager.Initialize(units);
            // A TurnDelay effect pushes units back on this clock, as CombatManager's does live.
            resolver.Clock = turnManager;
            // A Revive reaches the heroes who fell in this fight (not a hero already down when it began),
            // and puts them back on this clock - CombatManager's rule, from the same event.
            var startedStanding = heroes.FindAll(h => h.IsAlive);
            resolver.FallenAllies = caster => caster != null && caster.IsHero
                ? startedStanding.FindAll(h => !h.IsAlive && !events.Sacrificed.Contains(h)).ConvertAll(h => (ICombatUnit)h)
                : new List<ICombatUnit>();
            // A drain shared with the party (Soul Feast) heals every standing hero.
            resolver.LivingAllies = caster => caster != null && caster.IsHero
                ? heroes.FindAll(h => h.IsAlive).ConvertAll(h => (ICombatUnit)h)
                : new List<ICombatUnit>();
            events.Subscribe<UnitRevived>(e => turnManager.AddUnit(e.Unit, false));
            new RetaliationTracker(events, resolver, buffTracker);
            new LeechTracker(events, buffTracker);

            // A party-replacing summon on the field (section 4b), or null. While it is out it is the
            // whole hero side - the one rule CombatManager.HeroSideUnits states for the live game.
            SimSquad replacement = null;

            // Summons fighting beside the party (SummonKind.JoinParty), one per summoner. They join
            // the side the enemies pick from, but never keep a fight going on their own: the loop
            // ends when the party is down, as CombatManager.HasAliveHeroes does.
            var allies = new SimAllies(turnManager, enemies) { Events = events };

            // Ultras (COMBAT_DEPTH §13): each gauge opens the fight where the hero left it (a floor
            // carries it from room to room, a lone encounter starts empty), settled once per turn. The
            // Mage's Focus is built off the same events as in CombatManager.
            var ultras = new SimUltras(heroes) { Events = events, Focus = new FocusTracker(events) };

            // Authored reactions fire here exactly as they fire in CombatManager: same registry, same
            // stream, same resolver - so an item's or an enemy's reaction is in the model the moment
            // it is authored. Everyone standing on either side is who "all allies/enemies" means.
            // Skipped when nothing in the fight can react: this loop runs thousands of times a report.
            if (AnyReactions(heroes, enemies))
            {
                new Combat.Triggers.TriggerRegistry(events, resolver, buffTracker, () =>
                {
                    var standing = new List<ICombatUnit>();
                    standing.AddRange(allies.With(HeroSide(heroes, replacement)));
                    standing.AddRange(enemies);
                    return standing;
                });
            }

            events.Publish(new CombatStarted
            {
                Heroes = heroes.FindAll(h => h.IsAlive).ConvertAll(h => (ICombatUnit)h),
                Enemies = enemies.ConvertAll(e => (ICombatUnit)e)
            });

            int turns = 0;
            while (AnyAlive(HeroSide(heroes, replacement)) && AnyAlive(enemies) && turns < settings.MaxTurns)
            {
                var unit = turnManager.GetNextUnit();
                if (unit == null)
                {
                    break;
                }

                turns++;
                result.Turns++;

                if (!unit.IsAlive)
                {
                    continue;
                }

                // As CombatManager does: a buff a unit lands on itself this turn skips this upkeep.
                buffTracker.BeginTurn(unit);
                events.Publish(new TurnStarted { Unit = unit });

                // Harm at the start of the turn, before the unit acts or a freeze is checked -
                // exactly as CombatManager's turn loop does. A lethal tick ends the turn here, so
                // the model prices the action a damage-over-time denies.
                buffTracker.ResolveOverTime(unit, TickTiming.StartOfTurn);
                if (!unit.IsAlive)
                {
                    replacement = AfterReplacementTurn(unit, replacement, turnManager, enemies, resolver, buffTracker);
                    turnManager.RemoveUnit(unit);
                    // A summoner killed by a tick takes their ally with them here, not a turn later.
                    allies.AfterTurn(unit);
                    ultras.Read();
                    ultras.AfterTurn(unit);
                    events.Publish(new TurnEnded { Unit = unit });
                    continue;
                }

                // Frozen and friends skip the turn but still tick, exactly as in the live loop.
                if (SkipsTurn(unit, buffTracker))
                {
                    CountDownSummonWait(unit, lastSummonTurn);
                    buffTracker.ResolveOverTime(unit, TickTiming.EndOfTurn);
                    buffTracker.TickBuffs(unit);
                    tagTracker.TickTags(unit);
                    replacement = AfterReplacementTurn(unit, replacement, turnManager, enemies, resolver, buffTracker);
                    allies.AfterTurn(unit);
                    ultras.Read();
                    ultras.AfterTurn(unit);
                    events.Publish(new TurnEnded { Unit = unit });
                    continue;
                }

                var actor = unit as SimUnit;
                if (actor == null)
                {
                    continue;
                }

                var actingAlly = allies.Of(actor);
                var troop = replacement != null ? replacement.Of(actor) : null;
                // A boss shielded by what it called cannot be picked while they stand (SummonShield).
                var reachable = SummonShield.Targetable(enemies);
                if (troop != null)
                {
                    TakeReplacementTurn(troop, reachable, buffTracker, resolver, null);
                }
                else if (actingAlly != null)
                {
                    TakeAllyTurn(actingAlly, reachable, buffTracker, resolver, allies.With(heroes), tagTracker, comboDetector);
                }
                else if (actor.IsHero)
                {
                    // Party-wide heals and buffs reach allies, as GetAliveHeroes does in the live fight.
                    TakeHeroTurn(actor, heroes, allies.With(heroes), reachable, buffTracker, tagTracker, comboDetector,
                        resolver, settings, ref potionsLeft, result, summonsAllowed, lastSummonTurn,
                        allies.HasOut(actor), ultras, allies, turnManager, out var called);
                    if (called != null && called.IsAlly)
                    {
                        // A replacement out sends allies home, so one can only be called beside the party.
                        allies.Arrive(actor, called.Summon, called.Grant);
                    }
                    else if (called != null)
                    {
                        allies.DismissAll();
                        replacement = ArriveReplacement(actor, called, heroes, enemies, turnManager);
                    }
                }
                else
                {
                    TakeEnemyTurn(actor, EnemyTargets(heroes, replacement, allies), enemies, buffTracker, turnManager);
                }

                // End-of-turn over-time effects (regeneration) fire before durations tick down,
                // exactly as the live loop's CombatManager.EndOfTurnUpkeep does, and through the
                // same resolver — a second implementation here is how the model would drift.
                buffTracker.ResolveOverTime(unit, TickTiming.EndOfTurn);
                buffTracker.TickBuffs(unit);
                tagTracker.TickTags(unit);

                replacement = AfterReplacementTurn(unit, replacement, turnManager, enemies, resolver, buffTracker);

                // Dead units leave the tick queue, as CombatManager.ResolveDeaths takes them off it.
                foreach (var enemy in enemies)
                {
                    if (!enemy.IsAlive)
                    {
                        turnManager.RemoveUnit(enemy);
                    }
                }
                foreach (var hero in heroes)
                {
                    if (!hero.IsAlive)
                    {
                        turnManager.RemoveUnit(hero);
                    }
                }
                // After the sweep, so a summoner who fell this turn takes their ally with them.
                allies.AfterTurn(unit);
                ultras.Read();
                ultras.AfterTurn(unit);
                events.Publish(new TurnEnded { Unit = unit });
            }

            // Forms come off with the fight: the party carries its health into the next room.
            ultras.EndAll();
            result.Ultras += ultras.Used;

            result.EnemiesAlive = AnyAlive(enemies);
            events.Publish(new CombatEnded { PartyWon = !result.EnemiesAlive && AnyAlive(heroes) });
            CastResolver.Events = null;
        }

        /// <summary>Whether anything that can take part in this fight carries a reaction: a hero's gear,
        /// an enemy, or a summon (or squad troop, or Sacrifice horror) a hero could bring in.</summary>
        private static bool AnyReactions(List<SimUnit> heroes, List<SimUnit> enemies)
        {
            foreach (var enemy in enemies)
            {
                if (enemy.Triggers.Count > 0)
                {
                    return true;
                }
            }
            foreach (var hero in heroes)
            {
                if (hero.Triggers.Count > 0)
                {
                    return true;
                }
                foreach (var slot in hero.Summons)
                {
                    if (CarriesReactions(slot?.Summon))
                    {
                        return true;
                    }
                    if (slot?.Summon != null && slot.Summon.SquadTiers != null && slot.Summon.SquadTiers.Exists(CarriesReactions))
                    {
                        return true;
                    }
                }
                foreach (var ultra in hero.Ultras)
                {
                    if (ultra != null && CarriesReactions(ultra.Creature))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool CarriesReactions(SummonSO summon)
        {
            return summon != null && summon.Triggers != null && summon.Triggers.Count > 0;
        }

        // ---------------------------------------------------------------- party replacement

        /// <summary>One unit of a party-replacing summon on the simulated field: its unit and its stay.</summary>
        private class SimReplacement
        {
            public SimUnit Unit;
            public SummonStay Stay;

            /// <summary>An Attack of its own, in place of the summon's (a horror's).</summary>
            public MagicSO Attack;

            /// <summary>Its moves by key, to the turn each was last used (<see cref="SummonMovePolicy"/>).</summary>
            public Dictionary<string, int> MoveTurns = new Dictionary<string, int>();
        }

        /// <summary>
        /// A party-replacing summon on the simulated field: one unit for the Golem, several troops
        /// for a squad (the Demon Army, <see cref="SummonOps.SquadFor"/>). The party comes back when
        /// the last of them leaves - the live <c>CombatManager._squad</c>.
        /// </summary>
        private class SimSquad
        {
            public readonly List<SimReplacement> Members = new List<SimReplacement>();

            public SimReplacement Of(ICombatUnit unit)
            {
                return Members.Find(m => ReferenceEquals(m.Unit, unit) && !m.Stay.HasLeft);
            }

            public List<SimUnit> Standing()
            {
                var standing = new List<SimUnit>();
                foreach (var member in Members)
                {
                    if (!member.Stay.HasLeft && member.Unit.IsAlive)
                    {
                        standing.Add(member.Unit);
                    }
                }
                return standing;
            }
        }

        /// <summary>The hero side: the summon's units alone while any stand, the party otherwise.</summary>
        private static List<SimUnit> HeroSide(List<SimUnit> heroes, SimSquad replacement)
        {
            var standing = replacement != null ? replacement.Standing() : null;
            return standing != null && standing.Count > 0 ? standing : heroes;
        }

        /// <summary>Who the enemies pick from: the hero side plus any living allies - the live
        /// <c>CombatManager.HeroSideUnits</c>. Allies are never part of the defeat check.</summary>
        private static List<SimUnit> EnemyTargets(List<SimUnit> heroes, SimSquad replacement, SimAllies allies)
        {
            bool out_ = replacement != null && replacement.Standing().Count > 0;
            var side = HeroSide(heroes, replacement);
            return out_ ? side : allies.With(side);
        }

        // ---------------------------------------------------------------- allies

        /// <summary>An ally plays as a replacement does: its Signature first, then its Attack on the
        /// weakest enemy. The rest of the bookkeeping is <see cref="SimAllies"/>.</summary>
        private static void TakeAllyTurn(SimAlly ally, List<SimUnit> enemies, CombatBuffTracker buffTracker, EffectResolver resolver,
            List<SimUnit> side, MagicTagTracker tagTracker = null, ComboDetector comboDetector = null)
        {
            TakeReplacementTurn(new SimReplacement { Unit = ally.Unit, Stay = ally.Stay, Attack = ally.Attack, MoveTurns = ally.MoveTurns },
                enemies, buffTracker, resolver, side,
                tagTracker, comboDetector);
        }

        /// <summary>
        /// Whether a party-replacing summon should answer now (the decided policy, §4b): when an
        /// enemy is winding up a telegraphed blow - the use the kind exists for - or at the first
        /// chance when nothing in the room telegraphs at all.
        /// </summary>
        public static bool ReplacementWanted(IList<SimUnit> enemies)
        {
            bool anyTelegraphs = false;
            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsAlive)
                {
                    continue;
                }
                if (enemy.IsCharging)
                {
                    return true;
                }
                var behavior = enemy.Behavior != null ? enemy.Behavior : EnemyBehaviorSO.BuiltInPreset(enemy.Archetype);
                if (behavior != null && behavior.Actions != null && behavior.Actions.Exists(a => a != null && a.IsTelegraphed))
                {
                    anyTelegraphs = true;
                }
            }
            return !anyTelegraphs;
        }

        /// <summary>
        /// The summon arrives, as <c>CombatManager.SummonReplacement</c> does it: the party is
        /// suspended with its counters frozen, the summon (or its front troop) is inserted to act
        /// next, the rest of a squad joins the clock, and every stored wind-up is re-aimed at it. The
        /// summoner's own upkeep runs after this, in the loop.
        /// </summary>
        private static SimSquad ArriveReplacement(
            SimUnit summoner, SimSummonSlot slot, List<SimUnit> heroes, List<SimUnit> enemies, TurnManager turnManager)
        {
            var suspended = new List<ICombatUnit>();
            foreach (var hero in heroes)
            {
                suspended.Add(hero);
            }
            turnManager.Suspend(suspended);

            var squad = new SimSquad();
            int turns = SummonOps.TurnsFor(slot.Summon, slot.Grant);
            foreach (var troop in SummonOps.SquadFor(slot.Summon, slot.Grant))
            {
                var unit = SimUnit.FromSummon(troop, slot.Grant, summoner);
                turnManager.AddUnit(unit, actsNext: squad.Members.Count == 0);
                squad.Members.Add(new SimReplacement { Unit = unit, Stay = new SummonStay(troop, turns) });
            }
            foreach (var enemy in enemies)
            {
                if (enemy.IsAlive && enemy.ChargeTarget != null)
                {
                    enemy.ChargeTarget = squad.Members[0].Unit;
                }
            }
            return squad;
        }

        /// <summary>
        /// The summon's deterministic play: its Signature whenever it is ready (it recharges,
        /// <see cref="SummonStay.TurnsUntilSignature"/>), else one of its moves by
        /// <see cref="SummonMovePolicy"/> - the bot's rule, so the two play the same summon - else Attack
        /// the weakest enemy. Never Dismiss. Silence closes the Signature and the moves and leaves Attack,
        /// as it does in the live menu. (Until 2026-11-13 it never played a move, so the moves every unit
        /// summon gained on 2026-11-08 were priced at nothing.)
        /// </summary>
        private static void TakeReplacementTurn(
            SimReplacement replacement, List<SimUnit> enemies, CombatBuffTracker buffTracker, EffectResolver resolver,
            List<SimUnit> side, MagicTagTracker tagTracker = null, ComboDetector comboDetector = null)
        {
            // A mech's abilities lay tags and set off combos (SummonSO.UsesTags), as in
            // CombatManager.ExecuteSummonAbility; every other summon's resolve tagless.
            if (replacement.Stay.Summon == null || !replacement.Stay.Summon.UsesTags)
            {
                tagTracker = null;
                comboDetector = null;
            }
            var unit = replacement.Unit;
            side = side ?? new List<SimUnit> { unit };
            bool silenced = buffTracker.HasStatusEffect(unit, BuffType.Silenced);
            if (!silenced && replacement.Stay.CanUseSignature)
            {
                var signature = replacement.Stay.Summon.Signature;
                var targets = ResolveTargets(signature, unit, side, enemies);
                if (targets.Count > 0)
                {
                    replacement.Stay.MarkSignatureUsed();
                    resolver.Execute(new SpellcastAction { Magic = signature, Caster = unit, Targets = targets }, buffTracker,
                        tagTracker, comboDetector);
                    return;
                }
            }

            float share = unit.Stats.MaxHealth > 0 ? (float)unit.Stats.Health / unit.Stats.MaxHealth : 1f;
            int living = 0;
            foreach (var enemy in enemies)
            {
                if (enemy.IsAlive)
                {
                    living++;
                }
            }
            var move = SummonMovePolicy.Pick(replacement.Stay.Summon, silenced, share, living, replacement.Stay.TurnsTaken,
                replacement.MoveTurns);
            if (move != null)
            {
                var moveTargets = ResolveTargets(move, unit, side, enemies);
                if (moveTargets.Count > 0)
                {
                    resolver.Execute(new SpellcastAction { Magic = move, Caster = unit, Targets = moveTargets }, buffTracker,
                        tagTracker, comboDetector);
                    return;
                }
            }

            // Its own Attack (Exatrix's Rend) resolves like any ability - which is how its turn delay
            // reaches this fight's clock - and, being the basic attack, Silence does not stop it.
            var attack = replacement.Attack != null ? replacement.Attack : replacement.Stay.Summon.AttackAbility;
            // A rite aimed at the party (the Blood Idol's) lands on the side, not on an enemy.
            if (attack != null && attack.TargetType != MagicTargetType.SingleEnemy && attack.TargetType != MagicTargetType.AllEnemies)
            {
                resolver.Execute(new SpellcastAction { Magic = attack, Caster = unit, Targets = ResolveTargets(attack, unit, side, enemies) }, buffTracker,
                    tagTracker, comboDetector);
                return;
            }
            var target = WeakestAlive(enemies);
            if (target == null)
            {
                return;
            }
            if (attack != null)
            {
                resolver.Execute(new SpellcastAction
                {
                    Magic = attack, Caster = unit, Targets = new List<ICombatUnit> { target }
                }, buffTracker, tagTracker, comboDetector);
                return;
            }
            ResolveAttack(unit, target, buffTracker);
        }

        /// <summary>
        /// After any turn: a summon whose health ran out leaves (the blow went no further - the
        /// party was never a target), and after the summon's own turn it counts one of its stay and
        /// leaves when that was the last. Leaving resumes the party at its frozen counters and lets
        /// go of anything aimed at the summon. A squad loses troops one by one and brings the party
        /// back only when the last has gone. Returns the replacement still on the field, or null.
        /// </summary>
        private static SimSquad AfterReplacementTurn(
            ICombatUnit unit, SimSquad replacement, TurnManager turnManager, List<SimUnit> enemies,
            EffectResolver resolver = null, CombatBuffTracker buffTracker = null)
        {
            if (replacement == null)
            {
                return null;
            }

            foreach (var member in replacement.Members)
            {
                if (member.Stay.HasLeft)
                {
                    continue;
                }
                bool leaves = !member.Unit.IsAlive;
                if (!leaves && ReferenceEquals(unit, member.Unit))
                {
                    leaves = member.Stay.EndTurn();
                }
                if (!leaves)
                {
                    continue;
                }
                member.Stay.Leave(member.Unit.IsAlive ? SummonExit.TurnsSpent : SummonExit.Fell);
                turnManager.RemoveUnit(member.Unit);
                // Its parting blow (Ifrit's Hellfire), while anything stands - CombatManager.ResolveParting.
                var parting = member.Stay.Summon != null ? member.Stay.Summon.PartingAbility : null;
                if (parting != null && resolver != null && AnyAlive(enemies))
                {
                    resolver.Execute(new SpellcastAction
                    {
                        Magic = parting, Caster = member.Unit,
                        Targets = ResolveTargets(parting, member.Unit, new List<SimUnit>(), enemies)
                    }, buffTracker);
                }
                foreach (var enemy in enemies)
                {
                    if (ReferenceEquals(enemy.ChargeTarget, member.Unit))
                    {
                        enemy.ChargeTarget = null;
                    }
                }
            }

            if (replacement.Members.Exists(m => !m.Stay.HasLeft))
            {
                return replacement;
            }
            turnManager.Resume();
            return null;
        }

        /// <summary>
        /// Turns a finished encounter into a verdict: who is down, whether the party won, stalled or
        /// wiped, and what fraction of the party's bar is left. Split out of the loop so a floor can
        /// score once at the end instead of once per room.
        /// </summary>
        private static void ScoreEncounter(List<SimUnit> heroes, TrialResult result)
        {
            result.HeroDeaths = 0;
            int maxHealthPool = 0;
            foreach (var hero in heroes)
            {
                maxHealthPool += hero.Effective[StatType.MaxHealth];
                if (!hero.IsAlive)
                {
                    result.HeroDeaths++;
                }
            }

            bool heroesAlive = AnyAlive(heroes);

            if (heroesAlive && result.EnemiesAlive)
            {
                result.Stalemate = true;
            }
            else
            {
                result.PartyWon = heroesAlive;
            }

            if (result.PartyWon && maxHealthPool > 0)
            {
                int remaining = 0;
                foreach (var hero in heroes)
                {
                    remaining += Mathf.Max(0, hero.Stats.Health);
                }
                result.EndHealthFraction = (float)remaining / maxHealthPool;
            }
        }


        // ---------------------------------------------------------------- floors

        /// <summary>
        /// What a floor hands back mid-way through. A refuge heals a fraction of the party's bar
        /// (<c>RoomKindRewards.RestHealFraction</c>), and it is the only healing a floor gives that is
        /// not a potion or a spell.
        /// </summary>
        public class FloorSimSettings : SimSettings
        {
            /// <summary>Refuges on the floor. Spread evenly through the room order.</summary>
            public int RestRooms;

            /// <summary>Fraction of each hero's bar a refuge restores.</summary>
            public float RestHealFraction;

            /// <summary>
            /// Charges are a <b>run</b> resource: only a run's first floor starts full. Leave true for
            /// floor 0 and false for every floor after it, or the simulation grants magic the real
            /// party has already spent - the exact optimism the per-encounter simulation carries.
            /// </summary>
            public bool StartsWithFullCharges = true;

            /// <summary>
            /// Whether the heroes' summons are in hand on this floor. A summon is once per level (the
            /// code's run) and a player saves it for the finale (owner, playtest 2026-11-28 finding 9), so
            /// the analyzer sets this true on a run's last floor and false on every other. Null (the
            /// default) follows <see cref="StartsWithFullCharges"/>, as before 2026-12-05 - which drained
            /// every summon on any floor after the first, so the frontier never saw a summon on a finale
            /// that was not also a first floor.
            /// </summary>
            public bool? SummonsAvailable;

            /// <summary>
            /// Share of each hero's bar the party walks in with. Health is a run resource too (owner,
            /// 2026-11-01): a run's first floor starts whole, a later one on what the floor before it
            /// left (<c>BalanceAnalyzer</c> chains them). One number for the whole party on purpose: an
            /// average, so a hero who fell reads as everyone hurt, which errs easy.
            /// </summary>
            public float StartHealthFraction = 1f;

            /// <summary>Deals a fresh floor per trial, as the game does. Null fights the rooms passed
            /// in, the same every trial.</summary>
            public System.Func<IList<IList<SimUnit>>> RollRooms;
        }

        /// <summary>Aggregated results over a batch of simulated floors.</summary>
        public class FloorOutcome
        {
            public SimPolicy Policy;
            public int Trials;

            /// <summary>Trials where the whole party went down before the floor was cleared.</summary>
            public int Wipes;

            /// <summary>Trials that ran out of turns somewhere on the floor.</summary>
            public int Stalemates;

            public int Rooms;
            public float AverageRoomsCleared;
            public float AverageHeroDeaths;
            public float AveragePotionsUsed;
            public float AverageRevivesUsed;
            public float AverageCastsUsed;
            public float AverageSummonsUsed;

            /// <summary>Ultras used over the floor, the whole party together. Against the floor's room
            /// count it reads how often a gauge fills (COMBAT_DEPTH §13).</summary>
            public float AverageUltrasUsed;
            public float AverageTurns;

            /// <summary>Over surviving trials only - a wipe has no end health worth averaging.</summary>
            public float AverageEndHealthFraction;

            public float WipeRate => Trials > 0 ? (float)Wipes / Trials : 0f;
            public float ClearRate => Trials > 0 ? (float)(Trials - Wipes - Stalemates) / Trials : 0f;

            /// <summary>Fraction of the floor's rooms the party got through, averaged.</summary>
            public float FloorProgress => Rooms > 0 ? AverageRoomsCleared / Rooms : 0f;
        }

        /// <summary>
        /// A whole floor, room after room, off <b>one</b> pool of health, potions and charges.
        ///
        /// <para>This exists because the per-encounter simulation structurally cannot report the way
        /// runs actually end. It clones a fresh, full-health party for every fight and hands it the
        /// entire potion belt each time, so a floor of four rooms is measured as four independent
        /// first fights. Three things only a floor can see:</para>
        /// <list type="bullet">
        /// <item><b>Attrition compounds.</b> Room 3 is fought on what rooms 1 and 2 left.</item>
        /// <item><b>Revives are scarce.</b> Only a Revive spell, or the Revive Potion the belt carries
        /// (<see cref="SimSettings.ReviveCount"/>, a run resource), stands a hero back up -
        /// <c>Party.HealAll</c> fires only on a run's first floor and a refuge revives nobody - so once
        /// those are spent a hero downed in room 2 is gone for the rest of the floor, and the party gets
        /// weaker as the floor gets harder. That death spiral is the actual failure mode, and it is
        /// invisible per room.</item>
        /// <item><b>The potion belt is finite.</b> Per encounter it is effectively multiplied by the
        /// room count.</item>
        /// </list>
        ///
        /// <para>Rooms are fought in the order given. Pass them in the order the player meets them,
        /// because the last room of a floor is the one fought on an empty belt.</para>
        /// </summary>
        public static FloorOutcome RunFloor(
            PartyBaseline party,
            IList<IList<SimUnit>> rooms,
            FloorSimSettings settings)
        {
            var outcome = new FloorOutcome { Policy = settings != null ? settings.Policy : SimPolicy.Adaptive };
            if (party == null || party.Size == 0 || rooms == null || rooms.Count == 0 || settings == null)
            {
                return outcome;
            }

            outcome.Rooms = rooms.Count;

            var savedState = Random.state;
            Random.InitState(settings.Seed);

            float turnTotal = 0f;
            float endHealthTotal = 0f;
            float deathTotal = 0f;
            float potionTotal = 0f;
            float reviveTotal = 0f;
            float castTotal = 0f;
            float clearedTotal = 0f;
            float summonTotal = 0f;
            float ultraTotal = 0f;
            int survived = 0;

            try
            {
                for (int trial = 0; trial < settings.Trials; trial++)
                {
                    var floor = RunOneFloor(party, rooms, settings);

                    outcome.Trials++;
                    turnTotal += floor.Turns;
                    potionTotal += floor.PotionsUsed;
                    reviveTotal += floor.RevivesUsed;
                    castTotal += floor.Casts;
                    summonTotal += floor.Summons;
                    ultraTotal += floor.Ultras;
                    clearedTotal += floor.RoomsCleared;
                    deathTotal += floor.HeroDeaths;

                    if (floor.Wiped)
                    {
                        outcome.Wipes++;
                    }
                    else if (floor.Stalemate)
                    {
                        outcome.Stalemates++;
                    }
                    else
                    {
                        survived++;
                        endHealthTotal += floor.EndHealthFraction;
                    }
                }
            }
            finally
            {
                Random.state = savedState;
            }

            if (outcome.Trials > 0)
            {
                outcome.AverageTurns = turnTotal / outcome.Trials;
                outcome.AveragePotionsUsed = potionTotal / outcome.Trials;
                outcome.AverageRevivesUsed = reviveTotal / outcome.Trials;
                outcome.AverageCastsUsed = castTotal / outcome.Trials;
                outcome.AverageRoomsCleared = clearedTotal / outcome.Trials;
                outcome.AverageSummonsUsed = summonTotal / outcome.Trials;
                outcome.AverageUltrasUsed = ultraTotal / outcome.Trials;
                outcome.AverageHeroDeaths = deathTotal / outcome.Trials;
            }
            outcome.AverageEndHealthFraction = survived > 0 ? endHealthTotal / survived : 0f;

            return outcome;
        }

        /// <summary>Runs every policy over the same floor, for the same comparison per-room sims make.</summary>
        public static Dictionary<SimPolicy, FloorOutcome> RunAllPoliciesOnFloor(
            PartyBaseline party,
            IList<IList<SimUnit>> rooms,
            FloorSimSettings settings)
        {
            var results = new Dictionary<SimPolicy, FloorOutcome>();
            if (settings == null)
            {
                return results;
            }

            foreach (SimPolicy policy in System.Enum.GetValues(typeof(SimPolicy)))
            {
                var perPolicy = new FloorSimSettings
                {
                    Trials = settings.Trials,
                    Seed = settings.Seed,
                    MaxTurns = settings.MaxTurns,
                    Policy = policy,
                    PotionCount = settings.PotionCount,
                    PotionHealAmount = settings.PotionHealAmount,
                    ReviveCount = settings.ReviveCount,
                    RevivePercent = settings.RevivePercent,
                    Combos = settings.Combos,
                    HealThreshold = settings.HealThreshold,
                    PotionReserve = settings.PotionReserve,
                    UseUltras = settings.UseUltras,
                    RestRooms = settings.RestRooms,
                    RestHealFraction = settings.RestHealFraction,
                    StartsWithFullCharges = settings.StartsWithFullCharges,
                    SummonsAvailable = settings.SummonsAvailable,
                    StartHealthFraction = settings.StartHealthFraction,
                    RollRooms = settings.RollRooms,
                    UseSummons = settings.UseSummons
                };
                results[policy] = RunFloor(party, rooms, perPolicy);
            }
            return results;
        }

        private class FloorTrial
        {
            public bool Wiped;
            public bool Stalemate;
            public int RoomsCleared;
            public int Turns;
            public int PotionsUsed;
            public int RevivesUsed;
            public int Casts;
            public int Summons;
            public int Ultras;
            public int HeroDeaths;
            public float EndHealthFraction;
        }

        private static FloorTrial RunOneFloor(
            PartyBaseline party,
            IList<IList<SimUnit>> rooms,
            FloorSimSettings settings)
        {
            var trial = new FloorTrial();
            rooms = settings.RollRooms != null ? settings.RollRooms() : rooms;

            // Cloned once, then carried through every room: health, the dead, and charges all persist,
            // which is the whole point.
            var heroes = party.CloneUnits();
            bool summonsInHand = settings.SummonsAvailable ?? settings.StartsWithFullCharges;
            if (!settings.StartsWithFullCharges)
            {
                DrainAbilityCharges(heroes);
            }
            if (!summonsInHand)
            {
                DrainSummonCharges(heroes);
            }
            WoundTo(heroes, settings.StartHealthFraction);

            int potionsLeft = settings.PotionCount;
            int revivesLeft = settings.ReviveCount;

            // A summon's charge is held for the floor's hardest room (section 4b) - the boss room
            // when there is one. Competent play saves the one big button for the fight that needs it.
            int summonRoom = settings.UseSummons ? PickSummonRoom(rooms) : -1;

            // Refuges spread evenly, and never before the first fight - resting at full health is a
            // wasted room, the same reading RoomKindRewards takes.
            var restAfter = RestPoints(rooms.Count, settings.RestRooms);

            for (int i = 0; i < rooms.Count; i++)
            {
                var room = rooms[i];
                if (room == null || room.Count == 0)
                {
                    trial.RoomsCleared++;
                    continue;
                }

                var step = new TrialResult { RevivesLeft = revivesLeft };
                RunEncounter(heroes, room, settings, ref potionsLeft, step, i == summonRoom);
                revivesLeft = step.RevivesLeft;

                trial.Turns += step.Turns;
                trial.PotionsUsed += step.PotionsUsed;
                trial.RevivesUsed += step.RevivesUsed;
                trial.Casts += step.Casts;
                trial.Summons += step.Summons;
                trial.Ultras += step.Ultras;

                if (!AnyAlive(heroes))
                {
                    trial.Wiped = true;
                    break;
                }

                if (step.EnemiesAlive)
                {
                    // Out of turns with the room still standing: not a wipe, but not a clear either.
                    trial.Stalemate = true;
                    break;
                }

                trial.RoomsCleared++;

                if (restAfter.Contains(i))
                {
                    Rest(heroes, settings.RestHealFraction);
                    // A refuge restores ability charges, as it does in the game (RoomActionUI.ApplyRest).
                    // Summon charges are not restored there (owner, 2026-11-04).
                    RefillCharges(heroes);
                }

                if (settings.Policy == SimPolicy.Adaptive)
                {
                    ReviveBetweenRooms(heroes, settings, ref revivesLeft, trial);
                    DrinkBetweenRooms(heroes, settings, ref potionsLeft, trial);
                }
            }

            int maxHealthPool = 0;
            int remaining = 0;
            foreach (var hero in heroes)
            {
                maxHealthPool += hero.Effective[StatType.MaxHealth];
                remaining += Mathf.Max(0, hero.Stats != null ? hero.Stats.Health : 0);
                if (!hero.IsAlive)
                {
                    trial.HeroDeaths++;
                }
            }
            if (!trial.Wiped && !trial.Stalemate && maxHealthPool > 0)
            {
                trial.EndHealthFraction = (float)remaining / maxHealthPool;
            }

            return trial;
        }

        /// <summary>Empties every hero's ability charges for a floor that is not the run's first: they
        /// are a run resource, and assuming none are left errs hard.</summary>
        private static void DrainAbilityCharges(List<SimUnit> heroes)
        {
            foreach (var hero in heroes)
            {
                if (hero?.MagicSlots == null)
                {
                    continue;
                }
                foreach (var slot in hero.MagicSlots)
                {
                    if (slot != null)
                    {
                        slot.Charges = 0;
                    }
                }
            }
        }

        /// <summary>Empties every hero's summon charges: a floor where the level's one summon is not in
        /// hand (spent earlier, or saved for the finale).</summary>
        private static void DrainSummonCharges(List<SimUnit> heroes)
        {
            foreach (var hero in heroes)
            {
                if (hero == null)
                {
                    continue;
                }
                if (hero.Summons != null)
                {
                    foreach (var summon in hero.Summons)
                    {
                        if (summon != null)
                        {
                            summon.Charges = 0;
                        }
                    }
                }
            }
        }

        private static void RefillCharges(List<SimUnit> heroes)
        {
            foreach (var hero in heroes)
            {
                if (hero == null)
                {
                    continue;
                }
                if (hero.MagicSlots != null)
                {
                    foreach (var slot in hero.MagicSlots)
                    {
                        if (slot != null)
                        {
                            slot.Charges = slot.MaxCharges;
                        }
                    }
                }
            }
        }

        private static bool MayDrink(SimSettings settings, int potionsLeft, SimUnit wounded)
        {
            return settings.PotionHealAmount > 0
                && PotionUse.MayDrink(potionsLeft, settings.PotionReserve, HealthFraction(wounded));
        }

        /// <summary>Between rooms the walking party's Revive Potion reaches anyone still down - one who
        /// fell before a fight's own revive could reach them (<c>PotionWindow</c>).</summary>
        private static void ReviveBetweenRooms(List<SimUnit> heroes, FloorSimSettings settings, ref int revivesLeft,
            FloorTrial trial)
        {
            foreach (var hero in heroes)
            {
                if (revivesLeft <= 0)
                {
                    return;
                }
                if (hero == null || hero.IsAlive)
                {
                    continue;
                }
                revivesLeft--;
                trial.RevivesUsed++;
                ReviveEffectExecutor.StandUp(hero, ReviveEffectExecutor.HealthFor(hero, settings.RevivePercent), hero, null, null);
            }
        }

        /// <summary>Between rooms a potion costs no turn, so the wounded drink there before the next
        /// fight rather than in it (<c>PotionWindow</c>).</summary>
        private static void DrinkBetweenRooms(List<SimUnit> heroes, FloorSimSettings settings, ref int potionsLeft,
            FloorTrial trial)
        {
            while (true)
            {
                var wounded = MostWounded(heroes);
                if (wounded == null || HealthFraction(wounded) > settings.HealThreshold
                    || !MayDrink(settings, potionsLeft, wounded))
                {
                    return;
                }
                potionsLeft--;
                trial.PotionsUsed++;
                HealthOps.Heal(wounded, settings.PotionHealAmount, new HealthSource(wounded, HealthCause.Item), null);
            }
        }

        /// <summary>Starts every hero at <paramref name="fraction"/> of their bar, for a floor that is
        /// not the run's first. Never below 1: the average says hurt, not dead.</summary>
        private static void WoundTo(List<SimUnit> heroes, float fraction)
        {
            if (fraction >= 1f)
            {
                return;
            }

            foreach (var hero in heroes)
            {
                if (hero == null || hero.Stats == null)
                {
                    continue;
                }
                int health = Mathf.Max(1, Mathf.RoundToInt(hero.Effective[StatType.MaxHealth] * fraction));
                HealthOps.Set(hero, health, new HealthSource(null, HealthCause.Refill), null);
            }
        }

        /// <summary>
        /// The room a summon's charge is held for: the one with a boss in it (the last such room),
        /// otherwise the one whose enemies bring the most health times attack. -1 for no rooms.
        /// </summary>
        public static int PickSummonRoom(IList<IList<SimUnit>> rooms)
        {
            if (rooms == null || rooms.Count == 0)
            {
                return -1;
            }

            int boss = -1;
            int heaviest = -1;
            float heaviestWeight = -1f;
            for (int i = 0; i < rooms.Count; i++)
            {
                var room = rooms[i];
                if (room == null)
                {
                    continue;
                }
                float weight = 0f;
                foreach (var enemy in room)
                {
                    if (enemy == null)
                    {
                        continue;
                    }
                    if (enemy.IsBoss)
                    {
                        boss = i;
                    }
                    weight += enemy.Effective[StatType.MaxHealth] * Mathf.Max(1, enemy.GetEffectiveAttackPower());
                }
                if (weight > heaviestWeight)
                {
                    heaviestWeight = weight;
                    heaviest = i;
                }
            }
            return boss >= 0 ? boss : heaviest;
        }

        /// <summary>
        /// A refuge: every living hero regains <paramref name="fraction"/> of their bar, clamped to
        /// it. The dead stay dead - a refuge is not a revive.
        /// </summary>
        private static void Rest(List<SimUnit> heroes, float fraction)
        {
            if (fraction <= 0f)
            {
                return;
            }

            foreach (var hero in heroes)
            {
                if (hero == null || hero.Stats == null || !hero.IsAlive)
                {
                    continue;
                }
                int max = hero.Effective[StatType.MaxHealth];
                if (max <= 0)
                {
                    continue;
                }
                int healed = Mathf.Max(1, Mathf.FloorToInt(max * fraction));
                HealthOps.Heal(hero, healed, new HealthSource(null, HealthCause.Rest), null);
            }
        }

        /// <summary>
        /// Which room indices a refuge follows, spread as evenly as the count allows. Never the last
        /// room (nothing comes after it to spend the health on) and never before the first fight.
        /// </summary>
        private static HashSet<int> RestPoints(int roomCount, int restRooms)
        {
            var points = new HashSet<int>();
            if (roomCount <= 1 || restRooms <= 0)
            {
                return points;
            }

            int usable = Mathf.Min(restRooms, roomCount - 1);
            for (int r = 1; r <= usable; r++)
            {
                int index = Mathf.Clamp(Mathf.RoundToInt((float)r * roomCount / (usable + 1)) - 1,
                    0, roomCount - 2);
                points.Add(index);
            }
            return points;
        }

        // ---------------------------------------------------------------- hero turns

        private static void TakeHeroTurn(
            SimUnit hero,
            List<SimUnit> heroes,
            List<SimUnit> side,
            List<SimUnit> enemies,
            CombatBuffTracker buffTracker,
            MagicTagTracker tagTracker,
            ComboDetector comboDetector,
            EffectResolver resolver,
            SimSettings settings,
            ref int potionsLeft,
            TrialResult result,
            bool summonsAllowed,
            Dictionary<SimUnit, int> summonTurnsLeft,
            bool allyOut,
            SimUltras ultras,
            SimAllies allies,
            TurnManager turnManager,
            out SimSummonSlot unitCalled)
        {
            unitCalled = null;

            // Silence disables the Magic command outright in the live game
            // (RoomActionUI.BuildCommandMenu). The enemy side of the same gate lives in
            // EnemyActionPlanner; without this the model reads a silenced party as still casting, so
            // it would over-rate the party against exactly the enemy Silence exists to make dangerous.
            // A potion is still reachable — it is an item, not a cast.
            bool silenced = buffTracker.HasStatusEffect(hero, BuffType.Silenced);

            // Counted down on every turn the summoner takes - a potion turn and a silenced turn
            // included - because the buff it is waiting out ticks on all of them.
            bool summonReady = CountDownSummonWait(hero, summonTurnsLeft) <= 0;

            // A fallen ally comes first: a Revive (the Cleric's) on whoever fell in this fight.
            if (settings.Policy != SimPolicy.AttackOnly && !silenced && resolver.FallenAllies != null)
            {
                var fallen = resolver.FallenAllies(hero);
                var reviveSlot = fallen.Count > 0 ? FindSlot(hero, SpellEffectType.Revive) : null;
                if (reviveSlot != null)
                {
                    reviveSlot.Charges--;
                    result.Casts++;
                    var targets = reviveSlot.Magic.TargetType == MagicTargetType.AllAllies
                        ? side.FindAll(u => u.IsAlive).ConvertAll(u => (ICombatUnit)u)
                        : new List<ICombatUnit> { fallen[0] };
                    resolver.Execute(new SpellcastAction { Magic = reviveSlot.Magic, Caster = hero, Targets = targets },
                        buffTracker, tagTracker, comboDetector, 0, 0, null);
                    return;
                }
            }

            // No Revive spell to hand: a Revive Potion on the first of the fallen, as the bot does.
            if (settings.Policy == SimPolicy.Adaptive && result.RevivesLeft > 0 && resolver.FallenAllies != null)
            {
                var fallen = resolver.FallenAllies(hero);
                if (fallen.Count > 0)
                {
                    result.RevivesLeft--;
                    result.RevivesUsed++;
                    ReviveEffectExecutor.StandUp(fallen[0], ReviveEffectExecutor.HealthFor(fallen[0], settings.RevivePercent),
                        hero, buffTracker, buffTracker.Events);
                    return;
                }
            }

            if (settings.Policy == SimPolicy.Adaptive)
            {
                var wounded = MostWounded(heroes);
                if (wounded != null && HealthFraction(wounded) <= settings.HealThreshold)
                {
                    if (MayDrink(settings, potionsLeft, wounded))
                    {
                        potionsLeft--;
                        result.PotionsUsed++;
                        HealthOps.Heal(wounded, settings.PotionHealAmount,
                            new HealthSource(hero, HealthCause.Item), buffTracker.Events);
                        return;
                    }

                    var healSlot = silenced ? null : FindSlot(hero, SpellEffectType.Heal);
                    if (healSlot != null)
                    {
                        Cast(hero, healSlot, side, enemies, buffTracker, tagTracker, comboDetector, resolver, result);
                        return;
                    }
                }
            }

            // Ultra (COMBAT_DEPTH §13): the turn the gauge is full - a comeback move, held for
            // nothing because the gauge starts every fight empty. Then, while a form lasts, its
            // ability is free and is the turn. Both are commands, not casts, so Silence leaves the
            // Ultra open; the form's ability is a cast and Silence closes it.
            if (settings.Policy != SimPolicy.AttackOnly && ultras != null && settings.UseUltras)
            {
                var ready = ultras.Ready(hero, heroes, allies, resolver.FallenAllies);
                if (ready != null)
                {
                    ultras.Use(hero, ready, side, enemies, buffTracker, resolver, heroes, allies, turnManager);
                    return;
                }
                var formAttack = silenced ? null : ultras.FormAttack(hero);
                var formTarget = formAttack != null ? WeakestAlive(enemies) : null;
                if (formTarget != null)
                {
                    resolver.Execute(new SpellcastAction
                    {
                        Magic = formAttack, Caster = hero, Targets = new List<ICombatUnit> { formTarget }
                    }, buffTracker);
                    return;
                }
            }

            // Summon (section 4b): in the room the charge is held for, at the summoner's first turn,
            // and again only once the last one has run its course - counted in the summoner's own
            // turns, the same clock a buff's duration ticks on. A buff cast on the summoner's own
            // turn skips that turn's tick (CombatBuffTracker.BeginTurn), so it lasts exactly
            // LongestDuration more of their turns. Silence blocks it, as it blocks casting.
            // A party-replacing summon answers a wind-up (or opens a room nothing in telegraphs).
            // Checked first, because the moment it waits for is the one worth a whole charge; the
            // caller builds the unit and freezes the party.
            if (settings.Policy != SimPolicy.AttackOnly && !silenced && summonsAllowed && hero.Summons != null
                && ReplacementWanted(enemies))
            {
                var replacement = hero.Summons.Find(s => s.CanUse && s.IsReplacement);
                if (replacement != null)
                {
                    replacement.Charges--;
                    result.Summons++;
                    unitCalled = replacement;
                    return;
                }
            }

            // An ally (SummonKind.JoinParty) is called whenever this hero has none out: it is a body
            // on the field for its whole stay, so holding it back buys nothing. The caller builds it.
            if (settings.Policy != SimPolicy.AttackOnly && !silenced && summonsAllowed && hero.Summons != null)
            {
                // One of each kind: any ally summon this hero has not got out, and can pay for.
                var ally = hero.Summons.Find(s => s.CanUse && s.IsAlly && (allies == null || !allies.HasOut(hero, s.Summon))
                                                  && SummonOps.CanAfford(s.Summon, hero));
                if (ally != null)
                {
                    PayBlood(hero, ally.Summon, buffTracker.Events);
                    ally.Charges--;
                    result.Summons++;
                    unitCalled = ally;
                    return;
                }
            }

            if (settings.Policy != SimPolicy.AttackOnly && !silenced && summonsAllowed && hero.Summons != null && summonReady)
            {
                // A summon that revives one ally waits for someone to have fallen.
                var summon = hero.Summons.Find(s => s.CanUse && s.IsSpecialAttack
                    && (s.Summon.TargetType != MagicTargetType.FallenAlly
                        || (resolver.FallenAllies != null && resolver.FallenAllies(hero).Count > 0)));
                if (summon != null)
                {
                    Summon(hero, summon, side, enemies, buffTracker, resolver, result, tagTracker, comboDetector);
                    summonTurnsLeft[hero] = Mathf.Max(1, summon.LongestDuration);
                    return;
                }
            }

            if (settings.Policy != SimPolicy.AttackOnly && !silenced)
            {
                var damageSlot = BestDamageSlot(hero, enemies, buffTracker);
                var multiCastSlot = ultras != null && ultras.MultiCastReady(hero)
                    ? BestDamageSlot(hero, enemies, buffTracker, anyCharges: true)
                    : null;
                if (multiCastSlot != null)
                {
                    MultiCast(hero, multiCastSlot, side, enemies, buffTracker, tagTracker, comboDetector, resolver, result,
                        FocusOps.Casts(ultras.Focus.Spend(hero)));
                    return;
                }
                if (damageSlot != null)
                {
                    Cast(hero, damageSlot, side, enemies, buffTracker, tagTracker, comboDetector, resolver, result);
                    return;
                }
            }

            var target = WeakestAlive(enemies);
            if (target != null)
            {
                ResolveAttack(hero, target, buffTracker);
            }
        }

        /// <summary>The Mage's MultiCast, as <c>CombatManager.ExecuteMultiCast</c> resolves it: no charge,
        /// <paramref name="casts"/> casts, each aimed afresh at whoever stands.</summary>
        private static void MultiCast(
            SimUnit caster,
            SimMagicSlot slot,
            List<SimUnit> heroes,
            List<SimUnit> enemies,
            CombatBuffTracker buffTracker,
            MagicTagTracker tagTracker,
            ComboDetector comboDetector,
            EffectResolver resolver,
            TrialResult result,
            int casts)
        {
            result.Casts++;
            for (int i = 0; i < casts; i++)
            {
                var targets = ResolveTargets(slot.Magic, caster, heroes, enemies);
                if (targets.Count == 0)
                {
                    return;
                }
                ResolveHeroCast(slot.Magic, caster, targets, enemies, buffTracker, tagTracker, comboDetector, resolver);
            }
        }

        private static void Cast(
            SimUnit caster,
            SimMagicSlot slot,
            List<SimUnit> heroes,
            List<SimUnit> enemies,
            CombatBuffTracker buffTracker,
            MagicTagTracker tagTracker,
            ComboDetector comboDetector,
            EffectResolver resolver,
            TrialResult result)
        {
            var targets = ResolveTargets(slot.Magic, caster, heroes, enemies);
            if (targets.Count == 0)
            {
                var fallback = WeakestAlive(enemies);
                if (fallback != null)
                {
                    ResolveAttack(caster, fallback, buffTracker);
                }
                return;
            }

            slot.Charges--;
            result.Casts++;

            ResolveHeroCast(slot.Magic, caster, targets, enemies, buffTracker, tagTracker, comboDetector, resolver);
        }

        /// <summary>One hero cast, as <c>CombatManager.ExecuteCastAction</c> resolves it: on its targets, or -
        /// for a many-shot ability (<see cref="MagicSO.RandomHits"/>) - once per shot at a random standing enemy.</summary>
        private static void ResolveHeroCast(
            MagicSO magic,
            SimUnit caster,
            List<ICombatUnit> targets,
            List<SimUnit> enemies,
            CombatBuffTracker buffTracker,
            MagicTagTracker tagTracker,
            ComboDetector comboDetector,
            EffectResolver resolver)
        {
            if (!magic.HasRandomHits)
            {
                resolver.Execute(new SpellcastAction { Magic = magic, Caster = caster, Targets = targets },
                    buffTracker, tagTracker, comboDetector, 0, 0, null);
                return;
            }
            for (int hit = 0; hit < magic.RandomHits; hit++)
            {
                var standing = enemies.FindAll(e => e.IsAlive);
                if (standing.Count == 0)
                {
                    return;
                }
                var shot = new List<ICombatUnit> { standing[UnityEngine.Random.Range(0, standing.Count)] };
                resolver.Execute(new SpellcastAction { Magic = magic, Caster = caster, Targets = shot },
                    buffTracker, tagTracker, comboDetector, 0, 0, null);
            }
        }

        /// <summary>
        /// One of <paramref name="unit"/>'s turns passes for its summon wait. Returns the wait as it
        /// stood <i>before</i> this turn: 0 means the last summon has run its course. Called on every
        /// turn the unit gets, skipped (Frozen) turns included, because buffs tick on those too.
        /// </summary>
        private static int CountDownSummonWait(ICombatUnit unit, Dictionary<SimUnit, int> waits)
        {
            var sim = unit as SimUnit;
            if (sim == null || waits == null || !waits.TryGetValue(sim, out int waiting))
            {
                return 0;
            }
            if (waiting > 0)
            {
                waits[sim] = waiting - 1;
            }
            return waiting;
        }

        /// <summary>A summon resolves through the same resolver an ability does, with no tags, no
        /// combo and no Forge bonus - exactly <c>CombatManager.ExecuteSummonAction</c>.</summary>
        private static void Summon(
            SimUnit caster,
            SimSummonSlot slot,
            List<SimUnit> heroes,
            List<SimUnit> enemies,
            CombatBuffTracker buffTracker,
            EffectResolver resolver,
            TrialResult result,
            MagicTagTracker tagTracker = null,
            ComboDetector comboDetector = null)
        {
            PayBlood(caster, slot.Summon, buffTracker.Events);
            slot.Charges--;
            result.Summons++;
            var targets = ResolveTargets(slot.Castable, caster, heroes, enemies);
            // A summon that revives one ally lands on the first of the fallen, as the player would pick.
            if (slot.Castable.TargetType == MagicTargetType.FallenAlly)
            {
                var fallen = resolver.FallenAllies != null ? resolver.FallenAllies(caster) : new List<ICombatUnit>();
                targets = fallen.Count > 0 ? new List<ICombatUnit> { fallen[0] } : new List<ICombatUnit>();
            }
            // A summon authored to lay tags (Glacius's Ice) lays them, as CombatManager.ExecuteSummonAction does.
            bool tags = slot.Summon != null && slot.Summon.UsesTags;
            resolver.Execute(new SpellcastAction { Magic = slot.Castable, Caster = caster, Targets = targets }, buffTracker,
                tags ? tagTracker : null, tags ? comboDetector : null);

            // What it gives the party (Glacius's frost hide).
            var party = SummonOps.BuildPartyCastable(slot.Summon, slot.Grant);
            if (party != null)
            {
                resolver.Execute(new SpellcastAction
                {
                    Magic = party, Caster = caster, Targets = heroes.FindAll(h => h.IsAlive).ConvertAll(h => (ICombatUnit)h)
                }, buffTracker);
                Object.DestroyImmediate(party);
            }

            // The part that lands on one target at random (the Abyssal Nightmare's Silence).
            var random = SummonOps.BuildRandomCastable(slot.Summon, slot.Grant);
            if (random != null)
            {
                var pool = targets.FindAll(t => t != null && t.IsAlive);
                if (pool.Count > 0)
                {
                    resolver.Execute(new SpellcastAction
                    {
                        Magic = random, Caster = caster, Targets = new List<ICombatUnit> { pool[Random.Range(0, pool.Count)] }
                    }, buffTracker);
                }
                Object.DestroyImmediate(random);
            }
        }

        /// <summary>A summon's blood price (the Blood Idol), floor 1 - as <c>CombatManager</c> takes it.</summary>
        private static void PayBlood(SimUnit summoner, SummonSO summon, CombatEvents events)
        {
            int cost = SummonOps.HealthCost(summon, summoner);
            if (cost > 0)
            {
                HealthOps.Pay(summoner, cost, new HealthSource(summoner, HealthCause.Cost), events);
            }
        }

        private static List<ICombatUnit> ResolveTargets(
            MagicSO magic,
            SimUnit caster,
            List<SimUnit> heroes,
            List<SimUnit> enemies)
        {
            var targets = new List<ICombatUnit>();

            switch (magic.TargetType)
            {
                case MagicTargetType.SingleEnemy:
                {
                    var target = WeakestAlive(enemies);
                    if (target != null)
                    {
                        targets.Add(target);
                    }
                    break;
                }
                case MagicTargetType.AllEnemies:
                    foreach (var enemy in enemies)
                    {
                        if (enemy.IsAlive)
                        {
                            targets.Add(enemy);
                        }
                    }
                    break;
                case MagicTargetType.Self:
                    targets.Add(caster);
                    break;
                case MagicTargetType.SingleAlly:
                {
                    var ally = MostWounded(heroes) ?? caster;
                    targets.Add(ally);
                    break;
                }
                case MagicTargetType.AllAllies:
                    foreach (var hero in heroes)
                    {
                        if (hero.IsAlive)
                        {
                            targets.Add(hero);
                        }
                    }
                    break;
            }

            return targets;
        }

        private static SimMagicSlot FindSlot(SimUnit hero, SpellEffectType effectType)
        {
            foreach (var slot in hero.MagicSlots)
            {
                if (slot.CanCast && slot.Magic.HasEffectType(effectType))
                {
                    return slot;
                }
            }
            return null;
        }

        /// <summary>The castable damage slot that would land the most damage on the weakest enemy.</summary>
        private static SimMagicSlot BestDamageSlot(SimUnit hero, List<SimUnit> enemies, CombatBuffTracker buffTracker, bool anyCharges = false)
        {
            var target = WeakestAlive(enemies);
            if (target == null)
            {
                return null;
            }

            SimMagicSlot best = null;
            float bestDamage = BasicAttackDamage(hero, target, buffTracker);

            foreach (var slot in hero.MagicSlots)
            {
                if (slot.Magic == null || (!slot.CanCast && !anyCharges) || !slot.Magic.HasEffectType(SpellEffectType.Damage))
                {
                    continue;
                }

                float damage = EstimateMagicDamage(hero, slot, target, buffTracker);
                if (damage > bestDamage)
                {
                    bestDamage = damage;
                    best = slot;
                }
            }

            return best;
        }

        private static float EstimateMagicDamage(SimUnit caster, SimMagicSlot slot, SimUnit target, CombatBuffTracker buffTracker)
        {
            float total = 0f;
            // The Forge no longer upgrades abilities (HUB.md §3c); the grid does, through the caster's
            // MagicUpgrade nodes - the same grant EffectResolver folds in at the cast.
            var upgrades = EffectResolver.UpgradesOf(slot.Magic, caster);
            int powerBonus = upgrades != null ? upgrades.PowerBonus : 0;
            int attackBonus = buffTracker.GetBuffAmount(caster, caster.AttackStat);
            // A physical ability reaches the target only when the caster does not miss (Blind) and
            // the target does not dodge; magic always reaches.
            float hit = slot.Magic.IsPhysicalAttack()
                ? DefenseRules.HitChance(BlindedBuffHandler.IsBlinded(buffTracker, caster), target)
                : 1f;
            float crit = 1f + EffectResolver.CritChanceWith(slot.Magic, caster) * (CombatManager.CritMultiplier - 1f);

            foreach (var effect in slot.Magic.Effects)
            {
                if (effect.EffectType != SpellEffectType.Damage || effect.UnlockLevel > 0)
                {
                    continue;
                }

                int raw;
                if (effect.PowerMode == PowerMode.PercentOfMaxHealth)
                {
                    // Percentage damage reads the target's bar and takes no upgrade bonus, matching
                    // EffectResolver.ApplyPowerBonus.
                    raw = SpellPower.PercentOfMaxHealth(effect.Power, target);
                }
                else if (effect.PowerMode == PowerMode.Flat)
                {
                    raw = effect.Power + powerBonus;
                }
                else
                {
                    raw = caster.GetEffectiveAttackPower() + attackBonus + effect.Power + powerBonus;
                }

                var defenseStat = DefenseRules.DefenseStatFor(effect.ScalingStat);
                int defense = target.GetEffectiveStat(defenseStat) + buffTracker.GetBuffAmount(target, defenseStat);
                total += DamageCalculator.Calculate(
                    raw, defense, effect.DamageType, target.Resistances,
                    buffTracker.GetResistanceBonus(target, effect.DamageType));
            }

            return total * hit * crit;
        }

        private static float BasicAttackDamage(SimUnit attacker, SimUnit target, CombatBuffTracker buffTracker)
        {
            int attackBonus = buffTracker.GetBuffAmount(attacker, attacker.AttackStat);
            int defense = target.GetEffectiveStat(StatType.Endurance) + buffTracker.GetBuffAmount(target, StatType.Endurance);
            float outgoing = attacker.OutgoingDamage != null ? attacker.OutgoingDamage.AttackFactor : 1f;
            return DamageCalculator.Calculate(
                Mathf.RoundToInt((attacker.GetEffectiveAttackPower() + attackBonus) * outgoing), defense, attacker.AttackDamageType,
                target.Resistances, buffTracker.GetResistanceBonus(target, attacker.AttackDamageType))
                * DefenseRules.HitChance(BlindedBuffHandler.IsBlinded(buffTracker, attacker), target);
        }

        // ---------------------------------------------------------------- enemy turns

        private static void TakeEnemyTurn(
            SimUnit enemy,
            List<SimUnit> heroes,
            List<SimUnit> enemies,
            CombatBuffTracker buffTracker,
            TurnManager turnManager)
        {
            var behavior = enemy.Behavior != null
                ? enemy.Behavior
                : EnemyBehaviorSO.BuiltInPreset(enemy.Archetype);

            var context = new EnemyCombatContext
            {
                Heroes = AliveAs(heroes),
                Allies = AliveAsExcept(enemies, enemy),
                BuffTracker = buffTracker,
                ChargingEntryIndex = enemy.ChargingEntryIndex,
                SelfTurnCount = enemy.TurnsTaken,
                Spells = enemy.Definition != null ? enemy.Definition.Spells : null,
                Guards = buffTracker.Events != null ? buffTracker.Events.Guards : null,
                OpenSlots = EnemyFormation.DesignMax - CountAlive(enemies),
                ActionUses = enemy.ActionUses
            };

            // The same planner call CombatManager.ExecuteEnemyTurn makes, so there is no second
            // decision implementation to drift.
            var decision = EnemyActionPlanner.Plan(
                enemy, context, behavior, EnemyPlanRolls.Random(behavior.Actions.Count));

            switch (decision.Type)
            {
                case EnemyActionType.CastMagic:
                    enemy.ChargingEntryIndex = -1;
                    enemy.ChargeTarget = null;
                    ResolveCast(enemy, decision, buffTracker);
                    break;

                case EnemyActionType.ChargeCast:
                    enemy.ChargingEntryIndex = decision.EntryIndex;
                    enemy.ChargeTarget = null;
                    break;

                case EnemyActionType.ChargeHeavy:
                    enemy.ChargingEntryIndex = decision.EntryIndex;
                    enemy.ChargeTarget = decision.Target;
                    break;

                case EnemyActionType.HeavyAttack:
                {
                    var target = enemy.ChargeTarget as SimUnit;
                    if (target == null || !target.IsAlive)
                    {
                        target = RandomAlive(heroes);
                    }
                    enemy.ChargingEntryIndex = -1;
                    enemy.ChargeTarget = null;
                    if (target != null)
                    {
                        ResolveAttack(enemy, target, buffTracker, decision.Multiplier);
                    }
                    break;
                }

                case EnemyActionType.ChargeAoe:
                    enemy.ChargingEntryIndex = decision.EntryIndex;
                    enemy.ChargeTarget = null;
                    break;

                case EnemyActionType.AoeAttack:
                {
                    enemy.ChargingEntryIndex = -1;
                    enemy.ChargeTarget = null;
                    foreach (var hero in heroes)
                    {
                        if (hero.IsAlive)
                        {
                            ResolveAttack(enemy, hero, buffTracker, decision.Multiplier);
                        }
                    }
                    break;
                }

                case EnemyActionType.Heal:
                {
                    var target = decision.Target;
                    if (target != null && target.IsAlive)
                    {
                        HealthOps.Heal(target, decision.Amount, new HealthSource(enemy, HealthCause.EnemyHeal), buffTracker.Events);
                    }
                    break;
                }

                case EnemyActionType.Debuff:
                {
                    var target = decision.Target;
                    if (target != null && target.IsAlive && AfflictionRules.Lands(decision.ApplyChance))
                    {
                        buffTracker.ApplyBuff(target, decision.DebuffStat, -decision.Amount, decision.Duration);
                    }
                    break;
                }

                // The three verbs of COMBAT_DEPTH section 12, resolved as CombatManager resolves them.
                case EnemyActionType.BuffAlly:
                {
                    var target = decision.Target;
                    if (target != null && target.IsAlive)
                    {
                        buffTracker.ApplyBuff(target, decision.DebuffStat, decision.Amount, decision.Duration);
                    }
                    break;
                }

                case EnemyActionType.Guard:
                {
                    var target = decision.Target;
                    if (target != null && target.IsAlive && buffTracker.Events != null)
                    {
                        buffTracker.Events.Guards.Cover(target, enemy);
                        if (decision.Amount > 0)
                        {
                            buffTracker.ApplyBuff(enemy, StatType.Endurance, decision.Amount, decision.Duration);
                        }
                    }
                    break;
                }

                case EnemyActionType.Summon:
                    CallIn(enemy, decision, enemies, turnManager);
                    break;

                default:
                {
                    var target = decision.Target as SimUnit;
                    if (target == null || !target.IsAlive)
                    {
                        target = RandomAlive(heroes);
                    }
                    if (target != null)
                    {
                        ResolveAttack(enemy, target, buffTracker, decision.Multiplier);
                    }
                    break;
                }
            }

            enemy.TurnsTaken++;
        }

        /// <summary>
        /// An enemy's Summon: counts the use, then adds up to the decision's count of fresh bodies at the
        /// summoner's level tuning, capped at the stage's five, each waiting a full turn of its own -
        /// <c>CombatManager.ExecuteEnemySummon</c>'s rules.
        /// </summary>
        public static int CallIn(SimUnit summoner, EnemyDecision decision, List<SimUnit> enemies, TurnManager turnManager)
        {
            if (decision.EntryIndex >= 0)
            {
                summoner.ActionUses.TryGetValue(decision.EntryIndex, out int used);
                summoner.ActionUses[decision.EntryIndex] = used + 1;
            }
            int called = 0;
            foreach (var kind in decision.SummonedBodies())
            {
                if (CountAlive(enemies) >= EnemyFormation.DesignMax)
                {
                    break;
                }
                var body = SimUnit.FromEnemy(kind, summoner.Tuning);
                body.IsSummoned = true;
                enemies.Add(body);
                turnManager?.AddUnit(body, actsNext: false);
                called++;
            }
            return called;
        }

        private static int CountAlive(List<SimUnit> units)
        {
            int count = 0;
            foreach (var unit in units)
            {
                if (unit != null && unit.IsAlive)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// Resolves an enemy cast through the real <see cref="EffectResolver"/> — the same call
        /// <c>CombatManager.ExecuteEnemyCast</c> makes, with the same arguments: no upgrade bonus, no
        /// upgrade level, no tag tracker or combo detector, and the level's spell-power scale. That
        /// reuse is the point; a second implementation here would be free to drift.
        /// </summary>
        private static void ResolveCast(SimUnit enemy, EnemyDecision decision, CombatBuffTracker buffTracker)
        {
            var targets = new List<ICombatUnit>();
            foreach (var target in decision.MagicTargets)
            {
                if (target != null && target.IsAlive)
                {
                    targets.Add(target);
                }
            }

            if (decision.Magic == null || targets.Count == 0)
            {
                return;
            }

            var action = new SpellcastAction
            {
                Magic = decision.Magic,
                Caster = enemy,
                Targets = targets
            };

            float powerScale = LevelEnemyTuning.MagicPowerScaleFor(enemy.Definition, enemy.Tuning);
            CastResolver.Execute(action, buffTracker, null, null, 0, 0, null, powerScale);
        }

        /// <summary>
        /// One basic attack, byte for byte the same arithmetic as <c>CombatManager.ExecuteAttack</c>
        /// (buff bonuses, multiplier rounding, defense, resistance, then the crit roll).
        /// </summary>
        public static int ResolveAttack(SimUnit attacker, SimUnit target, CombatBuffTracker buffTracker, float multiplier = 1f)
        {
            // A rider's blows land on her mech, as in CombatManager.ExecuteAttack (GuardTable).
            if (buffTracker.Events != null && buffTracker.Events.Guards.Redirect(target) is SimUnit guard)
            {
                target = guard;
            }
            if (DefenseRules.RollMiss(BlindedBuffHandler.IsBlinded(buffTracker, attacker)))
            {
                buffTracker.Events?.Publish(new HitAvoided { Attacker = attacker, Target = target, Dodged = false });
                return 0;
            }
            if (DefenseRules.RollDodge(target))
            {
                buffTracker.Events?.Publish(new HitAvoided { Attacker = attacker, Target = target, Dodged = true });
                return 0;
            }

            int attackBonus = buffTracker.GetBuffAmount(attacker, attacker.AttackStat);
            int defenseBonus = buffTracker.GetBuffAmount(target, StatType.Endurance);
            float outgoing = attacker.OutgoingDamage != null ? attacker.OutgoingDamage.AttackFactor : 1f;
            int rawAttack = Mathf.RoundToInt((attacker.GetEffectiveAttackPower() + attackBonus) * multiplier * outgoing);
            int defense = target.GetEffectiveStat(StatType.Endurance) + defenseBonus;
            int damage = DamageCalculator.Calculate(
                rawAttack, defense, attacker.AttackDamageType, target.Resistances,
                buffTracker.GetResistanceBonus(target, attacker.AttackDamageType));

            bool crit = damage > 0 && CritRules.RollCrit(attacker);
            if (crit)
            {
                damage = CritRules.Apply(damage);
            }

            // Absorbed (negative) heals, clamped to the target's maximum - the same HealthOps call, and
            // so the same rule, as CombatManager.ExecuteAttack.
            var hit = HealthOps.Damage(target, damage,
                new HealthSource(attacker, HealthCause.Attack, attacker.AttackDamageType, crit), buffTracker.Events);
            return damage < 0 ? -hit.Healed : damage;
        }

        // ---------------------------------------------------------------- helpers

        private static bool SkipsTurn(ICombatUnit unit, CombatBuffTracker buffTracker)
        {
            foreach (var statusEffect in buffTracker.GetActiveStatusEffects(unit))
            {
                var handler = BuffHandlerRegistry.Get(statusEffect);
                if (handler != null && handler.SkipsTurn)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool AnyAlive(List<SimUnit> units)
        {
            foreach (var unit in units)
            {
                if (unit.IsAlive)
                {
                    return true;
                }
            }
            return false;
        }

        private static List<ICombatUnit> AliveAs(List<SimUnit> units)
        {
            var alive = new List<ICombatUnit>();
            foreach (var unit in units)
            {
                if (unit.IsAlive)
                {
                    alive.Add(unit);
                }
            }
            return alive;
        }

        private static List<ICombatUnit> AliveAsExcept(List<SimUnit> units, SimUnit exclude)
        {
            var alive = new List<ICombatUnit>();
            foreach (var unit in units)
            {
                if (unit.IsAlive && unit != exclude)
                {
                    alive.Add(unit);
                }
            }
            return alive;
        }

        private static SimUnit RandomAlive(List<SimUnit> units)
        {
            var alive = new List<SimUnit>();
            foreach (var unit in units)
            {
                if (unit.IsAlive)
                {
                    alive.Add(unit);
                }
            }
            if (alive.Count == 0)
            {
                return null;
            }
            return alive[Random.Range(0, alive.Count)];
        }

        private static SimUnit WeakestAlive(List<SimUnit> units)
        {
            SimUnit best = null;
            foreach (var unit in units)
            {
                if (!unit.IsAlive)
                {
                    continue;
                }
                if (best == null || unit.Stats.Health < best.Stats.Health)
                {
                    best = unit;
                }
            }
            return best;
        }

        private static SimUnit MostWounded(List<SimUnit> units)
        {
            SimUnit best = null;
            float bestFraction = 1f;
            foreach (var unit in units)
            {
                if (!unit.IsAlive || unit.Stats.MaxHealth <= 0)
                {
                    continue;
                }
                float fraction = HealthFraction(unit);
                if (fraction < bestFraction)
                {
                    bestFraction = fraction;
                    best = unit;
                }
            }
            return best;
        }

        private static float HealthFraction(SimUnit unit)
        {
            if (unit == null || unit.Stats == null || unit.Stats.MaxHealth <= 0)
            {
                return 1f;
            }
            return (float)unit.Stats.Health / unit.Stats.MaxHealth;
        }
    }
}
