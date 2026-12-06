using System.Collections.Generic;
using Assets.Scripts.Dungeon;
using Assets.Scripts.Heroes;
using Assets.Scripts.Items;
using Assets.Scripts.UnitStats;
using UnityEngine;

namespace Assets.Scripts.Balance
{
    /// <summary>
    /// One investment mix, measured: a party width, an XP budget per hero and a gold budget spent on
    /// gear, with what that mix does to a floor.
    ///
    /// <para><see cref="Cost"/> is the three axes reduced to one number so tiers can be compared, in
    /// the exchange rate the design is stated in — <c>BalanceRulesSO.HeroXpEquivalent</c> XP per
    /// hero past <see cref="PartySlots.FreeWidth"/>, and
    /// <c>BalanceRulesSO.InvestmentPointsPerGold</c> points per gold.</para>
    ///
    /// <para><b>Width is charged from the solo start, not from a bought cap</b> (2026-09-17). The
    /// slot purchase is gone — the party is four wide from the first run and the roster paces it
    /// — so "heroes bought past the base cap" would price every width at zero. What a body
    /// actually costs did not vanish with the shop: a second hero is a rescue, a campaign gate and a
    /// run's worth of play, and once fielded they dilute the XP split for everyone. Charging from
    /// <see cref="PartySlots.FreeWidth"/> keeps that priced in the units every tier budget is
    /// already written in.</para>
    ///
    /// <para><b>A more principled model exists and is deliberately not used here.</b> The honest
    /// price of width is the XP the split dilutes — four heroes at X XP each is a run that had to
    /// earn 4X (<see cref="XpSplit"/>) — which would make the cost a party total rather than a
    /// per-hero figure. That is a better model, and it rescales every authored budget in
    /// <c>BalanceRulesSO</c> by the party width, so it belongs to a measured balance pass and not to
    /// a change that came in behind a hub screen. See <c>docs/plans/BALANCE_OPEN.md</c>.</para>
    ///
    /// <para><b>The gold axis is not the same kind of axis as the other two.</b> Width and XP both
    /// grow *within* a run — a rescue widens the party, kills bank XP — while equipping happens only
    /// at the hub (<c>InventoryHubUI</c>), so a loadout is fixed for the whole run. That is why one
    /// gear spend per mix is the right model and not a per-floor loop, and why loot picked up mid-run
    /// buys power in the *next* run rather than this one.</para>
    /// </summary>
    public class InvestmentPoint
    {
        public int PartySize;
        public int XpPerHero;

        /// <summary>Gold this mix spent on gear, party-wide (gold is not a per-hero resource).</summary>
        public int GoldOnGear;

        public int Cost;

        public float WipeRate;

        /// <summary>Over surviving trials only, matching <c>FloorOutcome</c>.</summary>
        public float EndHealthFraction;

        public float HeroDeaths;

        public string Mix
        {
            get
            {
                string body = PartySize == 1
                    ? $"1 hero, {XpPerHero} XP"
                    : $"{PartySize} heroes, {XpPerHero} XP";
                return GoldOnGear > 0 ? $"{body}, {GoldOnGear}g gear" : body;
            }
        }

        /// <summary>True when <paramref name="other"/> costs no more on any axis, and less on one.</summary>
        public bool IsDominatedBy(InvestmentPoint other)
        {
            if (other == null || other == this)
            {
                return false;
            }
            bool noWorse = other.PartySize <= PartySize
                && other.XpPerHero <= XpPerHero
                && other.GoldOnGear <= GoldOnGear;
            bool strictlyBetter = other.PartySize < PartySize
                || other.XpPerHero < XpPerHero
                || other.GoldOnGear < GoldOnGear;
            return noWorse && strictlyBetter;
        }
    }

    /// <summary>
    /// What one floor asks of the player, expressed as a <b>frontier</b> rather than a verdict
    /// against a single reference party.
    ///
    /// <para>A floor's difficulty cannot be one number and it cannot be one party either: the three
    /// investment axes the game offers — party width, sphere-grid XP and gear bought with gold —
    /// trade against each other,
    /// so "can this be beaten" only has an answer of the form <i>by whom, having paid what</i>. The
    /// frontier is the set of <i>minimal</i> mixes that bring the floor inside the wipe band; every
    /// useful statement about a tier is a statement about this set's shape and position:</para>
    /// <list type="bullet">
    /// <item><b>Is there a choice at all?</b> Two or more affordable mixes means the player picks how
    /// to pay. One means a checklist.</item>
    /// <item><b>Does it move outward with depth?</b> That is "depth means danger", stated in the only
    /// currency that survives a content edit.</item>
    /// </list>
    ///
    /// <para>Read the numbers as <b>optimistic</b>: <c>SphereGridOps.GreedySpend</c> approximates an
    /// optimal build, so a player taking a flavourful route through a wide grid is weaker at the
    /// same XP. See <c>docs/BALANCING.md</c> §5j.</para>
    /// </summary>
    public class FloorFrontier
    {
        public string Label = "";
        public Object Asset;
        public RunDefinitionSO Run;
        public int LevelIndex = -1;

        /// <summary>Campaign depth from <c>CampaignOps.ComputeTiers</c>; -1 when no campaign is authored.</summary>
        public int Tier = -1;

        public int Rooms;

        /// <summary>Every mix actually simulated. Sparse by design — the sweep prunes dominated mixes.</summary>
        public List<InvestmentPoint> Measured = new List<InvestmentPoint>();

        /// <summary>The minimal mixes that bring the floor inside the wipe band.</summary>
        public List<InvestmentPoint> Frontier = new List<InvestmentPoint>();

        /// <summary>The minimal mixes past which the floor stops being a threat at all.</summary>
        public List<InvestmentPoint> SafeFrontier = new List<InvestmentPoint>();

        /// <summary>The tier budget this floor is measured against; -1 when none is authored.</summary>
        public int Budget = -1;

        /// <summary>Mixes within <c>EquivalentInvestmentTolerance</c> of the cheapest — the real choice.</summary>
        public List<InvestmentPoint> AffordableChoices = new List<InvestmentPoint>();

        /// <summary>What the floor asks: the cheapest mix on the frontier. <see cref="int.MaxValue"/> when nothing clears it.</summary>
        /// <summary>
        /// The cheapest mix on the frontier, or null when nothing clears the floor. What the floor
        /// actually *asks*, as a mix rather than a scalar.
        /// </summary>
        public InvestmentPoint CheapestMix
        {
            get
            {
                InvestmentPoint best = null;
                foreach (var point in Frontier)
                {
                    if (best == null || point.Cost < best.Cost)
                    {
                        best = point;
                    }
                }
                return best;
            }
        }

        public int AskedInvestment
        {
            get
            {
                int best = int.MaxValue;
                foreach (var point in Frontier)
                {
                    if (point.Cost < best)
                    {
                        best = point.Cost;
                    }
                }
                return best;
            }
        }

        /// <summary>Where the floor stops threatening anyone. <see cref="int.MaxValue"/> when it never does.</summary>
        public int SafeInvestment
        {
            get
            {
                int best = int.MaxValue;
                foreach (var point in SafeFrontier)
                {
                    if (point.Cost < best)
                    {
                        best = point.Cost;
                    }
                }
                return best;
            }
        }

        /// <summary>No mix on the swept surface brings this floor inside the band.</summary>
        public bool Unclearable => Frontier.Count == 0;

        /// <summary>
        /// The same floor swept once <b>per summon</b> on the roster's grids, each sweep with every
        /// hero who can learn that summon <b>beelining</b> to it instead of spending greedily
        /// (<c>SphereGridOps.BeelineThenGreedy</c>) - what committing to that branch buys (section
        /// 4b, BALANCING.md section 0 rule 3). One sweep per summon rather than one for all of them
        /// is what makes it a key-versus-wall comparison: which summon opens which finale. Empty when
        /// nobody on the roster has a summon on their grid. Materials on the summon node are not priced.
        /// </summary>
        public List<SummonSweep> BySummon = new List<SummonSweep>();

        /// <summary>At least two affordable mixes, i.e. the player picks how to pay rather than being told.</summary>
        public bool OffersChoice => AffordableChoices.Count >= 2;

        public string FrontierText
        {
            get
            {
                if (Frontier.Count == 0)
                {
                    return "(nothing on the sweep clears it)";
                }
                var parts = new List<string>();
                foreach (var point in Frontier)
                {
                    parts.Add($"({point.Mix})");
                }
                return string.Join(" · ", parts);
            }
        }
    }

    /// <summary>Everything one frontier sweep needs. Pure inputs — nothing here reads an asset database.</summary>
    public class FrontierSweepSettings
    {
        /// <summary>The floor's roster in party order; a width of <c>k</c> fields the first <c>k</c>.</summary>
        public IList<HeroSO> Roster;

        /// <summary>The floor's rooms in play order, boss last. Party-independent, so one set serves every mix.</summary>
        public IList<IList<SimUnit>> Rooms;

        public IList<int> Widths;
        public IList<int> XpSteps;

        /// <summary>Gold budgets for gear, cheapest first. Null or empty means the axis is not swept.</summary>
        public IList<int> GoldSteps;

        /// <summary>Every item the merchant sells, for <see cref="GearLoadout"/> to spend gold on.</summary>
        public IList<ItemSO> Catalog;

        /// <summary>Power weight per stat, so the gear spend ranks items the way the model does.</summary>
        public System.Func<StatType, float> StatWeightFor;

        public int HeroXpEquivalent = 1875;
        public float InvestmentPointsPerGold = 10.5f;
        /// <summary>The width that costs nothing. The solo start, not the cap - see
        /// <see cref="PartySlots.FreeWidth"/>.</summary>
        public int BaseWidth = PartySlots.FreeWidth;

        /// <summary>At or below this wipe rate the floor counts as cleared by the mix.</summary>
        public float ClearWipeRate = 0.35f;

        /// <summary>Below this wipe rate the floor is no longer a threat to the mix.</summary>
        public float SafeWipeRate = 0.05f;

        /// <summary>Mixes costing within this much of the cheapest count as a real alternative to it.</summary>
        public int EquivalentInvestmentTolerance = 1125;

        public ItemSO PotionItem;
        public int PotionCount = -1;

        /// <summary>Potions the floors before this one already drank: the belt is stocked once a run.</summary>
        public int PotionsDrunk;

        /// <summary>Gear bought per width/xp/gold, kept across the sweeps of one floor: a summon sweep
        /// spends the same gold on the same heroes as the plain one.</summary>
        public readonly Dictionary<string, GearSpend> GearSpends = new Dictionary<string, GearSpend>();

        /// <summary>This floor's result per party, kept across its sweeps. A summon sweep's party is
        /// often the plain one: a width without the learner, or too little XP to reach the summon.
        /// One floor only: a settings object must not be reused for other rooms.</summary>
        public readonly Dictionary<string, EncounterSimulator.FloorOutcome> Outcomes =
            new Dictionary<string, EncounterSimulator.FloorOutcome>();

        /// <summary>The floor sim template — trials, seed, refuges, charges. Policy is forced to Adaptive.</summary>
        public EncounterSimulator.FloorSimSettings Sim;

        /// <summary>
        /// Called on each freshly built party before it fights. The analyzer passes its Draw-loadout
        /// assignment here, so a swept party holds the same magic a measured one does.
        /// </summary>
        public System.Action<PartyBaseline> PrepareParty;

        /// <summary>
        /// Build each hero who has a summon on their grid by walking to it first
        /// (<c>SphereGridOps.BeelineThenGreedy</c>) rather than by <c>GreedySpend</c>, which never
        /// goes that deep. The "with summons" reading of the frontier.
        /// </summary>
        public bool SummonBuild;

        /// <summary>
        /// With <see cref="SummonBuild"/>: the one summon every hero beelines to (a hero whose grid
        /// does not teach it spends greedily). Null walks to the first summon node on each grid.
        /// </summary>
        public string SummonKey;

        /// <summary>
        /// Measure only <see cref="FloorFrontier.AskedInvestment"/> and <see cref="FloorFrontier.Unclearable"/>:
        /// no "stops being a threat" pass, and no mix simulated once it costs as much as the cheapest clear
        /// already found. Both readings stay exact, but <see cref="FloorFrontier.Frontier"/> then holds only
        /// the points found on the way down to the ask. The summon sweeps use it: a summon is read for its
        /// ask beside the plain one, and they are 24 of a finale's 25 sweeps (2026-12-05, 4x faster).
        /// </summary>
        public bool AskOnly;
    }

    /// <summary>One summon's frontier sweep: the floor re-measured with its learners beelining to it.</summary>
    public class SummonSweep
    {
        public string SummonKey;
        public FloorFrontier Frontier;
    }

    /// <summary>
    /// Sweeps party width against sphere-grid XP and reports where a floor's difficulty frontier
    /// actually sits.
    ///
    /// <para><b>Why a sweep and not a party.</b> The first attempt at this measured the XP axis at a
    /// three-hero party, concluded "XP does not matter", and was wrong: three heroes is the corner of
    /// the surface where nothing matters, so nothing showed. Every axis bites, and they substitute for
    /// each other at roughly one hero per <c>HeroXpEquivalent</c> XP. Only the surface shows that;
    /// any single line through it can be made to say anything. (<c>docs/BALANCING.md</c> §5i → §5j.)</para>
    ///
    /// <para><b>The sweep is pruned, not exhaustive.</b> Widening a party, spending more XP or buying
    /// more gear only ever helps, so once a (width, gold) pair clears at some XP, every mix that is
    /// no cheaper on all three axes is dominated and is never simulated. That is what keeps a
    /// frontier to roughly a dozen floor batches instead of the whole grid — and it is what makes a
    /// third axis affordable at all.</para>
    /// </summary>
    public static class InvestmentFrontier
    {
        /// <summary>
        /// The investment a mix costs, in XP-per-hero units. Heroes inside
        /// <paramref name="baseWidth"/> are free — a fresh save already fields them — and gold
        /// converts at <paramref name="goldPerInvestmentPoint"/>. The rate was set when the tavern
        /// priced a hero at 220-260 gold against <c>HeroXpEquivalent</c> 250, so the game's own
        /// numbers equated them; gold no longer buys a hero (section 5b), so the default is now an
        /// inherited calibration rather than a derived one.
        /// </summary>
        public static int CostOf(
            int partySize, int xpPerHero, int goldOnGear,
            int heroXpEquivalent, int baseWidth, float investmentPointsPerGold)
        {
            int boughtHeroes = Mathf.Max(0, partySize - baseWidth);

            // Gold is charged PER HERO, because the XP term is per-hero and the two have to be in
            // one unit. `xpPerHero` is what each hero spends on their own grid, whatever the party's
            // width; `goldOnGear` is one pool the whole party shares. Converting the pool as a total
            // made the measured exchange rate fall with every extra body - 1.3 points per gold at
            // one hero, 0.7 at two, 0.5 at three - which is not a fact about gear, it is the two
            // axes being in different units. Divided by width the rate is flat across the whole
            // sweep. See docs/BALANCING.md §5q.
            float goldPerHero = Mathf.Max(0, goldOnGear) / (float)Mathf.Max(1, partySize);
            int gearCost = Mathf.RoundToInt(goldPerHero * Mathf.Max(0.01f, investmentPointsPerGold));

            return boughtHeroes * Mathf.Max(0, heroXpEquivalent) + Mathf.Max(0, xpPerHero) + gearCost;
        }

        /// <summary>The gearless form, kept so callers that do not sweep gold read unchanged.</summary>
        public static int CostOf(int partySize, int xpPerHero, int heroXpEquivalent, int baseWidth)
        {
            return CostOf(partySize, xpPerHero, 0, heroXpEquivalent, baseWidth, 1f);
        }

        public static FloorFrontier Measure(FrontierSweepSettings settings)
        {
            var frontier = new FloorFrontier();
            if (settings == null || settings.Roster == null || settings.Roster.Count == 0
                || settings.Rooms == null || settings.Rooms.Count == 0 || settings.Sim == null)
            {
                return frontier;
            }

            frontier.Rooms = settings.Rooms.Count;

            var widths = Ordered(settings.Widths);
            var xpSteps = Ordered(settings.XpSteps);

            // No gold ladder means the gear axis is simply not swept, and every mix sits at 0 gold -
            // which is exactly the two-axis frontier this used to be. Callers that do not care about
            // gear therefore read unchanged.
            var goldSteps = Ordered(settings.GoldSteps);
            if (goldSteps.Count == 0)
            {
                goldSteps.Add(0);
            }

            if (widths.Count == 0 || xpSteps.Count == 0)
            {
                return frontier;
            }

            // One cache across both passes: the "stops being a threat" frontier re-reads most of the
            // mixes the "can clear it" frontier already paid for.
            var cache = new Dictionary<string, InvestmentPoint>();

            // What this floor hits with, computed once for the whole sweep: it depends on the rooms,
            // which do not vary by mix. This is what makes an elemental ward worth buying on the
            // floor that deals that element and worth skipping everywhere else.
            var incoming = IncomingDamageMix.FromRooms(settings.Rooms);

            frontier.Frontier = MinimalMixes(settings, widths, xpSteps, goldSteps, cache, incoming,
                point => point.WipeRate <= settings.ClearWipeRate, settings.AskOnly);
            if (!settings.AskOnly)
            {
                frontier.SafeFrontier = MinimalMixes(settings, widths, xpSteps, goldSteps, cache, incoming,
                    point => point.WipeRate < settings.SafeWipeRate, false);
            }

            foreach (var point in cache.Values)
            {
                frontier.Measured.Add(point);
            }
            frontier.Measured.Sort((a, b) =>
            {
                int byWidth = a.PartySize.CompareTo(b.PartySize);
                if (byWidth != 0)
                {
                    return byWidth;
                }
                int byGold = a.GoldOnGear.CompareTo(b.GoldOnGear);
                return byGold != 0 ? byGold : a.XpPerHero.CompareTo(b.XpPerHero);
            });

            int cheapest = frontier.AskedInvestment;
            if (cheapest != int.MaxValue)
            {
                foreach (var point in frontier.Frontier)
                {
                    if (point.Cost <= cheapest + Mathf.Max(0, settings.EquivalentInvestmentTolerance))
                    {
                        frontier.AffordableChoices.Add(point);
                    }
                }
            }

            return frontier;
        }

        /// <summary>
        /// The minimal mixes satisfying <paramref name="accept"/>: for each (width, gold) pair, the
        /// cheapest XP that works.
        ///
        /// <para>The pruning is the two-axis rule generalised. Before walking a pair's XP ladder,
        /// take the cheapest XP any <i>already-found</i> pair that is no dearer on both width and
        /// gold needed; anything at or above that is dominated on all three axes and is never
        /// simulated. Widths and gold ascend, so a pair found later can never dominate one found
        /// earlier, which is what lets the result be collected without a second filtering pass.</para>
        /// </summary>
        private static List<InvestmentPoint> MinimalMixes(
            FrontierSweepSettings settings,
            List<int> widths,
            List<int> xpSteps,
            List<int> goldSteps,
            Dictionary<string, InvestmentPoint> cache,
            IncomingDamageMix incoming,
            System.Func<InvestmentPoint, bool> accept,
            bool cheapestOnly)
        {
            var minimal = new List<InvestmentPoint>();

            // With cheapestOnly: the cheapest accepted mix so far. A mix costing as much or more cannot
            // lower the ask, so it is never simulated.
            int cheapest = int.MaxValue;

            foreach (int width in widths)
            {
                if (width <= 0 || width > settings.Roster.Count)
                {
                    continue;
                }

                foreach (int gold in goldSteps)
                {
                    int ceiling = int.MaxValue;
                    foreach (var found in minimal)
                    {
                        if (found.PartySize <= width && found.GoldOnGear <= gold
                            && found.XpPerHero < ceiling)
                        {
                            ceiling = found.XpPerHero;
                        }
                    }

                    foreach (int xp in xpSteps)
                    {
                        if (xp >= ceiling)
                        {
                            // A mix that is no dearer on width or gold already manages this at no
                            // more XP. Everything from here up is dominated; nothing left to learn.
                            break;
                        }

                        if (cheapestOnly && cheapest != int.MaxValue)
                        {
                            // Gold actually spent is never more than offered, so the gearless cost is a
                            // floor under this mix and every dearer XP step after it.
                            int floorCost = CostOf(width, xp, 0, settings.HeroXpEquivalent, settings.BaseWidth,
                                settings.InvestmentPointsPerGold);
                            if (floorCost >= cheapest)
                            {
                                break;
                            }
                        }

                        var point = MeasureMix(settings, width, xp, gold, cache, incoming,
                            cheapestOnly ? cheapest : int.MaxValue);
                        if (point == null)
                        {
                            // Priced at or above the cheapest clear once its gear was bought: not simulated.
                            continue;
                        }
                        if (accept(point))
                        {
                            minimal.Add(point);
                            if (point.Cost < cheapest)
                            {
                                cheapest = point.Cost;
                            }
                            break;
                        }
                    }
                }
            }

            return minimal;
        }

        private static InvestmentPoint MeasureMix(
            FrontierSweepSettings settings, int width, int xp, int gold,
            Dictionary<string, InvestmentPoint> cache, IncomingDamageMix incoming, int costCap = int.MaxValue)
        {
            string key = width + "/" + xp + "/" + gold
                + (settings.SummonBuild ? "/summon:" + (settings.SummonKey ?? "") : "");
            if (cache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var roster = new List<HeroSO>();
            for (int i = 0; i < settings.Roster.Count && roster.Count < width; i++)
            {
                if (settings.Roster[i] != null)
                {
                    roster.Add(settings.Roster[i]);
                }
            }

            var point = new InvestmentPoint
            {
                PartySize = width,
                XpPerHero = xp,
                GoldOnGear = gold,
                Cost = CostOf(width, xp, gold, settings.HeroXpEquivalent, settings.BaseWidth,
                    settings.InvestmentPointsPerGold),
                // A mix that cannot be fielded is a total loss, not a free pass.
                WipeRate = 1f
            };

            if (roster.Count == width)
            {
                // The gear spend runs against the party's post-node stats, since a percentage bonus
                // is worth more on a bigger number - so the gold axis and the XP axis compound
                // rather than being independent, which is the whole reason to sweep the surface.
                System.Func<HeroSO, List<ItemSO>> gearLookup = null;
                if (gold > 0 && settings.Catalog != null && settings.StatWeightFor != null)
                {
                    string spendKey = width + "/" + xp + "/" + gold;
                    if (!settings.GearSpends.TryGetValue(spendKey, out var spend))
                    {
                        spend = GearLoadout.Spend(roster, xp, settings.Catalog, gold, settings.StatWeightFor, incoming);
                        settings.GearSpends[spendKey] = spend;
                    }
                    // Charge what was actually bought, not what was offered: an axis step past the
                    // point the catalog runs dry would otherwise read as a dearer mix for nothing.
                    point.GoldOnGear = spend.GoldSpent;
                    point.Cost = CostOf(width, xp, spend.GoldSpent, settings.HeroXpEquivalent,
                        settings.BaseWidth, settings.InvestmentPointsPerGold);
                    gearLookup = spend.Lookup;
                }

                if (point.Cost >= costCap)
                {
                    // Not cached: another pass may be asked without a cap.
                    return null;
                }

                var party = settings.SummonBuild
                    ? PartyBaseline.Build(roster, _ => xp, gearLookup, settings.PotionItem, settings.PotionCount,
                        hero => SummonBuildNodes(hero, xp, settings.SummonKey))
                    : PartyBaseline.Build(roster, xp, gearLookup, settings.PotionItem, settings.PotionCount);
                string partyKey = PartyKey(party);
                if (!settings.Outcomes.TryGetValue(partyKey, out var outcome))
                {
                    if (settings.PrepareParty != null)
                    {
                        settings.PrepareParty(party);
                    }

                    var sim = CloneSettings(settings.Sim);
                    sim.Policy = SimPolicy.Adaptive;
                    sim.PotionCount = Mathf.Max(0, party.PotionCount - settings.PotionsDrunk);
                    sim.PotionHealAmount = party.PotionHealAmount;

                    outcome = EncounterSimulator.RunFloor(party, settings.Rooms, sim);
                    settings.Outcomes[partyKey] = outcome;
                }
                point.WipeRate = outcome.WipeRate;
                point.EndHealthFraction = outcome.AverageEndHealthFraction;
                point.HeroDeaths = outcome.AverageHeroDeaths;
            }

            cache[key] = point;
            return point;
        }

        /// <summary>Who is fielded, what each bought and what each wears: all a floor's result depends on.
        /// Nodes stay in buying order, so two parties that differ only in that order are simulated twice.</summary>
        private static string PartyKey(PartyBaseline party)
        {
            var key = new System.Text.StringBuilder();
            foreach (var hero in party.Heroes)
            {
                key.Append(hero.Definition != null ? hero.Definition.SaveKey : hero.Name).Append(':');
                key.Append(string.Join(",", hero.ActivatedNodes)).Append(':');
                if (hero.Gear != null)
                {
                    foreach (var item in hero.Gear)
                    {
                        key.Append(item != null ? item.Key : string.Empty).Append(',');
                    }
                }
                key.Append(';');
            }
            return key.ToString();
        }

        /// <summary>
        /// A hero's nodes for the summon build: beeline to the node teaching
        /// <paramref name="summonKey"/> (the first summon node on their grid when null), then greedy;
        /// a hero without it (or who cannot afford the path) spends greedily.
        /// </summary>
        public static List<string> SummonBuildNodes(HeroSO hero, int xp, string summonKey = null)
        {
            var grid = hero != null ? hero.SphereGrid : null;
            var summonNode = grid != null && grid.Nodes != null
                ? grid.Nodes.Find(n => n != null && n.Kind == Heroes.SphereNodeKind.Summon
                    && (summonKey == null || n.GrantedSummonKey == summonKey))
                : null;
            return summonNode != null
                ? Heroes.SphereGridOps.BeelineThenGreedy(grid, summonNode.Key, xp, Cards.EquippedMagicState.DefaultSlotCount)
                : GridSpendMemo.Spend(grid, xp);
        }

        /// <summary>Every summon some hero on the roster can learn, in grid order, each once.</summary>
        public static List<string> SummonKeys(IList<HeroSO> roster)
        {
            var keys = new List<string>();
            if (roster == null)
            {
                return keys;
            }
            foreach (var hero in roster)
            {
                var grid = hero != null ? hero.SphereGrid : null;
                if (grid == null || grid.Nodes == null)
                {
                    continue;
                }
                foreach (var node in grid.Nodes)
                {
                    if (node != null && node.Kind == Heroes.SphereNodeKind.Summon
                        && !string.IsNullOrEmpty(node.GrantedSummonKey) && !keys.Contains(node.GrantedSummonKey))
                    {
                        keys.Add(node.GrantedSummonKey);
                    }
                }
            }
            return keys;
        }

        /// <summary>Whether any hero on the roster can learn a summon at all.</summary>
        public static bool AnyoneCanSummon(IList<HeroSO> roster)
        {
            if (roster == null)
            {
                return false;
            }
            foreach (var hero in roster)
            {
                var grid = hero != null ? hero.SphereGrid : null;
                if (grid != null && grid.Nodes != null
                    && grid.Nodes.Exists(n => n != null && n.Kind == Heroes.SphereNodeKind.Summon))
                {
                    return true;
                }
            }
            return false;
        }

        private static EncounterSimulator.FloorSimSettings CloneSettings(
            EncounterSimulator.FloorSimSettings source)
        {
            return new EncounterSimulator.FloorSimSettings
            {
                Trials = source.Trials,
                Seed = source.Seed,
                MaxTurns = source.MaxTurns,
                Policy = source.Policy,
                PotionCount = source.PotionCount,
                PotionHealAmount = source.PotionHealAmount,
                ReviveCount = source.ReviveCount,
                RevivePercent = source.RevivePercent,
                Combos = source.Combos,
                HealThreshold = source.HealThreshold,
                RestRooms = source.RestRooms,
                RestHealFraction = source.RestHealFraction,
                StartsWithFullCharges = source.StartsWithFullCharges,
                SummonsAvailable = source.SummonsAvailable,
                StartHealthFraction = source.StartHealthFraction,
                RollRooms = source.RollRooms,
                UseSummons = source.UseSummons
            };
        }

        private static List<int> Ordered(IList<int> values)
        {
            var ordered = new List<int>();
            if (values == null)
            {
                return ordered;
            }
            foreach (int value in values)
            {
                if (value >= 0 && !ordered.Contains(value))
                {
                    ordered.Add(value);
                }
            }
            ordered.Sort();
            return ordered;
        }
    }
}
