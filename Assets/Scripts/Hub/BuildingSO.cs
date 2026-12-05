using System;
using System.Collections.Generic;
using Assets.Scripts.Items;
using UnityEngine;
using ImmoralityGaming.Localization;

namespace Assets.Scripts.Hub
{
    /// <summary>
    /// One lot in the town: what it opens, where it sits, and what it will eventually cost to place.
    /// Pure content — whether it is actually built lives in the save
    /// (<c>MetaProgressSaveData.Buildings</c>), the same split <see cref="Dungeon.CampaignSO"/> uses,
    /// so one authored town reads differently per save.
    ///
    /// <para><b>Two rectangles, on purpose.</b> <see cref="Position"/> + <see cref="HitSize"/> is
    /// the box you can click; <see cref="DrawOffset"/> + <see cref="DrawSize"/> is where the sprite
    /// actually paints. A painted town needs silhouettes that overlap — a tower behind a roof, a
    /// banner hanging past a wall — while UI Toolkit hit-testing stays stubbornly rectangular. Keep
    /// the two apart and the art can overlap freely while no lot ever steals another's clicks.</para>
    /// </summary>
    [CreateAssetMenu(menuName = "SO/Hub Building")]
    public class BuildingSO : ScriptableObject
    {
        [Tooltip("Stable save identifier, written into Meta.json when the lot is built. Treat as " +
                 "write-once, like HeroSO.Key - renaming it orphans every save that built it.")]
        [TextKeys("building", "name", "description")]
        public string Key;

        [System.NonSerialized] private string _displayName;

        /// <summary>From the text table (<c>building.{key}.name</c>). Set only on instances built in code.</summary>
        public string DisplayName
        {
            get { return _displayName ?? Loc.AssetText("building", Key, this, "name"); }
            set { _displayName = value; }
        }

        [System.NonSerialized] private string _blurb;

        /// <summary>From the text table (<c>building.{key}.description</c>). Set only on instances built in code.</summary>
        public string Blurb
        {
            get { return _blurb ?? Loc.AssetText("building", Key, this, "description"); }
            set { _blurb = value; }
        }

        [Tooltip("Which hub screen clicking this lot opens. Exactly one building per service - a " +
                 "service with no lot is a screen nobody can reach, which HubContentTests fails on.")]
        public HubService Service;

        // --- layout ---------------------------------------------------------------

        [Tooltip("Top-left corner of the lot, in the reference-rect pixels declared by HubSO. " +
                 "Positions are meaningless without that rect, which is why it lives on the hub " +
                 "asset rather than being implied by whatever resolution the art happened to be.")]
        public Vector2 Position;

        [Tooltip("Clickable size of the lot, in the same reference-rect pixels. UI Toolkit " +
                 "hit-testing is RECTANGULAR - an overlapping hit box steals its neighbour's " +
                 "clicks, so these must not overlap however the ART is drawn. HubContentTests " +
                 "fails on an overlap of these boxes, and deliberately says nothing about the " +
                 "draw rects, which are free to overlap.")]
        public Vector2 HitSize = new Vector2(150f, 110f);

        [Tooltip("Where the sprite paints, relative to Position. Sprites may overlap each other " +
                 "and spill outside the hit box - that is what makes a town look painted rather " +
                 "than tiled.")]
        public Vector2 DrawOffset;

        [Tooltip("Size the sprite paints at. Zero on either axis falls back to HitSize, so a lot " +
                 "authored before the split still draws exactly where it is clicked.")]
        public Vector2 DrawSize;

        [Tooltip("Paint order. UI Toolkit has no z-index: siblings paint in the order they are " +
                 "added, so this is the only way a building in front stays in front. Ties break on " +
                 "Position.y, which is the usual painter's-algorithm answer for a town.")]
        public int DrawOrder;

        // --- state art ------------------------------------------------------------

        [Tooltip("Absent: a bare lot. Null renders the flat placeholder, which is the whole " +
                 "placeholder-art bargain - the town has to be playable before it is drawn.")]
        public Sprite AbsentSprite;

        [Tooltip("Available: a foundation or scaffold. This is the state that makes a material " +
                 "worth wanting, so it should read as an invitation rather than as a ruin.")]
        public Sprite AvailableSprite;

        [Tooltip("Built, one sprite per level: element 0 is level 1. A level past the end of the " +
                 "list falls back to the last entry.")]
        public Sprite[] LevelSprites = new Sprite[0];

        // --- ambience (presentation only; HubView draws it) ------------------------

        [Tooltip("Frames played in a loop once the lot is built, in place of its level sprite - a fire " +
                 "that moves. Frame 0 should be the built sprite itself. Only author these for a " +
                 "building whose level sprites are all the same art, since they replace every level.")]
        public Sprite[] IdleFrames = new Sprite[0];

        [Min(1f)]
        [Tooltip("Frames per second for IdleFrames.")]
        public float IdleFps = 8f;

        [Tooltip("Lights that live on the lot once it is built: a glow that flickers, sparks, smoke. " +
                 "Points are measured from the top-left of the DrawRect, in design pixels.")]
        public List<HubAmbientLight> Lights = new List<HubAmbientLight>();

        // --- progression (authored now, read from HUB.md phase 4 onward) -----------

        [Tooltip("Placed on a fresh save, free, and can never be un-built. The campfire is the one " +
                 "building this is true of - the hub has to be usable in minute one.")]
        public bool PlacedByDefault;

        [Min(1)]
        [Tooltip("How far this building can be upgraded. 1 means placement is the whole of it.")]
        public int MaxLevel = 1;

        [Tooltip("Materials to place the lot. Materials gate WHETHER: they only come out of runs, " +
                 "so they make a building depend on where the player has BEEN rather than on how " +
                 "long they ground. Empty means placing it is free.")]
        public List<MaterialCost> PlacementCost = new List<MaterialCost>();

        [Tooltip("Gold for the FIRST upgrade (level 1 to 2). Later rungs cost a multiple of it - " +
                 "see BuildingOps.UpgradeCostForLevel - so a tall lot is a sink that scales, which " +
                 "is the whole point of gold gating WHEN. Gold keeps its tuition role. 0 with " +
                 "MaxLevel > 1 means the upgrade is free, which is almost certainly an authoring " +
                 "slip.")]
        public int GoldPerUpgrade;

        [Tooltip("Materials each upgrade asks for ON TOP of its gold: element 0 is the upgrade to level 2, " +
                 "element 1 to level 3, and so on. Empty (or a short list) means that rung costs gold only. " +
                 "The Merchant's rungs ask for a unique material that only a one-time tavern quest pays " +
                 "(owner, 2026-12-05), so a rung waits on having done something, not only on the purse.")]
        public List<BuildingUpgradeCost> UpgradeMaterials = new List<BuildingUpgradeCost>();

        [Tooltip("Text table keys of what each level GRANTS, in the player's words: element 0 describes level 1, " +
                 "element 1 level 2, and so on. HubContentTests fails on an upgradable lot that leaves a rung " +
                 "undescribed. Edit the wording here or in Tools > Texts.")]
        [TextKey]
        public string[] LevelGrantKeys = new string[0];

        [System.NonSerialized] private string[] _levelGrants;

        /// <summary>What each level grants, worded (<see cref="LevelGrantKeys"/>). Set only on instances built in code.</summary>
        public string[] LevelGrants
        {
            get { return _levelGrants ?? Array.ConvertAll(LevelGrantKeys ?? new string[0], Loc.GetOrEmpty); }
            set { _levelGrants = value; }
        }

        [Tooltip("Run keys that must ALL be cleared before the lot is even offered - the pacing " +
                 "dial. Empty means it is offered from the first visit. A lot nobody can reach is " +
                 "content nobody sees, so keep this shallow.")]
        public List<string> RequiredRunKeys = new List<string>();

        /// <summary>The save identifier: authored <see cref="Key"/>, falling back to the asset name
        /// so a building authored before the field existed still resolves.</summary>
        public string SaveKey => string.IsNullOrEmpty(Key) ? name : Key;

        /// <summary>The name to put on screen: authored <see cref="DisplayName"/>, falling back to
        /// the save key. Never mix the two up — one is data, the other is a label.</summary>
        public string Label => string.IsNullOrEmpty(DisplayName) ? SaveKey : DisplayName;

        /// <summary>Whether this lot can ever be raised past level 1.</summary>
        public bool IsUpgradable => MaxLevel > 1;
    }

    /// <summary>The materials one upgrade rung asks for (<see cref="BuildingSO.UpgradeMaterials"/>).</summary>
    [Serializable]
    public class BuildingUpgradeCost
    {
        public List<MaterialCost> Materials = new List<MaterialCost>();
    }
}
