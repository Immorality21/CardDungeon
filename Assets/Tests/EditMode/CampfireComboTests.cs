using System.Collections.Generic;
using Assets.Scripts.Cards;
using Assets.Scripts.Hub;
using NUnit.Framework;
using UnityEngine;

namespace Tests.EditMode
{
    /// <summary>
    /// What the campfire tells at levels 2 and 3 (<see cref="CampfireComboOps"/>): which of a hero's
    /// abilities combine with whose. The pairing rule has to match <see cref="ComboDetector"/>'s, or
    /// the fire promises a combo the fight never fires.
    /// </summary>
    public class CampfireComboTests
    {
        private readonly List<Object> _made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _made)
            {
                Object.DestroyImmediate(obj);
            }
            _made.Clear();
        }

        private MagicSO Ability(string key, params MagicTag[] tags)
        {
            var magic = ScriptableObject.CreateInstance<MagicSO>();
            magic.Key = key;
            magic.Tags = new List<MagicTag>(tags);
            _made.Add(magic);
            return magic;
        }

        private MagicComboSO Combo(string key, params MagicTag[] tags)
        {
            var combo = ScriptableObject.CreateInstance<MagicComboSO>();
            combo.Key = key;
            combo.RequiredTags = new List<MagicTag>(tags);
            _made.Add(combo);
            return combo;
        }

        [Test]
        public void Combines_EachAbilityBringsOneTag_True()
        {
            var ignite = Combo("ignite", MagicTag.Fire, MagicTag.Oil);
            Assert.IsTrue(CampfireComboOps.Combines(Ability("bolt", MagicTag.Fire), Ability("oil", MagicTag.Oil), ignite));
            Assert.IsTrue(CampfireComboOps.Combines(Ability("oil", MagicTag.Oil), Ability("bolt", MagicTag.Fire), ignite),
                "Either order sets it off.");
        }

        [Test]
        public void Combines_ATagMissing_False()
        {
            var ignite = Combo("ignite", MagicTag.Fire, MagicTag.Oil);
            Assert.IsFalse(CampfireComboOps.Combines(Ability("a", MagicTag.Fire), Ability("b", MagicTag.Fire), ignite));
        }

        [Test]
        public void Combines_OneSideBringsNothing_False()
        {
            // The detector needs a required tag on the target already AND one arriving.
            var ignite = Combo("ignite", MagicTag.Fire, MagicTag.Oil);
            Assert.IsFalse(CampfireComboOps.Combines(Ability("both", MagicTag.Fire, MagicTag.Oil), Ability("ice", MagicTag.Ice), ignite));
        }

        [Test]
        public void Combines_MatchesTheDetector()
        {
            var ignite = Combo("ignite", MagicTag.Fire, MagicTag.Oil);
            var detector = new ComboDetector(new List<MagicComboSO> { ignite });
            var cases = new[]
            {
                (Ability("f", MagicTag.Fire), Ability("o", MagicTag.Oil)),
                (Ability("f2", MagicTag.Fire), Ability("f3", MagicTag.Fire)),
                (Ability("fo", MagicTag.Fire, MagicTag.Oil), Ability("f4", MagicTag.Fire)),
                (Ability("fo2", MagicTag.Fire, MagicTag.Oil), Ability("i", MagicTag.Ice)),
            };
            foreach (var (first, second) in cases)
            {
                var tracker = new MagicTagTracker();
                var target = new MockCombatUnit("target", 5, 0, 100);
                tracker.ApplyTags(target, first.Tags, 3);
                bool fires = detector.DetectCombo(second.Tags, target, tracker) != null;
                Assert.AreEqual(fires, CampfireComboOps.Combines(first, second, ignite),
                    first.Key + " then " + second.Key);
            }
        }

        [Test]
        public void Find_GroupsPerComboAndPartner_WithTheAbilitiesOnEachSide()
        {
            var ignite = Combo("ignite", MagicTag.Fire, MagicTag.Oil);
            var freeze = Combo("freeze", MagicTag.Ice, MagicTag.Water);
            var bolt = Ability("bolt", MagicTag.Fire);
            var wave = Ability("wave", MagicTag.Fire);
            var oil = Ability("oil", MagicTag.Oil);
            var abilities = new List<OwnedAbility>
            {
                new OwnedAbility("mage", bolt),
                new OwnedAbility("mage", wave),
                new OwnedAbility("tinkerer", oil),
                new OwnedAbility("cleric", Ability("ice", MagicTag.Ice)),
            };

            var found = CampfireComboOps.Find("mage", abilities, new List<string> { "mage", "tinkerer", "cleric" },
                new List<MagicComboSO> { ignite, freeze });

            Assert.AreEqual(1, found.Count);
            Assert.AreSame(ignite, found[0].Combo);
            Assert.AreEqual("tinkerer", found[0].PartnerKey);
            CollectionAssert.AreEqual(new[] { bolt, wave }, found[0].Mine);
            CollectionAssert.AreEqual(new[] { oil }, found[0].Theirs);
        }

        [Test]
        public void Find_AHerosOwnPair_IsListedWithThemselves()
        {
            var ignite = Combo("ignite", MagicTag.Fire, MagicTag.Oil);
            var abilities = new List<OwnedAbility>
            {
                new OwnedAbility("tinkerer", Ability("oil", MagicTag.Oil)),
                new OwnedAbility("tinkerer", Ability("torch", MagicTag.Fire)),
            };
            var found = CampfireComboOps.Find("tinkerer", abilities, new List<string> { "tinkerer" },
                new List<MagicComboSO> { ignite });
            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("tinkerer", found[0].PartnerKey);
        }

        [Test]
        public void Find_APartnerNotListed_IsLeftOut()
        {
            var ignite = Combo("ignite", MagicTag.Fire, MagicTag.Oil);
            var abilities = new List<OwnedAbility>
            {
                new OwnedAbility("mage", Ability("bolt", MagicTag.Fire)),
                new OwnedAbility("tinkerer", Ability("oil", MagicTag.Oil)),
            };
            Assert.IsEmpty(CampfireComboOps.Find("mage", abilities, new List<string> { "mage" },
                new List<MagicComboSO> { ignite }));
        }
    }
}
