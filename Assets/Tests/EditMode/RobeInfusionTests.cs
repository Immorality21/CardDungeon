using System.Collections.Generic;
using System.Linq;
using Assets.Scripts.Dungeon;
using Assets.Scripts.Hub.Quests;
using Assets.Scripts.Items;
using Assets.Scripts.Rooms.Events;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.EditMode
{
    /// <summary>
    /// The Robe of Hidden Potential: a quest that turns up when the robe is picked up, an altar that waits for a
    /// revisit of the Sealed Archive at Fear 1, and two Hex Silk that wake the robe in place.
    /// </summary>
    public class RobeInfusionTests
    {
        private const string PlainPath = "Assets/ScriptableObjects/Items/RobeOfHiddenPotential.asset";
        private const string AwakePath = "Assets/ScriptableObjects/Items/RobeOfAwakenedPotential.asset";
        private const string AltarPath = "Assets/ScriptableObjects/RoomEvents/AltarOfInfusion.asset";
        private const string QuestPath = "Assets/ScriptableObjects/Quests/ArchiveInfusion.asset";

        private readonly List<ScriptableObject> _created = new List<ScriptableObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var asset in _created)
            {
                Object.DestroyImmediate(asset);
            }
            _created.Clear();
        }

        private ItemSO Robe(string key)
        {
            var item = ScriptableObject.CreateInstance<ItemSO>();
            _created.Add(item);
            item.Key = key;
            item.Category = ItemCategory.Equipment;
            item.SlotType = SlotType.Chest;
            return item;
        }

        private QuestSO ItemQuest(ItemSO needs, ItemSO target)
        {
            var quest = ScriptableObject.CreateInstance<QuestSO>();
            _created.Add(quest);
            quest.Key = "Infuse";
            quest.Kind = QuestKind.ObtainItem;
            quest.OneTime = true;
            quest.Count = 1;
            quest.RequiredItem = needs;
            quest.TargetItem = target;
            return quest;
        }

        // --- Infusing --------------------------------------------------------

        [Test]
        public void Infuse_AWornRobe_StaysWornInTheSameSlot()
        {
            var plain = Robe("Plain");
            var awake = Robe("Awake");
            var items = new List<ItemSaveData>
            {
                new ItemSaveData { ItemKey = "Plain", Quantity = 1, EquippedSlot = "Chest", EquippedHeroKey = "Mage" }
            };
            var entry = InventoryOperations.Infuse(items, plain, awake);
            Assert.IsNotNull(entry);
            Assert.AreEqual("Awake", entry.ItemKey);
            Assert.AreEqual("Chest", entry.EquippedSlot);
            Assert.AreEqual("Mage", entry.EquippedHeroKey);
            Assert.AreEqual(1, items.Count);
        }

        [Test]
        public void Infuse_PrefersTheWornCopy_AndNeedsOne()
        {
            var plain = Robe("Plain");
            var awake = Robe("Awake");
            var items = new List<ItemSaveData>
            {
                new ItemSaveData { ItemKey = "Plain", Quantity = 1 },
                new ItemSaveData { ItemKey = "Plain", Quantity = 1, EquippedSlot = "Chest", EquippedHeroKey = "Mage" }
            };
            Assert.AreEqual("Mage", InventoryOperations.Infuse(items, plain, awake).EquippedHeroKey);
            Assert.IsNull(InventoryOperations.Infuse(new List<ItemSaveData>(), plain, awake));
        }

        // --- The altar -------------------------------------------------------

        [Test]
        public void TheAltar_WaitsForARevisitAtFear1_AndForTheRobe()
        {
            Assert.IsTrue(RoomEventSpawn.MeetsRevisitGate(-1, false, 0));
            Assert.IsFalse(RoomEventSpawn.MeetsRevisitGate(1, false, 0));
            Assert.IsFalse(RoomEventSpawn.MeetsRevisitGate(1, true, 0));
            Assert.IsTrue(RoomEventSpawn.MeetsRevisitGate(1, true, 2));

            var plain = Robe("Plain");
            Assert.IsTrue(RoomEventSpawn.MeetsItemGate(null, _ => false));
            Assert.IsFalse(RoomEventSpawn.MeetsItemGate(plain, _ => false));
            Assert.IsTrue(RoomEventSpawn.MeetsItemGate(plain, i => i == plain));
        }

        [Test]
        public void BlockOf_NamesMissingMaterials_AfterTheItem()
        {
            var option = new RoomEventOption
            {
                RequiredItem = Robe("Plain"),
                RequiredMaterials = new List<MaterialCost> { new MaterialCost { Material = Robe("Silk"), Amount = 2 } }
            };
            Assert.AreEqual(OptionBlock.NeedsItem, RoomEventResolver.BlockOf(option, false, true, 0, false));
            Assert.AreEqual(OptionBlock.NeedsMaterials, RoomEventResolver.BlockOf(option, true, true, 0, false));
            Assert.AreEqual(OptionBlock.None, RoomEventResolver.BlockOf(option, true, true, 0, true));
        }

        // --- The quest -------------------------------------------------------

        [Test]
        public void AnItemQuest_IsPinnedOnceTheRobeIsOwned_BesideAFullBoard()
        {
            var plain = Robe("Plain");
            var awake = Robe("Awake");
            var quest = ItemQuest(plain, awake);
            var pool = new List<QuestSO> { quest };
            var save = new QuestSaveData();

            QuestOps.FillBoard(save, pool, new string[0], c => 0, null, _ => false);
            Assert.IsFalse(save.Board.Contains("Infuse"), "not before the robe");

            save.Board.AddRange(new[] { "A", "B", "C" });
            QuestOps.FillBoard(save, pool, new string[0], c => 0, null, i => i == plain);
            Assert.IsTrue(save.Board.Contains("Infuse"), "pinned once the robe is owned, three bounties or not");
        }

        [Test]
        public void RecordOwned_FinishesTheQuest_TakenOrNot()
        {
            var plain = Robe("Plain");
            var awake = Robe("Awake");
            var quest = ItemQuest(plain, awake);
            var pool = new List<QuestSO> { quest };
            var save = new QuestSaveData();
            save.Board.Add(quest.Key);

            Assert.IsFalse(QuestOps.RecordOwned(save, pool, i => i == plain));
            Assert.AreEqual(QuestState.Offered, QuestOps.StateOf(save, quest));
            Assert.IsTrue(QuestOps.RecordOwned(save, pool, i => i == awake));
            Assert.AreEqual(QuestState.Ready, QuestOps.StateOf(save, quest));
            Assert.IsTrue(QuestOps.Claim(save, quest));
            Assert.IsTrue(QuestOps.IsFinished(save, quest));
        }

        // --- The content -----------------------------------------------------

        [Test]
        public void TheRobeChain_IsAuthoredEndToEnd()
        {
            var plain = AssetDatabase.LoadAssetAtPath<ItemSO>(PlainPath);
            var awake = AssetDatabase.LoadAssetAtPath<ItemSO>(AwakePath);
            var altar = AssetDatabase.LoadAssetAtPath<RoomEventSO>(AltarPath);
            var quest = AssetDatabase.LoadAssetAtPath<QuestSO>(QuestPath);
            Assert.IsNotNull(plain);
            Assert.IsNotNull(awake);
            Assert.IsNotNull(altar);
            Assert.IsNotNull(quest);

            Assert.AreEqual(awake, plain.InfusesInto);
            Assert.IsTrue(plain.Unique && awake.Unique, "one of each, ever");
            Assert.AreEqual(1, plain.Bonuses.Count, "at first glance, only the +1 Intelligence");

            Assert.AreEqual(1, altar.MinRevisitFear);
            Assert.AreEqual(plain, altar.SpawnNeedsItem);
            var infuse = altar.Options[0];
            Assert.AreEqual(RoomEventOptionKind.Guaranteed, infuse.Kind, "a sure thing, no roll");
            Assert.AreEqual(plain, infuse.RequiredItem);
            Assert.IsTrue(infuse.KeepsRequiredItem);
            Assert.AreEqual("HexSilk", infuse.RequiredMaterials.Single().Material.Key);
            Assert.AreEqual(2, infuse.RequiredMaterials.Single().Amount);
            Assert.AreEqual(plain, infuse.Success.Single().InfusesItem);

            Assert.IsTrue(quest.OneTime);
            Assert.AreEqual(QuestKind.ObtainItem, quest.Kind);
            Assert.AreEqual(plain, quest.RequiredItem);
            Assert.AreEqual(awake, quest.TargetItem);
            Assert.Contains(quest, QuestCatalogSO.Load().Quests);

            var archive = AssetDatabase.LoadAssetAtPath<RunDefinitionSO>("Assets/ScriptableObjects/Runs/SealedArchive/SealedArchive.asset");
            Assert.IsTrue(archive.Levels.Any(l => l.BossDrops.Any(d => d.Item == plain && d.Chance > 0f)),
                "the Archive's boss can drop the robe");
            foreach (var floor in archive.Levels)
            {
                Assert.IsTrue(floor.LevelTemplate.RoomEvents.Any(e => e.Event == altar), floor.LevelTemplate.name + " lists the altar");
            }
        }
    }
}
