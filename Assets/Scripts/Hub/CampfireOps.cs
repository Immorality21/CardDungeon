using System.Collections.Generic;
using Assets.Scripts.Cards;
using Assets.Scripts.Heroes;
using ImmoralityGaming.Localization;

namespace Assets.Scripts.Hub
{
    /// <summary>
    /// The campfire's rules: the XP split, and what a campfire level grants.
    ///
    /// <para><b>The splits are free since 2026-12-05</b> (owner, playtest 2026-10-29: paying gold for a
    /// split read as a tax, since a split only moves XP between heroes and never adds any). Even,
    /// Mentor and Catch Up are all on offer from minute one. Every mode still hands out the identical
    /// total (<see cref="XpSplit"/>), so no choice here can make a run pay more.</para>
    ///
    /// <para><b>What a level buys instead is information</b>, which the building rule allows (a level
    /// grants access, capacity or information, never a raw stat): which abilities combine into a combo
    /// (<see cref="CampfireComboOps"/>). Level 2 tells it for the party marching out, level 3 for the
    /// whole roster, so it helps decide who goes. See <see cref="ComboReachFor"/>.</para>
    ///
    /// <para>Pure and static, like every other <c>*Ops</c> here, so the rules are testable with no
    /// scene and no save.</para>
    /// </summary>
    public static class CampfireOps
    {
        /// <summary>Every split, in the order the screen lists them. All are free.</summary>
        public static readonly XpSplitMode[] Modes = { XpSplitMode.Even, XpSplitMode.Mentor, XpSplitMode.CatchUp };

        /// <summary>The campfire level that tells the combos within the marching party.</summary>
        public const int PartyCombosLevel = 2;

        /// <summary>The campfire level that tells the combos across the whole roster.</summary>
        public const int RosterCombosLevel = 3;

        /// <summary>Whose abilities a campfire of <paramref name="level"/> pairs the chosen hero's with.</summary>
        public static ComboReach ComboReachFor(int level)
        {
            if (level >= RosterCombosLevel)
            {
                return ComboReach.Roster;
            }
            if (level >= PartyCombosLevel)
            {
                return ComboReach.Party;
            }
            return ComboReach.None;
        }

        /// <summary>A mode's name as the player reads it on the campfire screen.</summary>
        public static string Label(XpSplitMode mode)
        {
            switch (mode)
            {
                case XpSplitMode.Mentor:
                    return Loc.Get("hub.campfire.mode.mentor");
                case XpSplitMode.CatchUp:
                    return Loc.Get("hub.campfire.mode.catch-up");
                default:
                    return Loc.Get("hub.campfire.mode.even");
            }
        }

        /// <summary>One line on what a mode does, for the screen that offers the choice.</summary>
        public static string Describe(XpSplitMode mode)
        {
            switch (mode)
            {
                case XpSplitMode.Mentor:
                    return Loc.Get("hub.campfire.mode.mentor.desc");
                case XpSplitMode.CatchUp:
                    return Loc.Get("hub.campfire.mode.catch-up.desc");
                default:
                    return Loc.Get("hub.campfire.mode.even.desc");
            }
        }
    }

    /// <summary>How far the campfire's combo knowledge reaches (<see cref="CampfireOps.ComboReachFor"/>).</summary>
    public enum ComboReach
    {
        /// <summary>Nothing told yet; the screen says what raising the fire would tell.</summary>
        None,
        /// <summary>The chosen hero with themselves and everyone marching out.</summary>
        Party,
        /// <summary>The chosen hero with every hero owned, resting ones too.</summary>
        Roster,
    }

    /// <summary>One ability a hero knows, for <see cref="CampfireComboOps"/>.</summary>
    public struct OwnedAbility
    {
        public string HeroKey;
        public MagicSO Magic;

        public OwnedAbility(string heroKey, MagicSO magic)
        {
            HeroKey = heroKey;
            Magic = magic;
        }
    }

    /// <summary>
    /// One combo the chosen hero can set off with a partner: which of their abilities, with which of
    /// the partner's. The partner may be the hero themselves.
    /// </summary>
    public class CampfireCombo
    {
        public MagicComboSO Combo;
        public string PartnerKey;
        public List<MagicSO> Mine = new List<MagicSO>();
        public List<MagicSO> Theirs = new List<MagicSO>();
    }

    /// <summary>
    /// Which abilities combine (campfire levels 2 and 3). A combo goes off when an ability's tags meet
    /// tags another cast left on the same target (<see cref="ComboDetector"/>): so two abilities make a
    /// combo when, together, they carry every tag it needs and each brings at least one of them. That
    /// is the detector's own rule for one tag already on the target and one arriving.
    ///
    /// <para>Known abilities count, not only the carried ones: the loadout is picked in town too, so a
    /// pair that needs a swap is still worth knowing about. Pure: the screen hands it the abilities and
    /// the combo list.</para>
    /// </summary>
    public static class CampfireComboOps
    {
        /// <summary>Whether <paramref name="a"/> then <paramref name="b"/> (in either order) sets off
        /// <paramref name="combo"/>. The same ability twice counts when it alone carries every tag.</summary>
        public static bool Combines(MagicSO a, MagicSO b, MagicComboSO combo)
        {
            if (a == null || b == null || combo == null || combo.RequiredTags == null || combo.RequiredTags.Count == 0)
            {
                return false;
            }
            bool aBrings = false;
            bool bBrings = false;
            foreach (var tag in combo.RequiredTags)
            {
                bool inA = a.Tags != null && a.Tags.Contains(tag);
                bool inB = b.Tags != null && b.Tags.Contains(tag);
                if (!inA && !inB)
                {
                    return false;
                }
                aBrings |= inA;
                bBrings |= inB;
            }
            return aBrings && bBrings;
        }

        /// <summary>
        /// Every combo <paramref name="heroKey"/> can set off with each partner in
        /// <paramref name="partners"/> (themselves included when listed), one entry per combo and
        /// partner, in combo order and then partner order, with the abilities on each side that do it.
        /// </summary>
        public static List<CampfireCombo> Find(string heroKey, IList<OwnedAbility> abilities,
                                               IList<string> partners, IList<MagicComboSO> combos)
        {
            var result = new List<CampfireCombo>();
            if (string.IsNullOrEmpty(heroKey) || abilities == null || partners == null || combos == null)
            {
                return result;
            }

            var mine = OwnedBy(heroKey, abilities);
            foreach (var combo in combos)
            {
                foreach (var partner in partners)
                {
                    if (string.IsNullOrEmpty(partner))
                    {
                        continue;
                    }
                    var theirs = OwnedBy(partner, abilities);
                    CampfireCombo found = null;
                    foreach (var a in mine)
                    {
                        foreach (var b in theirs)
                        {
                            if (!Combines(a, b, combo))
                            {
                                continue;
                            }
                            if (found == null)
                            {
                                found = new CampfireCombo { Combo = combo, PartnerKey = partner };
                                result.Add(found);
                            }
                            if (!found.Mine.Contains(a))
                            {
                                found.Mine.Add(a);
                            }
                            if (!found.Theirs.Contains(b))
                            {
                                found.Theirs.Add(b);
                            }
                        }
                    }
                }
            }
            return result;
        }

        private static List<MagicSO> OwnedBy(string heroKey, IList<OwnedAbility> abilities)
        {
            var list = new List<MagicSO>();
            foreach (var owned in abilities)
            {
                if (owned.HeroKey == heroKey && owned.Magic != null && !list.Contains(owned.Magic))
                {
                    list.Add(owned.Magic);
                }
            }
            return list;
        }
    }

    /// <summary>Why "Lead the party" is refused for a hero, or <see cref="None"/> when it is not.</summary>
    public enum LeadRefusal
    {
        None,
        AlreadyLeads,
        LineupLocked,
        PartyFull,
        NotOwned,
    }

    /// <summary>
    /// Who leads the party (playtest 4 findings 49, 52). The leader is seat 1 of the fielded list,
    /// as it always was; what changed is that a hero <i>not</i> marching can be made leader too, which
    /// adds them to the party in front when there is a seat free. Pure, like <see cref="CampfireOps"/>.
    /// </summary>
    public static class CampfireLeadOps
    {
        public static LeadRefusal CanLead(IList<string> fielded, string key, int cap, bool lineupLocked)
        {
            if (string.IsNullOrEmpty(key))
            {
                return LeadRefusal.NotOwned;
            }
            int seat = fielded != null ? fielded.IndexOf(key) : -1;
            if (seat == 0)
            {
                return LeadRefusal.AlreadyLeads;
            }
            if (seat > 0)
            {
                // Reordering the marching party is not a lineup change: it stays allowed mid-run.
                return LeadRefusal.None;
            }
            if (lineupLocked)
            {
                return LeadRefusal.LineupLocked;
            }
            if (fielded != null && fielded.Count >= cap)
            {
                return LeadRefusal.PartyFull;
            }
            return LeadRefusal.None;
        }

        /// <summary>The fielded list with <paramref name="key"/> in seat 1 - moved there if marching,
        /// added there if not - or an unchanged copy when <see cref="CanLead"/> refuses.</summary>
        public static List<string> WithLeader(IList<string> fielded, string key, int cap, bool lineupLocked)
        {
            var result = fielded != null ? new List<string>(fielded) : new List<string>();
            if (CanLead(fielded, key, cap, lineupLocked) != LeadRefusal.None)
            {
                return result;
            }
            result.Remove(key);
            result.Insert(0, key);
            return result;
        }
    }
}
