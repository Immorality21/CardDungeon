using System;
using System.Collections.Generic;
using Assets.Scripts.Combat;
using Assets.Scripts.Dungeon;
using Assets.Scripts.Enemies;
using Assets.Scripts.Items;

namespace Assets.Scripts.Hub.Quests
{
    /// <summary>
    /// The quest board's rules, pure (owner, 2026-11-02): three <b>bounties</b> at a time drawn from the
    /// pool of unlocked ones; one not yet taken can be rerolled for gold; a collected one goes back into
    /// the pool and the slot is drawn again. <b>Quests</b> (<see cref="QuestSO.OneTime"/>, 2026-12-05) sit
    /// on the same board on top of the three: pinned there while their conditions hold, never rerolled,
    /// gone for good once collected. Counting toward a taken quest is here too. Rewards and gold are
    /// paid by <see cref="QuestRewards"/>; nothing here touches a file or a singleton.
    /// </summary>
    public static class QuestOps
    {
        public const int BoardSize = 3;

        /// <summary>What a reroll costs. Flat for now; a free daily one waits on the player's days.</summary>
        public const int RerollGold = 100;

        /// <summary>
        /// A collected quest sits out until this many other quests have been collected (owner,
        /// 2026-11-02: the bot found the quests that complete themselves - kill anything, take the
        /// stairs - coming straight back and making up half of what it collected).
        /// </summary>
        public const int CooldownCollections = 3;

        public static bool OnCooldown(QuestSaveData save, QuestSO quest)
        {
            if (save == null || save.Cooldowns == null || quest == null)
            {
                return false;
            }
            var cooldown = save.Cooldowns.Find(c => c != null && c.Key == quest.Key);
            return cooldown != null && save.Completed < cooldown.FreeAt;
        }

        public static QuestProgress Find(QuestSaveData save, QuestSO quest)
        {
            if (save == null || save.Quests == null || quest == null || string.IsNullOrEmpty(quest.Key))
            {
                return null;
            }
            return save.Quests.Find(q => q != null && q.Key == quest.Key);
        }

        public static QuestState StateOf(QuestSaveData save, QuestSO quest)
        {
            var progress = Find(save, quest);
            return progress != null ? progress.State : QuestState.Offered;
        }

        /// <summary>How far along it is, capped at its count.</summary>
        public static int ProgressOf(QuestSaveData save, QuestSO quest)
        {
            var progress = Find(save, quest);
            if (progress == null || quest == null)
            {
                return 0;
            }
            return progress.State == QuestState.Accepted ? progress.Count : quest.Count;
        }

        public static bool IsOnBoard(QuestSaveData save, QuestSO quest)
        {
            return save != null && quest != null && save.Board.Contains(quest.Key);
        }

        /// <summary>Whether a one-time quest has been collected, so it never comes back.</summary>
        public static bool IsFinished(QuestSaveData save, QuestSO quest)
        {
            return save != null && quest != null && save.Finished != null && save.Finished.Contains(quest.Key);
        }

        /// <summary>How many bounties (not one-time quests) are on the board: what the three slots count.</summary>
        public static int BountiesOnBoard(QuestSaveData save, IList<QuestSO> pool)
        {
            int count = 0;
            foreach (var key in save.Board)
            {
                var quest = FindInPool(pool, key);
                if (quest != null && !quest.OneTime)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>The board's quests: the one-time quests first, then the bounties in slot order (keys the
        /// catalog no longer has are skipped).</summary>
        public static List<QuestSO> BoardQuests(QuestSaveData save, IList<QuestSO> pool)
        {
            var result = new List<QuestSO>();
            if (save == null || pool == null)
            {
                return result;
            }
            foreach (bool oneTime in new[] { true, false })
            {
                foreach (var key in save.Board)
                {
                    var quest = FindInPool(pool, key);
                    if (quest != null && quest.OneTime == oneTime)
                    {
                        result.Add(quest);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Drops keys the catalog no longer has, and quests that can no longer be done (see
        /// <see cref="IsDoable"/>; one ready to collect stays), and fills every empty slot with a random
        /// unlocked, doable quest not already on the board. Returns whether the board changed.
        /// <paramref name="pick"/> takes a count and returns an index below it. <paramref name="runs"/> is
        /// every run of the campaign; null skips the doability check.
        /// </summary>
        public static bool FillBoard(QuestSaveData save, IList<QuestSO> pool, ICollection<string> completedRuns,
            Func<int, int> pick, IList<RunDefinitionSO> runs = null, Func<ItemSO, bool> owns = null)
        {
            if (save == null || pool == null)
            {
                return false;
            }
            int before = save.Board.Count;
            if (save.Finished == null)
            {
                save.Finished = new List<string>();
            }
            bool changed = save.Board.RemoveAll(k => FindInPool(pool, k) == null) > 0;
            changed |= DropUndoable(save, pool, completedRuns, runs);
            // The one-time quests whose moment has come are pinned on top of the three bounties.
            foreach (var quest in pool)
            {
                if (quest != null && quest.OneTime && !string.IsNullOrEmpty(quest.Key) && !save.Board.Contains(quest.Key)
                    && !IsFinished(save, quest) && quest.Unlocked(completedRuns, owns) && IsDoable(quest, runs, completedRuns))
                {
                    save.Board.Add(quest.Key);
                    changed = true;
                }
            }
            while (BountiesOnBoard(save, pool) < BoardSize)
            {
                var candidates = Drawable(save, pool, completedRuns, null, runs);
                if (candidates.Count == 0)
                {
                    break;
                }
                save.Board.Add(candidates[pick(candidates.Count)].Key);
            }
            return changed || save.Board.Count != before;
        }

        /// <summary>
        /// Swaps a quest on the board that is not yet taken for another drawable one, in the same slot.
        /// False, and nothing changes, when it is taken or nothing else can be drawn.
        /// </summary>
        public static bool Reroll(QuestSaveData save, IList<QuestSO> pool, ICollection<string> completedRuns,
            QuestSO quest, Func<int, int> pick, IList<RunDefinitionSO> runs = null)
        {
            if (!IsOnBoard(save, quest) || StateOf(save, quest) != QuestState.Offered || quest.OneTime)
            {
                return false;
            }
            var candidates = Drawable(save, pool, completedRuns, quest, runs);
            if (candidates.Count == 0)
            {
                return false;
            }
            save.Board[save.Board.IndexOf(quest.Key)] = candidates[pick(candidates.Count)].Key;
            return true;
        }

        /// <summary>Whether a reroll would find anything to swap in.</summary>
        public static bool CanReroll(QuestSaveData save, IList<QuestSO> pool, ICollection<string> completedRuns, QuestSO quest,
            IList<RunDefinitionSO> runs = null)
        {
            return IsOnBoard(save, quest) && StateOf(save, quest) == QuestState.Offered && !quest.OneTime
                && Drawable(save, pool, completedRuns, quest, runs).Count > 0;
        }

        /// <summary>
        /// Whether the player can still do <paramref name="quest"/> (playtest 4 finding 14: the board
        /// asked for the Abyssal Warden on a revisit, and no run it guards can be revisited). Only a kill
        /// quest whose <see cref="QuestSO.Target"/> is a boss - the boss, or one of its adds, of some
        /// run's floor - is checked: it is doable while one of those runs can still be played, which is
        /// a cleared <c>Repeatable</c> run for a <see cref="QuestSO.RevisitOnly"/> quest, and otherwise a
        /// <c>Repeatable</c> run or one not yet cleared. Any other quest (a kind, any enemy, an enemy the
        /// rooms spawn) is doable. Null <paramref name="runs"/> checks nothing.
        /// </summary>
        public static bool IsDoable(QuestSO quest, IList<RunDefinitionSO> runs, ICollection<string> completedRuns)
        {
            if (quest == null)
            {
                return false;
            }
            if (quest.Kind != QuestKind.KillCount || quest.Target == null || runs == null)
            {
                return true;
            }

            bool guardsAny = false;
            foreach (var run in runs)
            {
                if (run == null || !GuardsRun(run, quest.Target))
                {
                    continue;
                }
                guardsAny = true;
                bool cleared = completedRuns != null && completedRuns.Contains(CampaignOps.RunKeyOf(run));
                if (quest.RevisitOnly)
                {
                    if (cleared && run.Repeatable)
                    {
                        return true;
                    }
                }
                else if (run.Repeatable || !cleared)
                {
                    return true;
                }
            }
            return !guardsAny;
        }

        /// <summary>Takes a quest on the board. Only what happens after this counts.</summary>
        public static bool Accept(QuestSaveData save, QuestSO quest)
        {
            if (!IsOnBoard(save, quest) || StateOf(save, quest) != QuestState.Offered)
            {
                return false;
            }
            save.Quests.Add(new QuestProgress { Key = quest.Key, State = QuestState.Accepted, Count = 0 });
            return true;
        }

        /// <summary>One enemy fell. Returns whether anything changed, so a caller saves only then.</summary>
        public static bool RecordKill(QuestSaveData save, IEnumerable<QuestSO> quests, string enemyKey,
            UnitTraits traits = UnitTraits.None, bool onRevisit = false)
        {
            return Advance(save, quests, q => q.Counts(enemyKey, traits, onRevisit));
        }

        /// <summary>
        /// Every <see cref="QuestKind.ObtainItem"/> quest on the board whose item the party owns is done: ready to
        /// collect, taken or not (the altar is in the dungeon, the board in town - nobody should have to
        /// accept a quest to have finished it). Returns whether anything changed.
        /// </summary>
        public static bool RecordOwned(QuestSaveData save, IList<QuestSO> pool, Func<ItemSO, bool> owns)
        {
            if (save == null || pool == null || owns == null)
            {
                return false;
            }
            bool changed = false;
            foreach (var quest in BoardQuests(save, pool))
            {
                if (quest.Kind != QuestKind.ObtainItem || quest.TargetItem == null || !owns(quest.TargetItem))
                {
                    continue;
                }
                var progress = Find(save, quest);
                if (progress == null)
                {
                    save.Quests.Add(new QuestProgress { Key = quest.Key, State = QuestState.Ready, Count = quest.Count });
                    changed = true;
                }
                else if (progress.State != QuestState.Ready)
                {
                    progress.State = QuestState.Ready;
                    progress.Count = quest.Count;
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>The party fell, or the stairs were taken: counts toward every taken quest of that kind.</summary>
        public static bool RecordEvent(QuestSaveData save, IEnumerable<QuestSO> quests, QuestKind kind)
        {
            return Advance(save, quests, q => q.Kind == kind);
        }

        /// <summary>
        /// Marks a finished quest collected: it leaves the board and its progress is dropped. A bounty can be
        /// drawn again later; a one-time quest is recorded in <see cref="QuestSaveData.Finished"/> and never
        /// comes back. The caller pays the reward (and refills the board) when this returns true.
        /// </summary>
        public static bool Claim(QuestSaveData save, QuestSO quest)
        {
            var progress = Find(save, quest);
            if (progress == null || progress.State != QuestState.Ready)
            {
                return false;
            }
            save.Quests.Remove(progress);
            save.Board.Remove(quest.Key);
            if (quest.OneTime)
            {
                if (save.Finished == null)
                {
                    save.Finished = new List<string>();
                }
                if (!save.Finished.Contains(quest.Key))
                {
                    save.Finished.Add(quest.Key);
                }
                return true;
            }
            save.Completed++;
            save.Cooldowns.RemoveAll(c => c == null || c.Key == quest.Key || save.Completed >= c.FreeAt);
            save.Cooldowns.Add(new QuestCooldown { Key = quest.Key, FreeAt = save.Completed + CooldownCollections });
            return true;
        }

        /// <summary>Something at the tavern wants the player: a quest not yet taken, or one to collect.</summary>
        public static bool HasNews(QuestSaveData save, IList<QuestSO> pool)
        {
            foreach (var quest in BoardQuests(save, pool))
            {
                var state = StateOf(save, quest);
                if (state == QuestState.Offered || state == QuestState.Ready)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Advance(QuestSaveData save, IEnumerable<QuestSO> quests, Func<QuestSO, bool> counts)
        {
            if (save == null || quests == null)
            {
                return false;
            }
            bool changed = false;
            foreach (var quest in quests)
            {
                if (quest == null || !counts(quest))
                {
                    continue;
                }
                var progress = Find(save, quest);
                if (progress == null || progress.State != QuestState.Accepted)
                {
                    continue;
                }
                progress.Count++;
                if (progress.Count >= quest.Count)
                {
                    progress.Count = quest.Count;
                    progress.State = QuestState.Ready;
                }
                changed = true;
            }
            return changed;
        }

        /// <summary>Unlocked, doable quests not on the board and not cooling down (nor
        /// <paramref name="leaving"/>, which is never drawn back).</summary>
        private static List<QuestSO> Drawable(QuestSaveData save, IList<QuestSO> pool, ICollection<string> completedRuns,
            QuestSO leaving, IList<RunDefinitionSO> runs)
        {
            var result = new List<QuestSO>();
            foreach (var quest in pool)
            {
                if (quest != null && !quest.OneTime && !string.IsNullOrEmpty(quest.Key) && quest != leaving
                    && !save.Board.Contains(quest.Key) && !OnCooldown(save, quest) && quest.Unlocked(completedRuns)
                    && IsDoable(quest, runs, completedRuns))
                {
                    result.Add(quest);
                }
            }
            return result;
        }

        /// <summary>
        /// Takes quests off the board that can no longer be done, taken or not, with their progress (it
        /// could never finish). One ready to collect stays: the reward is earned.
        /// </summary>
        private static bool DropUndoable(QuestSaveData save, IList<QuestSO> pool, ICollection<string> completedRuns,
            IList<RunDefinitionSO> runs)
        {
            if (runs == null)
            {
                return false;
            }
            bool changed = false;
            for (int i = save.Board.Count - 1; i >= 0; i--)
            {
                var quest = FindInPool(pool, save.Board[i]);
                if (quest == null || StateOf(save, quest) == QuestState.Ready || IsDoable(quest, runs, completedRuns))
                {
                    continue;
                }
                var progress = Find(save, quest);
                if (progress != null)
                {
                    save.Quests.Remove(progress);
                }
                save.Board.RemoveAt(i);
                changed = true;
            }
            return changed;
        }

        /// <summary>Whether <paramref name="enemy"/> stands in a boss room of <paramref name="run"/>:
        /// the boss of one of its floors, or one of the boss's adds.</summary>
        private static bool GuardsRun(RunDefinitionSO run, EnemySO enemy)
        {
            if (run.Levels == null)
            {
                return false;
            }
            foreach (var level in run.Levels)
            {
                if (level == null || level.BossEnemy == null)
                {
                    continue;
                }
                if (SameEnemy(level.BossEnemy, enemy))
                {
                    return true;
                }
                foreach (var add in level.EnumerateBossAdds())
                {
                    if (SameEnemy(add, enemy))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool SameEnemy(EnemySO a, EnemySO b)
        {
            return a == b || (a != null && b != null && !string.IsNullOrEmpty(a.SaveKey) && a.SaveKey == b.SaveKey);
        }

        private static QuestSO FindInPool(IList<QuestSO> pool, string key)
        {
            foreach (var quest in pool)
            {
                if (quest != null && quest.Key == key)
                {
                    return quest;
                }
            }
            return null;
        }
    }
}
