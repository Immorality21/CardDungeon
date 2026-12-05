using System;
using System.Collections.Generic;
using Assets.Scripts.Items;
using UnityEngine;
using ImmoralityGaming.Localization;

namespace Assets.Scripts.Rooms.Events
{
    /// <summary>How an option resolves when the player picks it.</summary>
    public enum RoomEventOptionKind
    {
        /// <summary>Rolled against the event's governing stat: <see cref="RoomEventOption.Success"/>
        /// on a pass, <see cref="RoomEventOption.Failure"/> on a miss. Consumes the event.</summary>
        StatCheck = 0,

        /// <summary>No roll - the success pool always applies. For a known trade: pull the lever and
        /// pay the price. Consumes the event.</summary>
        Guaranteed = 1,

        /// <summary>Walk away. Shows <see cref="DeclineText"/> and leaves the event <b>unconsumed</b>,
        /// so a party can come back for it later; the choice is deferred, not spent.</summary>
        Decline = 2
    }

    /// <summary>One choice offered by a <see cref="RoomEventSO"/> - "Pick it up" / "Leave it".</summary>
    [Serializable]
    public class RoomEventOption
    {
        [System.NonSerialized] private string _label;

        /// <summary>From the text table (<see cref="LabelKey"/>). Set only on instances built in code.</summary>
        public string Label
        {
            get { return _label ?? Loc.GetOrEmpty(LabelKey); }
            set { _label = value; }
        }

        [Tooltip("Text table key (Tools > Texts).")]
        [TextKey]
        public string LabelKey;

        public RoomEventOptionKind Kind = RoomEventOptionKind.StatCheck;

        [Header("Who can choose this")]
        [Tooltip("Shown but not selectable unless the party carries this item, and it is spent on " +
                 "choosing: the key to a door.")]
        public ItemSO RequiredItem;

        [Tooltip("The Required Item is needed but not spent: an outcome works it instead (Infuses Item).")]
        public bool KeepsRequiredItem;

        [Tooltip("Shown but not selectable unless the party carries all of these, and spent on choosing: " +
                 "the two Hex Silk an infusion takes.")]
        public List<MaterialCost> RequiredMaterials = new List<MaterialCost>();

        [Tooltip("Shown but not selectable while the party carries no consumable: a trade needs " +
                 "something to trade.")]
        public bool NeedsConsumable;

        [Tooltip("Paid from the gold found on this floor, and not selectable while there is less.")]
        [Min(0)] public int GoldCost;

        [System.NonSerialized] private string _declineText;

        /// <summary>From the text table (<see cref="DeclineTextKey"/>). Set only on instances built in code.</summary>
        public string DeclineText
        {
            get { return _declineText ?? Loc.GetOrEmpty(DeclineTextKey); }
            set { _declineText = value; }
        }

        [Tooltip("Text table key (Tools > Texts).")]
        [TextKey]
        public string DeclineTextKey;

        [Tooltip("Weighted pool for a passed check (and the only pool a Guaranteed option uses).")]
        public List<RoomEventOutcome> Success = new List<RoomEventOutcome>();

        [Tooltip("Weighted pool for a failed check. Failure costs the party something; it never " +
                 "ends the run.")]
        public List<RoomEventOutcome> Failure = new List<RoomEventOutcome>();

        /// <summary>Whether resolving this option spends the event for good.</summary>
        public bool ConsumesEvent
        {
            get { return Kind != RoomEventOptionKind.Decline; }
        }
    }
}
