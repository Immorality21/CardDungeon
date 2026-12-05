using System.Collections.Generic;
using Assets.Scripts.Heroes;
using UnityEngine;

namespace Assets.Scripts.Items
{
    /// <summary>
    /// More gold found in the dungeon, from item sets (<see cref="ItemSetTier.GoldFindPercent"/>, the
    /// Prospector's set). Applied where found gold is paid - a kill, a steal, a cache, a room event -
    /// before it is shown, so the number on screen is the number banked. The floor's clear bonus is a
    /// reward, not a find, and is left alone.
    /// </summary>
    public static class GoldFind
    {
        /// <summary>The percent the marching party's sets add, summed over every hero.</summary>
        public static int PercentFor(IEnumerable<IEnumerable<ItemSO>> wornPerHero)
        {
            int percent = 0;
            if (wornPerHero == null)
            {
                return 0;
            }
            foreach (var worn in wornPerHero)
            {
                percent += ItemSets.GoldFindPercent(worn);
            }
            return percent;
        }

        /// <summary><paramref name="gold"/> raised by <paramref name="percent"/>, rounded.</summary>
        public static int Apply(int gold, int percent)
        {
            if (gold <= 0 || percent <= 0)
            {
                return gold;
            }
            return Mathf.RoundToInt(gold * (100 + percent) / 100f);
        }

        /// <summary>The percent the live party's worn gear adds; 0 with no party or no inventory.</summary>
        public static int PercentFor(Party party)
        {
            if (party == null || party.Heroes == null || !InventoryManager.HasInstance)
            {
                return 0;
            }
            var worn = new List<IEnumerable<ItemSO>>();
            foreach (var hero in party.Heroes)
            {
                if (hero != null)
                {
                    worn.Add(InventoryManager.Instance.GetEquippedItems(hero.HeroKey));
                }
            }
            return PercentFor(worn);
        }

        /// <summary><paramref name="gold"/> as the live party finds it.</summary>
        public static int ForParty(int gold, Party party)
        {
            return Apply(gold, PercentFor(party));
        }
    }
}
