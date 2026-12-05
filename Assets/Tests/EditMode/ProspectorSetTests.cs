using System.Collections.Generic;
using Assets.Scripts.Hub;
using Assets.Scripts.Items;
using Assets.Scripts.Rooms;
using Assets.Scripts.UnitStats;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.EditMode
{
    /// <summary>The Prospector's set: more gold found per tier, unique pieces the Merchant sells from level 2.</summary>
    public class ProspectorSetTests
    {
        private static readonly string[] PiecePaths =
        {
            "Assets/ScriptableObjects/Items/ProspectorHat.asset",
            "Assets/ScriptableObjects/Items/ProspectorCoat.asset",
            "Assets/ScriptableObjects/Items/ProspectorGloves.asset",
            "Assets/ScriptableObjects/Items/ProspectorBoots.asset",
        };

        private static List<ItemSO> Pieces()
        {
            var pieces = new List<ItemSO>();
            foreach (var path in PiecePaths)
            {
                var item = AssetDatabase.LoadAssetAtPath<ItemSO>(path);
                Assert.IsNotNull(item, path);
                pieces.Add(item);
            }
            return pieces;
        }

        private static ItemSO Gear(string key, int merchantLevel = 1, bool unique = false)
        {
            var item = ScriptableObject.CreateInstance<ItemSO>();
            item.Key = key;
            item.Category = ItemCategory.Equipment;
            item.MerchantLevel = merchantLevel;
            item.Unique = unique;
            return item;
        }

        [Test]
        public void GoldFindPercent_GrowsWithPiecesWorn()
        {
            var pieces = Pieces();
            Assert.AreEqual(0, ItemSets.GoldFindPercent(pieces.GetRange(0, 1)));
            Assert.AreEqual(10, ItemSets.GoldFindPercent(pieces.GetRange(0, 2)));
            Assert.AreEqual(25, ItemSets.GoldFindPercent(pieces.GetRange(0, 3)));
            Assert.AreEqual(50, ItemSets.GoldFindPercent(pieces));
        }

        [Test]
        public void GoldFind_SumsHeroesAndRounds()
        {
            var pieces = Pieces();
            var party = new List<IEnumerable<ItemSO>> { pieces.GetRange(0, 2), pieces.GetRange(2, 2) };
            Assert.AreEqual(20, GoldFind.PercentFor(party));
            Assert.AreEqual(12, GoldFind.Apply(10, 20));
            Assert.AreEqual(15, GoldFind.Apply(10, 50));
            Assert.AreEqual(10, GoldFind.Apply(10, 0));
            Assert.AreEqual(0, GoldFind.Apply(0, 50));
        }

        [Test]
        public void Pieces_AreUniqueEvenAndForAnyone_FromMerchantLevel2()
        {
            foreach (var piece in Pieces())
            {
                Assert.IsTrue(piece.Unique, piece.Key);
                Assert.AreEqual(2, piece.MerchantLevel, piece.Key);
                Assert.IsTrue(piece.UsableByAnyone, piece.Key);
                Assert.IsFalse(piece.IsExclusive, piece.Key + " must be sold, so neither craft- nor drop-only");
                var values = new Dictionary<StatType, float>();
                foreach (var bonus in piece.Bonuses)
                {
                    values[bonus.StatType] = bonus.Value;
                }
                foreach (var stat in new[] { StatType.Strength, StatType.Endurance, StatType.Agility, StatType.Intelligence, StatType.Spirit, StatType.Luck })
                {
                    Assert.IsTrue(values.ContainsKey(stat), piece.Key + " lacks " + stat);
                    Assert.AreEqual(values[StatType.Strength], values[stat], piece.Key + ": the stats are even");
                }
            }
        }

        [Test]
        public void StockPool_HoldsLevelGatedGearBackUntilTheMerchantReachesIt()
        {
            var plain = Gear("Plain");
            var gated = Gear("Gated", merchantLevel: 2);
            var items = new[] { plain, gated };
            CollectionAssert.AreEqual(new[] { plain }, MerchantUI.StockPool(items, 1, _ => 0));
            CollectionAssert.AreEqual(new[] { plain, gated }, MerchantUI.StockPool(items, 2, _ => 0));
        }

        [Test]
        public void StockPool_LeavesOutAUniquePieceAlreadyOwned()
        {
            var unique = Gear("Unique", unique: true);
            var common = Gear("Common");
            var items = new[] { unique, common };
            CollectionAssert.AreEqual(new[] { unique, common }, MerchantUI.StockPool(items, 1, _ => 0));
            CollectionAssert.AreEqual(new[] { common }, MerchantUI.StockPool(items, 1, item => item == unique ? 1 : 0));
            Assert.IsFalse(MerchantUI.CanOffer(unique, item => 1));
            Assert.IsTrue(MerchantUI.CanOffer(common, item => 1));
        }

        [Test]
        public void ACache_NeverFindsAUniquePiece()
        {
            var unique = Gear("Unique", unique: true);
            Assert.IsNull(RoomKindRewards.PickTreasureItem(new[] { unique }, 3, () => 0f));
        }
    }
}
