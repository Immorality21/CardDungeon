using System.Collections.Generic;
using Assets.Scripts.Combat;
using Assets.Scripts.Enemies;
using Assets.Scripts.Items;
using ImmoralityGaming.Localization;
using UnityEngine;

namespace Assets.Scripts.Hub.Quests
{
    /// <summary>What a quest asks for. Appended only: assets store it by ordinal.</summary>
    public enum QuestKind
    {
        /// <summary>Kill <see cref="QuestSO.Count"/> of <see cref="QuestSO.Target"/>, of a kind
        /// (<see cref="QuestSO.TargetTraits"/>), or of anything when both are empty.</summary>
        KillCount = 0,

        /// <summary>The party falls <see cref="QuestSO.Count"/> times (a wipe, not a quit).</summary>
        Wipes = 1,

        /// <summary>Take the stairs <see cref="QuestSO.Count"/> times.</summary>
        ClearFloors = 2,

        /// <summary>Own <see cref="QuestSO.TargetItem"/> (the Robe of Awakened Potential). Checked at the tavern
        /// against what the party has kept, so a floor's provisional find does not count until it is banked.</summary>
        ObtainItem = 3,
    }

    /// <summary>
    /// One job on the tavern's board. Two kinds share it (owner, 2026-12-05): a <b>bounty</b> is drawn at
    /// random, three at a time, and goes back into the pool once collected; a <b>quest</b>
    /// (<see cref="OneTime"/>) is pinned to the board from the moment its conditions hold, can be done
    /// once, and pays something that matters (a building's upgrade material). The code calls both a
    /// quest; the screen says which is which.
    ///
    /// <para>The board shows three bounties at a time, drawn from the ones whose
    /// conditions hold (<see cref="RequiredRunKeys"/>); a collected one goes back into the pool. Taken at
    /// the tavern, counted as it happens (<see cref="QuestTracker"/>), collected back at the tavern.
    /// Listed in <see cref="QuestCatalogSO"/>; the board and progress live in <c>Quests.json</c>.
    /// </summary>
    [CreateAssetMenu(fileName = "Quest", menuName = "SO/Quest")]
    public class QuestSO : ScriptableObject
    {
        [Tooltip("Write-once save identifier: progress is filed under it.")]
        [TextKeys("quest", "name", "description")]
        public string Key;

        /// <summary>From the text table (<c>quest.{key}.name</c>).</summary>
        public string DisplayName => Loc.AssetText("quest", Key, this, "name");

        /// <summary>From the text table (<c>quest.{key}.description</c>): the tavern's flavour line.</summary>
        public string Description => Loc.AssetText("quest", Key, this, "description");

        public QuestKind Kind = QuestKind.KillCount;

        [Tooltip("KillCount: the enemy to kill. Matched on its SaveKey, so called-in bodies count too. " +
                 "Leave empty and set Target Traits to count a kind of enemy, or leave both empty for any enemy.")]
        public EnemySO Target;

        [Tooltip("KillCount with no Target: any enemy with one of these traits counts (\"kill 15 undead\").")]
        public UnitTraits TargetTraits;

        [Tooltip("KillCount: only kills on a revisit count (the harder version of a cleared run).")]
        public bool RevisitOnly;

        [Tooltip("ObtainItem: the item to own. Done the moment it is owned, whether or not the quest was taken.")]
        public ItemSO TargetItem;

        [Min(1)] public int Count = 5;

        [Tooltip("A quest, not a bounty: pinned to the board as soon as its conditions hold, never rerolled, " +
                 "and gone for good once collected. For a reward the game hands out once - a building's " +
                 "upgrade material. Off: a bounty, drawn at random and drawn again later.")]
        public bool OneTime;

        [Tooltip("The board's picture. Empty: the Target's sprite.")]
        public Sprite Icon;

        [Header("When it can be drawn")]
        [Tooltip("Every one of these runs cleared before this quest can reach the board. For a one-time quest, " +
                 "this is the point in the campaign it shows up at.")]
        public List<string> RequiredRunKeys = new List<string>();

        [Tooltip("Only once the party owns this item, worn or carried (the Robe of Hidden Potential): a quest " +
                 "that turns up when its item is picked up. Owning the Target Item counts too. Empty: no condition.")]
        public ItemSO RequiredItem;

        [Header("Reward")]
        [Tooltip("Handed over on collecting - a recipe or a material. Skipped when it is a recipe already known.")]
        public ItemSO RewardItem;

        [Min(1)] public int RewardItemCount = 1;

        [Tooltip("A second item handed over beside Reward Item, for a quest that pays both - the Echo Stone, " +
                 "the quest-only material that buys ability charge nodes on the sphere grid (2026-12-05). Empty: none.")]
        public ItemSO RewardMaterial;

        [Tooltip("How many of Reward Material. 0 pays none.")]
        [Min(0)] public int RewardMaterialCount;

        [Min(0)] public int RewardGold;

        [Tooltip("Banked XP for every hero the player owns, benched ones included.")]
        [Min(0)] public int RewardXp;

        /// <summary>The board's picture: <see cref="Icon"/>, else the target's sprite.</summary>
        public Sprite BoardIcon => Icon != null ? Icon : (Target != null ? Target.Sprite : null);

        /// <summary>Whether killing this enemy counts toward the quest.</summary>
        public bool Counts(string enemyKey, UnitTraits traits, bool onRevisit)
        {
            if (Kind != QuestKind.KillCount || (RevisitOnly && !onRevisit))
            {
                return false;
            }
            if (Target != null)
            {
                return !string.IsNullOrEmpty(enemyKey) && Target.SaveKey == enemyKey;
            }
            return TargetTraits == UnitTraits.None || (traits & TargetTraits) != 0;
        }

        /// <summary>Whether the quest's conditions hold for a save with these runs cleared and, when it asks
        /// for an item (<see cref="RequiredItem"/>), owning what <paramref name="owns"/> says it owns.</summary>
        public bool Unlocked(ICollection<string> completedRunKeys, System.Func<ItemSO, bool> owns = null)
        {
            if (RequiredItem != null
                && (owns == null || (!owns(RequiredItem) && (TargetItem == null || !owns(TargetItem)))))
            {
                return false;
            }
            if (RequiredRunKeys == null)
            {
                return true;
            }
            foreach (var key in RequiredRunKeys)
            {
                if (!string.IsNullOrEmpty(key) && (completedRunKeys == null || !completedRunKeys.Contains(key)))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
