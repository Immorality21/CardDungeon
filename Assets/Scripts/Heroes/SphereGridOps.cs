using System.Collections.Generic;
using System.Linq;
using Assets.Scripts.Combat;
using Assets.Scripts.UnitStats;
using UnityEngine;

namespace Assets.Scripts.Heroes
{
    /// <summary>
    /// Every sphere-grid rule, as pure static functions of the grid asset plus a set of activated
    /// node keys. Nothing here touches disk, singletons or scenes — the balance model and
    /// room-event placement both re-derive stats through this before a <see cref="Hero"/> exists,
    /// and the EditMode tests drive it directly.
    ///
    /// <para>Grids are treated as untrusted data: dangling neighbour keys are dropped, duplicate
    /// keys resolve to the first node in the list, and empty keys are ignored — a half-edited grid
    /// degrades instead of throwing. The analyzer reports those authoring faults; the rules just
    /// survive them.</para>
    /// </summary>
    public static class SphereGridOps
    {
        /// <summary>
        /// Share of the roster's average lifetime XP a new recruit arrives with, banked and
        /// unspent. Less than 1 so a recruit trails the veterans; enough that a late hire is not a
        /// hero the player cannot afford to build.
        /// </summary>
        public const float RecruitSeedRate = 0.55f;

        /// <summary>The entry node's key: <see cref="SphereGridSO.StartNodeKey"/>, falling back to
        /// the first node in the list. Empty string when the grid is null or empty.</summary>
        public static string StartKey(SphereGridSO grid)
        {
            if (grid == null || grid.Nodes == null)
            {
                return "";
            }

            if (!string.IsNullOrEmpty(grid.StartNodeKey) && FindNode(grid, grid.StartNodeKey) != null)
            {
                return grid.StartNodeKey;
            }

            foreach (var node in grid.Nodes)
            {
                if (node != null && !string.IsNullOrEmpty(node.Key))
                {
                    return node.Key;
                }
            }
            return "";
        }

        /// <summary>First node with the given key, or null. Null-safe on every argument.</summary>
        public static SphereGridNode FindNode(SphereGridSO grid, string key)
        {
            if (grid == null || grid.Nodes == null || string.IsNullOrEmpty(key))
            {
                return null;
            }

            foreach (var node in grid.Nodes)
            {
                if (node != null && node.Key == key)
                {
                    return node;
                }
            }
            return null;
        }

        /// <summary>
        /// Whether this node is active from the moment the hero exists - never bought, never
        /// charged, and open on a save with no activations at all.
        /// </summary>
        public static bool IsDefaultUnlocked(SphereGridNode node)
        {
            return node != null && node.UnlockedByDefault && !string.IsNullOrEmpty(node.Key);
        }

        /// <summary>
        /// Whether a hero joins with part of their grid already learned: a free <b>stat</b> node, which
        /// only the late heroes' built trunks have (Heroes/CLAUDE.md). Free abilities and the Mage's
        /// free slot are everyone's starting kit and do not count. Said where a hero joins (playtest 4
        /// findings 22 and 24).
        /// </summary>
        public static bool JoinsWithGridStarted(SphereGridSO grid)
        {
            if (grid == null || grid.Nodes == null)
            {
                return false;
            }
            foreach (var node in grid.Nodes)
            {
                if (IsDefaultUnlocked(node) && (node.Kind == SphereNodeKind.Stat || node.Kind == SphereNodeKind.Resistance))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Keys of every <see cref="SphereGridNode.UnlockedByDefault"/> node, in grid
        /// order.</summary>
        public static List<string> DefaultUnlockedKeys(SphereGridSO grid)
        {
            var keys = new List<string>();
            if (grid == null || grid.Nodes == null)
            {
                return keys;
            }

            foreach (var node in grid.Nodes)
            {
                if (IsDefaultUnlocked(node) && !keys.Contains(node.Key))
                {
                    keys.Add(node.Key);
                }
            }
            return keys;
        }

        /// <summary>
        /// Every node that currently counts as active: what the save paid for, plus what the grid
        /// hands over for free. <b>Every rule below reads this rather than the saved list</b>, so a
        /// default-unlocked node grants its payload, opens its neighbours and refuses to be bought
        /// twice without any of those three being remembered separately - and so a save written
        /// before the node was marked default needs no migration.
        ///
        /// <para>Saved keys come first, so the list still reads as the player's own history, and
        /// the result is deduped: a node bought before it was marked default appears once.</para>
        /// </summary>
        public static List<string> ActiveNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            var result = new List<string>();
            if (activated != null)
            {
                foreach (var key in activated)
                {
                    if (!string.IsNullOrEmpty(key) && !result.Contains(key))
                    {
                        result.Add(key);
                    }
                }
            }

            foreach (var key in DefaultUnlockedKeys(grid))
            {
                if (!result.Contains(key))
                {
                    result.Add(key);
                }
            }
            return result;
        }

        /// <summary>Whether this node charges materials on top of XP.</summary>
        public static bool HasMaterialCost(SphereGridNode node)
        {
            if (node == null || node.MaterialCosts == null)
            {
                return false;
            }

            foreach (var line in node.MaterialCosts)
            {
                if (line != null && line.IsValid)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Whether this node is priced in Essence, the revisit currency (docs/plans/HUB.md §3c).
        /// Like <see cref="HasMaterialCost"/> it lives outside <see cref="CanActivate"/>: the Essence
        /// half is checked where the purse lives (<c>HeroRoster.TryActivateNode</c>).
        /// </summary>
        public static bool HasEssenceCost(SphereGridNode node)
        {
            return node != null && node.EssenceCost > 0;
        }

        /// <summary>
        /// Symmetric adjacency over the authored <see cref="SphereGridNode.Neighbors"/> lists:
        /// listing B on A links both directions, duplicates collapse, and neighbour keys that match
        /// no node are dropped. Every node with a key gets an entry, even if isolated.
        /// </summary>
        public static Dictionary<string, List<string>> BuildAdjacency(SphereGridSO grid)
        {
            var adjacency = new Dictionary<string, List<string>>();
            if (grid == null || grid.Nodes == null)
            {
                return adjacency;
            }

            foreach (var node in grid.Nodes)
            {
                if (node != null && !string.IsNullOrEmpty(node.Key) && !adjacency.ContainsKey(node.Key))
                {
                    adjacency[node.Key] = new List<string>();
                }
            }

            foreach (var node in grid.Nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.Key) || node.Neighbors == null)
                {
                    continue;
                }

                foreach (var neighbor in node.Neighbors)
                {
                    // Dangling keys (no such node) are dropped; self-links make no sense.
                    if (string.IsNullOrEmpty(neighbor) || neighbor == node.Key || !adjacency.ContainsKey(neighbor))
                    {
                        continue;
                    }

                    if (!adjacency[node.Key].Contains(neighbor))
                    {
                        adjacency[node.Key].Add(neighbor);
                    }
                    if (!adjacency[neighbor].Contains(node.Key))
                    {
                        adjacency[neighbor].Add(node.Key);
                    }
                }
            }

            return adjacency;
        }

        /// <summary>
        /// Whether a node can be bought next, ignoring cost: it is the start node, or adjacent to a
        /// node that is already active - bought, or <see cref="SphereGridNode.UnlockedByDefault"/>.
        /// The start node itself never needs a neighbour, so a fresh hero always has somewhere to
        /// begin.
        ///
        /// <para>Adjacency to the start node used to count on its own, bought or not, so a new
        /// hero's <i>second</i> node was purchasable while the first still read as unbought - and
        /// the entry node could be skipped outright. The frontier now only ever grows out of
        /// something the hero actually holds.</para>
        /// </summary>
        public static bool IsReachable(SphereGridSO grid, ICollection<string> activated, string key)
        {
            var adjacency = BuildAdjacency(grid);
            return IsReachable(grid, adjacency, ActiveNodes(grid, activated), key);
        }

        private static bool IsReachable(
            SphereGridSO grid,
            Dictionary<string, List<string>> adjacency,
            ICollection<string> active,
            string key)
        {
            if (string.IsNullOrEmpty(key) || !adjacency.ContainsKey(key))
            {
                return false;
            }

            if (key == StartKey(grid))
            {
                return true;
            }

            foreach (var neighbor in adjacency[key])
            {
                if (active != null && active.Contains(neighbor))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether the node names any <see cref="SphereGridNode.RequiredNodes"/>.</summary>
        public static bool HasRequirements(SphereGridNode node)
        {
            if (node == null || node.RequiredNodes == null)
            {
                return false;
            }
            foreach (var key in node.RequiredNodes)
            {
                if (!string.IsNullOrEmpty(key))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The node's <see cref="SphereGridNode.RequiredNodes"/> that are not active yet, in authored
        /// order - the UI's "requires X first" line. A key that matches no node counts as missing, so
        /// a typo keeps the node shut rather than handing it out free. Empty when nothing is missing.
        /// </summary>
        public static List<string> MissingRequirements(SphereGridSO grid, ICollection<string> activated, string key)
        {
            var missing = new List<string>();
            var node = FindNode(grid, key);
            if (!HasRequirements(node))
            {
                return missing;
            }
            var active = ActiveNodes(grid, activated);
            foreach (var required in node.RequiredNodes)
            {
                if (!string.IsNullOrEmpty(required) && !active.Contains(required) && !missing.Contains(required))
                {
                    missing.Add(required);
                }
            }
            return missing;
        }

        private static bool RequirementsMet(SphereGridNode node, ICollection<string> active)
        {
            if (!HasRequirements(node))
            {
                return true;
            }
            foreach (var required in node.RequiredNodes)
            {
                if (!string.IsNullOrEmpty(required) && (active == null || !active.Contains(required)))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Full XP-side activation gate: the node exists, is not already active, is reachable, its
        /// <see cref="SphereGridNode.RequiredNodes"/> are all active, and the bank covers its cost. Deliberately says nothing about <see cref="HasMaterialCost"/> -
        /// that half is checked where the inventory lives (<c>HeroRoster.TryActivateNode</c>), so
        /// the balance model can keep spending a grid with no inventory to spend from.
        /// </summary>
        public static bool CanActivate(SphereGridSO grid, ICollection<string> activated, int bank, string key)
        {
            var node = FindNode(grid, key);
            if (node == null)
            {
                return false;
            }

            var active = ActiveNodes(grid, activated);
            if (active.Contains(key))
            {
                return false;
            }

            if (!IsReachable(grid, BuildAdjacency(grid), active, key))
            {
                return false;
            }

            if (!RequirementsMet(node, active))
            {
                return false;
            }

            return bank >= node.XpCost;
        }

        /// <summary>
        /// The pure core of hub activation: validate against the save entry, then spend the bank
        /// and append the key. Returns false without mutating anything on any failure. Callers own
        /// persisting the entry (see <c>HeroRoster.TryActivateNode</c>).
        /// </summary>
        public static bool TryActivate(SphereGridSO grid, HeroSaveData entry, string key)
        {
            if (entry == null)
            {
                return false;
            }

            if (entry.ActivatedNodes == null)
            {
                entry.ActivatedNodes = new List<string>();
            }

            if (!CanActivate(grid, entry.ActivatedNodes, entry.CurrentXp, key))
            {
                return false;
            }

            var node = FindNode(grid, key);
            entry.CurrentXp -= node.XpCost;
            entry.ActivatedNodes.Add(key);
            return true;
        }

        /// <summary>
        /// Saved activation keys with unknown keys and duplicates dropped. Deliberately does
        /// <b>not</b> drop activated nodes that are no longer reachable: re-authoring a grid's
        /// edges must not strip grants the player already paid for.
        /// </summary>
        public static List<string> SanitizeActivated(SphereGridSO grid, IEnumerable<string> saved)
        {
            var result = new List<string>();
            if (saved == null)
            {
                return result;
            }

            foreach (var key in saved)
            {
                if (FindNode(grid, key) != null && !result.Contains(key))
                {
                    result.Add(key);
                }
            }
            return result;
        }

        /// <summary>Summed <see cref="SphereGridNode.Gains"/> of every activated Stat node.</summary>
        public static StatBlock StatsForNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            var block = new StatBlock();
            foreach (var key in ActiveNodes(grid, activated))
            {
                var node = FindNode(grid, key);
                if (node != null && node.Kind == SphereNodeKind.Stat && node.Gains != null)
                {
                    block.Add(node.Gains);
                }
            }
            return block;
        }

        /// <summary>Activated Resistance nodes, summed into one entry per damage type — the same
        /// convention as gear resistance.</summary>
        public static List<Resistance> ResistancesForNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            var totals = new Dictionary<DamageType, float>();
            foreach (var key in ActiveNodes(grid, activated))
            {
                var node = FindNode(grid, key);
                if (node == null || node.Kind != SphereNodeKind.Resistance)
                {
                    continue;
                }

                if (totals.ContainsKey(node.ResistType))
                {
                    totals[node.ResistType] += node.ResistPercent;
                }
                else
                {
                    totals[node.ResistType] = node.ResistPercent;
                }
            }

            var result = new List<Resistance>();
            foreach (var pair in totals)
            {
                result.Add(new Resistance { DamageType = pair.Key, Percent = pair.Value });
            }
            return result;
        }

        /// <summary>
        /// How many extra equipped-magic slots the activated nodes grant: +1 per MagicSlot node,
        /// and nothing else.
        ///
        /// <para>A MagicKnown node used to bring its own slot, because under Draw the two were the
        /// same thing - magic went straight into a slot, and a spell you knew was a spell you had.
        /// With Draw gone (2026-09-04) knowing and carrying separate: a grid teaches more spells
        /// than a hero can take in, and the gap between the two is the whole reason a kit is a
        /// decision. If MagicKnown still paid for its own slot there would be no gap and no
        /// decision, and MagicSlot nodes would be buying nothing.</para>
        /// </summary>
        public static int SlotBonusForNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            int bonus = 0;
            foreach (var key in ActiveNodes(grid, activated))
            {
                var node = FindNode(grid, key);
                if (node != null && node.Kind == SphereNodeKind.MagicSlot)
                {
                    bonus += 1;
                }
            }
            return bonus;
        }

        /// <summary>
        /// Magic this hero permanently knows, as (key, charges) pairs in node order - the pool their
        /// hub loadout picks from, and the <b>only</b> source of magic in the game since Draw was
        /// removed on 2026-09-04.
        ///
        /// <para>Node order, not activation order, so a hero's known list reads the same however
        /// they bought it - which is what makes the auto-fill in <c>MagicLoadoutOps.Resolve</c>
        /// deterministic rather than dependent on click history.</para>
        ///
        /// <para>Keys rather than <c>MagicSO</c> references on purpose: the Heroes layer does not know
        /// about Cards (the dependency runs the other way, and the saves reference magic by key too),
        /// so resolution happens where the catalog lives. Duplicate keys collapse - two nodes teaching
        /// the same spell teach it once, at the higher charge count.</para>
        /// </summary>
        public static List<KeyValuePair<string, int>> KnownMagicForNodes(
            SphereGridSO grid, IEnumerable<string> activated)
        {
            var granted = new List<KeyValuePair<string, int>>();
            if (grid == null || grid.Nodes == null)
            {
                return granted;
            }

            var owned = ActiveNodes(grid, activated);

            // Walk the grid, not the save: activation order is click history, and the loadout's
            // auto-fill reads this list positionally.
            foreach (var node in grid.Nodes)
            {
                if (node == null
                    || node.Kind != SphereNodeKind.MagicKnown
                    || string.IsNullOrEmpty(node.Key)
                    || string.IsNullOrEmpty(node.GrantedMagicKey)
                    || !owned.Contains(node.Key))
                {
                    continue;
                }

                int charges = Mathf.Max(1, node.GrantedCharges);
                int existing = granted.FindIndex(pair => pair.Key == node.GrantedMagicKey);
                if (existing >= 0)
                {
                    if (charges > granted[existing].Value)
                    {
                        granted[existing] = new KeyValuePair<string, int>(node.GrantedMagicKey, charges);
                    }
                    continue;
                }

                granted.Add(new KeyValuePair<string, int>(node.GrantedMagicKey, charges));
            }

            // Charges bought on the grid (a MagicUpgrade node) are part of the run allowance, so they
            // ride with what the hero knows: every reader of charges - the loadout, a run's slots, the
            // hub and the balance model - gets them without asking separately. Applied before the
            // awakening below, which keeps the base's charges.
            var upgrades = AbilityUpgradesForNodes(grid, activated);
            for (int i = 0; i < granted.Count; i++)
            {
                AbilityGrant upgrade;
                if (upgrades.TryGetValue(granted[i].Key, out upgrade) && upgrade.ChargeBonus != 0)
                {
                    granted[i] = new KeyValuePair<string, int>(granted[i].Key,
                        Mathf.Max(1, granted[i].Value + upgrade.ChargeBonus));
                }
            }

            // An awakened ability takes its base's place - same position, same charges - so the
            // loadout's auto-fill and the slot it sat in are unchanged by the upgrade.
            foreach (var pair in AwakeningsForNodes(grid, activated))
            {
                int index = granted.FindIndex(entry => entry.Key == pair.Key);
                if (index >= 0)
                {
                    granted[index] = new KeyValuePair<string, int>(pair.Value, granted[index].Value);
                }
            }

            return granted;
        }

        /// <summary>
        /// Base ability key to awakened ability key, for every active <see cref="SphereNodeKind.MagicAwaken"/>
        /// node (docs/plans/HUB.md §3c). Includes awakenings of abilities the hero does not know:
        /// <see cref="KnownMagicForNodes"/> applies only the ones that match. The first node for a
        /// base wins, in grid order.
        /// </summary>
        public static Dictionary<string, string> AwakeningsForNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            var awakenings = new Dictionary<string, string>();
            if (grid == null || grid.Nodes == null)
            {
                return awakenings;
            }

            var owned = ActiveNodes(grid, activated);
            foreach (var node in grid.Nodes)
            {
                if (node == null
                    || node.Kind != SphereNodeKind.MagicAwaken
                    || string.IsNullOrEmpty(node.GrantedMagicKey)
                    || string.IsNullOrEmpty(node.AwakenedMagicKey)
                    || !owned.Contains(node.Key)
                    || awakenings.ContainsKey(node.GrantedMagicKey))
                {
                    continue;
                }
                awakenings[node.GrantedMagicKey] = node.AwakenedMagicKey;
            }

            // An awakening can be awakened again (Consecrate -> Hallowed Ground -> Heavenly Fire): the base
            // resolves to the end of its chain, so owning both nodes means the last one.
            foreach (var key in new List<string>(awakenings.Keys))
            {
                string end = awakenings[key];
                int guard = 0;
                while (awakenings.TryGetValue(end, out string next) && guard++ < 8)
                {
                    end = next;
                }
                awakenings[key] = end;
            }
            return awakenings;
        }

        /// <summary>
        /// Every summon the activated nodes teach, each with the bonuses its activated upgrade nodes
        /// add, in grid order. An upgrade node counts only for a summon the hero actually knows —
        /// the grid's shape normally guarantees that (upgrades hang past the summon), and this makes
        /// it a rule rather than a layout accident. Two nodes teaching the same summon teach it once.
        /// </summary>
        /// <summary>
        /// Every ability the activated <see cref="SphereNodeKind.MagicUpgrade"/> nodes deepen, keyed by
        /// ability, each with every upgrade bought for it summed. An upgrade bought for a base ability
        /// is listed under its awakening too, so buying the awakening never takes it away. Includes
        /// abilities the hero does not know (a re-authored grid can leave one so); nothing asks for those.
        /// </summary>
        public static Dictionary<string, AbilityGrant> AbilityUpgradesForNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            var grants = new Dictionary<string, AbilityGrant>();
            if (grid == null || grid.Nodes == null)
            {
                return grants;
            }

            var owned = ActiveNodes(grid, activated);
            foreach (var node in grid.Nodes)
            {
                if (node == null || node.Kind != SphereNodeKind.MagicUpgrade
                    || string.IsNullOrEmpty(node.GrantedMagicKey) || !owned.Contains(node.Key))
                {
                    continue;
                }
                AbilityGrant grant;
                if (!grants.TryGetValue(node.GrantedMagicKey, out grant))
                {
                    grant = new AbilityGrant { Key = node.GrantedMagicKey };
                    grants[node.GrantedMagicKey] = grant;
                }
                grant.Add(node.UpgradeType, node.UpgradeAmount);
            }

            foreach (var pair in AwakeningsForNodes(grid, activated))
            {
                AbilityGrant baseGrant;
                if (grants.TryGetValue(pair.Key, out baseGrant) && !grants.ContainsKey(pair.Value))
                {
                    grants[pair.Value] = baseGrant.CopyAs(pair.Value);
                }
            }
            return grants;
        }

        /// <summary>The upgrades this hero's grid has bought for one ability, or null when there are none.</summary>
        public static AbilityGrant AbilityUpgradesFor(SphereGridSO grid, IEnumerable<string> activated, string abilityKey)
        {
            if (string.IsNullOrEmpty(abilityKey))
            {
                return null;
            }
            AbilityGrant grant;
            return AbilityUpgradesForNodes(grid, activated).TryGetValue(abilityKey, out grant) ? grant : null;
        }

        /// <summary>The Ultras an activated set of nodes teaches, by key, in grid order, each once.</summary>
        public static List<string> UltrasForNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            var keys = new List<string>();
            if (grid == null || grid.Nodes == null)
            {
                return keys;
            }
            var owned = ActiveNodes(grid, activated);
            foreach (var node in grid.Nodes)
            {
                if (node != null && node.Kind == SphereNodeKind.Ultra && owned.Contains(node.Key)
                    && !string.IsNullOrEmpty(node.GrantedUltraKey) && !keys.Contains(node.GrantedUltraKey))
                {
                    keys.Add(node.GrantedUltraKey);
                }
            }
            return keys;
        }

        public static List<SummonGrant> SummonsForNodes(SphereGridSO grid, IEnumerable<string> activated)
        {
            var grants = new List<SummonGrant>();
            if (grid == null || grid.Nodes == null)
            {
                return grants;
            }

            var owned = ActiveNodes(grid, activated);
            foreach (var node in grid.Nodes)
            {
                if (node != null && node.Kind == SphereNodeKind.Summon && owned.Contains(node.Key)
                    && !string.IsNullOrEmpty(node.GrantedSummonKey)
                    && grants.Find(g => g.Key == node.GrantedSummonKey) == null)
                {
                    grants.Add(new SummonGrant { Key = node.GrantedSummonKey });
                }
            }

            foreach (var node in grid.Nodes)
            {
                if (node == null || !owned.Contains(node.Key) || string.IsNullOrEmpty(node.GrantedSummonKey))
                {
                    continue;
                }
                var grant = grants.Find(g => g.Key == node.GrantedSummonKey);
                if (grant == null)
                {
                    continue;
                }
                switch (node.Kind)
                {
                    case SphereNodeKind.SummonPower:
                        grant.PowerBonus += node.SummonAmount;
                        break;
                    case SphereNodeKind.SummonDuration:
                        grant.DurationBonus += node.SummonAmount;
                        break;
                    case SphereNodeKind.SummonCharge:
                        grant.ChargeBonus += node.SummonAmount;
                        break;
                    case SphereNodeKind.SummonSize:
                        grant.SizeBonus += node.SummonAmount;
                        break;
                    case SphereNodeKind.SummonPromote:
                        grant.Promotions += node.SummonAmount;
                        break;
                    case SphereNodeKind.SummonApplyChance:
                        grant.ApplyChanceBonus += node.SummonAmount;
                        break;
                    case SphereNodeKind.SummonDamage:
                        grant.DamagePercent += node.SummonAmount;
                        break;
                }
            }
            return grants;
        }

        /// <summary>
        /// Edge distance from <c>StartNodeKey</c> to every node, so pricing and reporting share one
        /// notion of "how far in is this". Edges are undirected; unreachable nodes are absent.
        /// </summary>
        public static Dictionary<string, int> DepthsFrom(SphereGridSO grid)
        {
            var depths = new Dictionary<string, int>();
            if (grid == null || grid.Nodes == null || grid.Nodes.Count == 0)
            {
                return depths;
            }

            string start = !string.IsNullOrEmpty(grid.StartNodeKey)
                ? grid.StartNodeKey
                : (grid.Nodes[0] != null ? grid.Nodes[0].Key : null);
            if (string.IsNullOrEmpty(start))
            {
                return depths;
            }

            var adjacency = new Dictionary<string, List<string>>();
            foreach (var node in grid.Nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.Key))
                {
                    continue;
                }
                if (!adjacency.ContainsKey(node.Key))
                {
                    adjacency[node.Key] = new List<string>();
                }
                foreach (var neighbor in node.Neighbors)
                {
                    if (string.IsNullOrEmpty(neighbor))
                    {
                        continue;
                    }
                    adjacency[node.Key].Add(neighbor);
                    if (!adjacency.ContainsKey(neighbor))
                    {
                        adjacency[neighbor] = new List<string>();
                    }
                    adjacency[neighbor].Add(node.Key);
                }
            }

            depths[start] = 0;
            var frontier = new List<string> { start };
            while (frontier.Count > 0)
            {
                var next = new List<string>();
                foreach (var key in frontier)
                {
                    if (!adjacency.TryGetValue(key, out var neighbors))
                    {
                        continue;
                    }
                    foreach (var neighbor in neighbors)
                    {
                        if (depths.ContainsKey(neighbor))
                        {
                            continue;
                        }
                        depths[neighbor] = depths[key] + 1;
                        next.Add(neighbor);
                    }
                }
                frontier = next;
            }
            return depths;
        }

        /// <summary>
        /// The shortest chain of nodes from the start node to <paramref name="targetKey"/>, both
        /// ends included, in walking order — so activating the keys in order is always legal. Ties
        /// between equally short routes break on authored <see cref="SphereGridNode.Neighbors"/>
        /// order, which keeps the answer stable. Empty when the target is missing or unreachable.
        ///
        /// <para>For tooling that needs "a hero who has walked to X" (the sandbox), not for the
        /// spend path: it ignores prices entirely.</para>
        /// </summary>
        public static List<string> PathTo(SphereGridSO grid, string targetKey)
        {
            var path = new List<string>();
            string start = StartKey(grid);
            if (string.IsNullOrEmpty(start) || FindNode(grid, targetKey) == null)
            {
                return path;
            }

            var adjacency = BuildAdjacency(grid);
            var previous = new Dictionary<string, string> { { start, null } };
            var queue = new Queue<string>();
            queue.Enqueue(start);
            while (queue.Count > 0 && !previous.ContainsKey(targetKey))
            {
                var key = queue.Dequeue();
                if (!adjacency.TryGetValue(key, out var neighbors))
                {
                    continue;
                }
                foreach (var neighbor in neighbors)
                {
                    if (!previous.ContainsKey(neighbor))
                    {
                        previous[neighbor] = key;
                        queue.Enqueue(neighbor);
                    }
                }
            }

            if (!previous.ContainsKey(targetKey))
            {
                return path;
            }
            for (var key = targetKey; key != null; key = previous[key])
            {
                path.Add(key);
            }
            path.Reverse();
            return path;
        }

        /// <summary>
        /// Everything a hero has to buy to own <paramref name="targetKey"/>, in an order that is legal
        /// to activate: <see cref="PathTo"/>, with each step's <see cref="SphereGridNode.RequiredNodes"/>
        /// (and their own paths and requirements) walked in front of it. Same as <see cref="PathTo"/>
        /// on a grid without requirements. Empty when the target is missing, unreachable, or gated on
        /// a node that can never be owned (a missing key, or a requirement that sits behind the node
        /// that requires it).
        /// </summary>
        public static List<string> UnlockPathTo(SphereGridSO grid, string targetKey)
        {
            var order = new List<string>();
            if (!AppendUnlockPath(grid, targetKey, order, new List<string>()))
            {
                order.Clear();
            }
            return order;
        }

        private static bool AppendUnlockPath(SphereGridSO grid, string key, List<string> order, List<string> resolving)
        {
            if (order.Contains(key))
            {
                return true;
            }
            if (resolving.Contains(key))
            {
                return false;   // a requirement loop: nothing on it can be bought first
            }
            var path = PathTo(grid, key);
            if (path.Count == 0)
            {
                return false;
            }

            resolving.Add(key);
            foreach (var step in path)
            {
                if (order.Contains(step))
                {
                    continue;
                }
                var node = FindNode(grid, step);
                if (HasRequirements(node))
                {
                    foreach (var required in node.RequiredNodes)
                    {
                        if (!string.IsNullOrEmpty(required) && !AppendUnlockPath(grid, required, order, resolving))
                        {
                            return false;
                        }
                    }
                }
                order.Add(step);
            }
            resolving.Remove(key);
            return true;
        }

        /// <summary>
        /// The authored price of a node <paramref name="depth"/> edges from the start.
        ///
        /// <para><b>Superlinear on purpose.</b> Before 2026-09-02 the whole spread was 15..80 — 5x
        /// across an entire grid — and a grid filled in about one pass of the campaign. Cost rising
        /// with depth keeps the first nodes cheap, so a new hero still feels like it is moving, while
        /// the far reaches become a long-term goal. Same pacing FFX gets from sphere scarcity,
        /// achieved with price instead. See <c>docs/BALANCING.md</c> §5s.</para>
        ///
        /// <para>Rounded to 5 so a price reads cleanly in the grid UI.</para>
        /// </summary>
        public static int CostForDepth(int depth)
        {
            float raw = CostBase + CostFactor * Mathf.Pow(Mathf.Max(0, depth), CostExponent);
            return Mathf.RoundToInt(raw / 5f) * 5;
        }

        public const int CostBase = 15;
        public const float CostFactor = 3.5f;
        public const float CostExponent = 1.9f;

        /// <summary>XP spent to activate the given keys, at current node prices. Unknown keys count 0.</summary>
        public static int TotalCostOf(SphereGridSO grid, IEnumerable<string> activated)
        {
            int total = 0;
            if (activated == null)
            {
                return total;
            }

            var counted = new List<string>();
            foreach (var key in activated)
            {
                var node = FindNode(grid, key);
                if (node != null && !counted.Contains(key))
                {
                    counted.Add(key);
                    total += node.XpCost;
                }
            }
            return total;
        }

        /// <summary>Cost of activating the entire grid.</summary>
        public static int TotalGridCost(SphereGridSO grid)
        {
            int total = 0;
            if (grid == null || grid.Nodes == null)
            {
                return total;
            }

            var counted = new List<string>();
            foreach (var node in grid.Nodes)
            {
                // Default unlocks are handed over, not bought, so they are not part of what the
                // grid costs to complete.
                if (node != null && !string.IsNullOrEmpty(node.Key) && !counted.Contains(node.Key)
                    && !IsDefaultUnlocked(node))
                {
                    counted.Add(node.Key);
                    total += node.XpCost;
                }
            }
            return total;
        }

        /// <summary>Every reachable, unactivated node whose required nodes are all active — the UI's
        /// "can buy next" set and the analyzer's probe. Ordered by position in
        /// <see cref="SphereGridSO.Nodes"/>.</summary>
        public static List<SphereGridNode> Frontier(SphereGridSO grid, ICollection<string> activated)
        {
            return grid == null || grid.Nodes == null
                ? new List<SphereGridNode>()
                : Frontier(grid, BuildAdjacency(grid), activated);
        }

        /// <summary><see cref="Frontier(SphereGridSO, ICollection{string})"/> for a caller walking the
        /// grid repeatedly, who holds on to the adjacency.</summary>
        private static List<SphereGridNode> Frontier(SphereGridSO grid,
            Dictionary<string, List<string>> adjacency, ICollection<string> activated)
        {
            var result = new List<SphereGridNode>();
            var active = ActiveNodes(grid, activated);
            var seen = new List<string>();
            foreach (var node in grid.Nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.Key) || seen.Contains(node.Key))
                {
                    continue;
                }
                seen.Add(node.Key);

                if (active.Contains(node.Key))
                {
                    continue;
                }

                if (IsReachable(grid, adjacency, active, node.Key) && RequirementsMet(node, active))
                {
                    result.Add(node);
                }
            }
            return result;
        }

        /// <summary>Cheapest XP-priced frontier node's cost, or -1 when there is none (grid fully
        /// activated, no grid at all, or only Essence nodes left).</summary>
        public static int CheapestFrontierCost(SphereGridSO grid, ICollection<string> activated)
        {
            var frontier = Frontier(grid, activated);
            if (frontier.Count == 0)
            {
                return -1;
            }

            int cheapest = int.MaxValue;
            foreach (var node in frontier)
            {
                if (HasEssenceCost(node))
                {
                    continue;   // priced in Essence, not XP
                }
                if (node.XpCost < cheapest)
                {
                    cheapest = node.XpCost;
                }
            }
            return cheapest == int.MaxValue ? -1 : cheapest;
        }

        /// <summary>
        /// The nodes still to buy, in a legal order, to own the summon that is cheapest to reach from
        /// <paramref name="activated"/> - or, with <paramref name="summonKey"/>, that summon only. Empty
        /// when the hero already owns it (or any summon, without a key), or the grid teaches none. The
        /// bot's "summon first" plan: commit to one branch and walk it, instead of
        /// <see cref="GreedySpend"/>'s cheapest-first (2026-11-09).
        /// </summary>
        public static List<string> PathToSummon(SphereGridSO grid, IEnumerable<string> activated, string summonKey = null)
        {
            var result = new List<string>();
            if (grid == null || grid.Nodes == null)
            {
                return result;
            }
            // Nodes owned from the start (a signature, a starting ability) are never in the saved list.
            var owned = ActiveNodes(grid, SanitizeActivated(grid, activated));
            var summons = grid.Nodes.Where(n => n != null && n.Kind == SphereNodeKind.Summon
                && (string.IsNullOrEmpty(summonKey) || n.GrantedSummonKey == summonKey)).ToList();
            if (summons.Any(n => owned.Contains(n.Key)))
            {
                return result;
            }

            int bestCost = int.MaxValue;
            foreach (var node in summons)
            {
                var path = UnlockPathTo(grid, node.Key).Where(k => !owned.Contains(k)).ToList();
                if (path.Count == 0)
                {
                    continue;   // unreachable
                }
                int cost = path.Sum(k => FindNode(grid, k).XpCost);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    result = path;
                }
            }
            return result;
        }

        /// <summary>
        /// Deterministic budget spend for the balance model: repeatedly activate the cheapest
        /// affordable frontier node. Ties break on the node's index in <see cref="SphereGridSO.Nodes"/>
        /// — list order, not key order, so the authored spine is the preference and renaming a key
        /// never changes the model. Returns the full activated set (including
        /// <paramref name="alreadyActivated"/>); <paramref name="spent"/> is the XP consumed from
        /// <paramref name="budget"/> by the new activations only.
        ///
        /// <para><paramref name="baseSlots"/> (the hero's ability slots before any MagicSlot node)
        /// turns on the <b>player-like</b> spend the balance model uses: a node that would add
        /// nothing in a fight is bought only once nothing useful is affordable - an ability with no
        /// slot left to carry it, a second Ultra (one gauge drives them all), a second summon. Since
        /// 2026-10-22 every branch opens with its ability and the Ultra and summon sit a few nodes
        /// in, so plain cheapest-first bought all three branch openers and stalled on dead weight
        /// where it used to buy stats; this way the model commits to one branch first, as a player
        /// does. Negative (the default) is plain cheapest-first, which a full-grid spend needs.</para>
        ///
        /// <para><paramref name="canBuy"/>, when given, leaves out every node it refuses, as if it were
        /// not on the frontier. The bot passes "its materials are in hand", so an Echo Stone charge node
        /// it cannot pay for does not hold its XP (2026-12-05). The balance model passes nothing.</para>
        /// </summary>
        public static List<string> GreedySpend(
            SphereGridSO grid,
            IEnumerable<string> alreadyActivated,
            int budget,
            out int spent,
            int baseSlots = -1,
            System.Func<SphereGridNode, bool> canBuy = null)
        {
            var activated = SanitizeActivated(grid, alreadyActivated);
            spent = 0;
            if (grid == null || grid.Nodes == null)
            {
                return activated;
            }

            var adjacency = BuildAdjacency(grid);
            while (true)
            {
                var frontier = Frontier(grid, adjacency, activated);
                SphereGridNode pick = null;
                int pickCost = int.MaxValue;
                SphereGridNode fallback = null;
                foreach (var node in frontier)
                {
                    // The model spends XP and has no Essence, so an Essence node is never bought:
                    // at 0 XP it would otherwise be free.
                    if (HasEssenceCost(node))
                    {
                        continue;
                    }
                    if (node.XpCost > budget - spent)
                    {
                        continue;
                    }
                    if (canBuy != null && !canBuy(node))
                    {
                        continue;
                    }

                    // Frontier preserves Nodes order, so "strictly cheaper" keeps the first
                    // (lowest-index) node on a cost tie.
                    int effective = node.XpCost;
                    if (baseSlots >= 0 && IsDeadWeight(grid, activated, node, baseSlots))
                    {
                        // Dead weight is still worth buying as a gate: every branch opens on its
                        // ability, so an uncarried opener is priced as itself plus the cheapest useful
                        // node behind it and competes with the rest on that.
                        int behind = CheapestUsefulBehind(grid, adjacency, activated, node, baseSlots, budget - spent - node.XpCost);
                        if (behind < 0)
                        {
                            if (fallback == null || node.XpCost < fallback.XpCost)
                            {
                                fallback = node;
                            }
                            continue;
                        }
                        effective = node.XpCost + behind;
                    }
                    if (pick == null || effective < pickCost)
                    {
                        pick = node;
                        pickCost = effective;
                    }
                }

                pick = pick ?? fallback;
                if (pick == null)
                {
                    return activated;
                }

                spent += pick.XpCost;
                activated.Add(pick.Key);
            }
        }

        /// <summary>
        /// A <b>depth</b> build: walk the shortest path to <paramref name="targetKey"/> first, then
        /// spend what is left with <see cref="GreedySpend"/>. When the path costs more than
        /// <paramref name="budget"/> the target is out of reach and this is exactly
        /// <see cref="GreedySpend"/> — a player saving for a node they cannot yet afford is modelled
        /// as spending broadly, which is the conservative reading.
        ///
        /// <para>Exists because <see cref="GreedySpend"/> is a breadth build by construction and
        /// never walks twelve nodes deep to a summon, so a balance model that only spends greedily
        /// cannot see what committing to a branch buys (docs/BALANCING.md §0 rule 3). Prices only
        /// XP; a node's material cost is not modelled here.</para>
        /// </summary>
        public static List<string> BeelineThenGreedy(SphereGridSO grid, string targetKey, int budget, int baseSlots = -1)
        {
            var path = UnlockPathTo(grid, targetKey);
            int pathCost = TotalCostOf(grid, path);
            if (path.Count == 0 || pathCost > budget)
            {
                return GreedySpend(grid, null, budget, out _, baseSlots);
            }
            return GreedySpend(grid, path, budget - pathCost, out _, baseSlots);
        }

        /// <summary>
        /// The cheapest node <paramref name="gate"/> would open that is worth having once it is
        /// bought, within <paramref name="budget"/>; -1 when there is none.
        /// </summary>
        private static int CheapestUsefulBehind(SphereGridSO grid, Dictionary<string, List<string>> adjacency,
            List<string> activated, SphereGridNode gate, int baseSlots, int budget)
        {
            if (budget < 0 || !adjacency.TryGetValue(gate.Key, out var neighbors))
            {
                return -1;
            }
            var withGate = new List<string>(activated) { gate.Key };
            var activeWithGate = ActiveNodes(grid, withGate);
            int best = -1;
            foreach (var key in neighbors)
            {
                if (activated.Contains(key))
                {
                    continue;
                }
                var next = FindNode(grid, key);
                if (next == null || HasEssenceCost(next) || next.XpCost > budget
                    || !RequirementsMet(next, activeWithGate)
                    || IsDeadWeight(grid, withGate, next, baseSlots))
                {
                    continue;
                }
                if (best < 0 || next.XpCost < best)
                {
                    best = next.XpCost;
                }
            }
            return best;
        }

        /// <summary>
        /// Whether buying <paramref name="node"/> now would add nothing in a fight: an ability with
        /// every slot already carrying one, or a second Ultra or summon. See <see cref="GreedySpend"/>.
        /// </summary>
        public static bool IsDeadWeight(SphereGridSO grid, ICollection<string> activated, SphereGridNode node, int baseSlots)
        {
            if (node == null)
            {
                return false;
            }
            switch (node.Kind)
            {
                case SphereNodeKind.MagicKnown:
                    return KnownMagicForNodes(grid, activated).Count >= baseSlots + SlotBonusForNodes(grid, activated);
                case SphereNodeKind.Ultra:
                    return UltrasForNodes(grid, activated).Count > 0;
                case SphereNodeKind.Summon:
                    return SummonsForNodes(grid, activated).Count > 0;
                default:
                    return false;
            }
        }

        /// <summary>Lifetime XP a save entry represents: the unspent bank plus the cost of
        /// everything activated, at current node prices.</summary>
        public static int LifetimeXpFor(SphereGridSO grid, HeroSaveData entry)
        {
            if (entry == null)
            {
                return 0;
            }

            return entry.CurrentXp + TotalCostOf(grid, entry.ActivatedNodes);
        }

        /// <summary>
        /// Starter bank for a new recruit: <see cref="RecruitSeedRate"/> × the average lifetime XP
        /// of the heroes already owned, floored. One pure function so every acquisition route -
        /// the dungeon rescue and the balance model - cannot drift. Zero for an empty roster.
        /// </summary>
        public static int StarterBank(IReadOnlyList<int> ownedLifetimeXp)
        {
            if (ownedLifetimeXp == null || ownedLifetimeXp.Count == 0)
            {
                return 0;
            }

            float total = 0f;
            foreach (var xp in ownedLifetimeXp)
            {
                total += Mathf.Max(0, xp);
            }
            return Mathf.FloorToInt(RecruitSeedRate * (total / ownedLifetimeXp.Count));
        }
    }
}
