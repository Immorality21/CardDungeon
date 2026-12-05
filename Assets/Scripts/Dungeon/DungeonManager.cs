using System.Collections.Generic;
using System.Linq;
using Assets.Scripts.Balance;
using Assets.Scripts.Cards;
using Assets.Scripts.Combat;
using Assets.Scripts.Enemies;
using Assets.Scripts.Heroes;
using Assets.Scripts.IO;
using Assets.Scripts.Items;
using Assets.Scripts.Progression;
using Assets.Scripts.Resources;
using Assets.Scripts.Rooms;
using Assets.Scripts.Tutorial;
using Assets.Scripts.UnitStats;
using ImmoralityGaming.Fundamentals;
using UnityEngine;
using UnityEngine.SceneManagement;
using Assets.Scripts.Events;

namespace Assets.Scripts.Dungeon
{
    public class DungeonManager : SingletonBehaviour<DungeonManager>
    {
        /// <summary>Sorting order of the things standing in a room - a chest/campfire, the stairs, a
        /// captive. Above the wall overlays (<see cref="Rooms.WallGenerator"/>, order 5), which
        /// otherwise cut into a marker on a tile next to a wall, and below the party (10) and the
        /// doors (20).</summary>
        private const int RoomMarkerSortOrder = 6;

        [SerializeField]
        private RoomManager _roomManager;

        [SerializeField]
        private GameObject _partyPrefab;

        [SerializeField]
        [Tooltip("Shared party roster (single source of truth, also read by the hub). Falls back to " +
                 "_heroDefinitions if unset.")]
        private PartyRosterSO _partyRoster;

        [SerializeField]
        private List<HeroSO> _heroDefinitions;


        /// <summary>
        /// The heroes that actually enter the dungeon: the party the player *selected* in the hub, not
        /// every hero they own and not every hero authored. A fresh save starts with
        /// <c>PartyRosterSO.StartingHeroes</c> and grows by rescuing captives,
        /// and is narrowed to a fielded lineup of at most <c>MetaProgressManager.GetPartyCap()</c> by
        /// the party-select screen. Falls back to the inline definitions when no roster is wired
        /// (free-play in the scene).
        ///
        /// <para>Party size is the game's strongest difficulty dial - each hero roughly halves
        /// per-enemy danger while quartering each hero's XP share - so this is the one place that
        /// decides both.</para>
        /// </summary>
        private List<HeroSO> FieldedHeroes()
        {
            if (PartyOverride != null && PartyOverride.Count > 0)
            {
                return PartyOverride;
            }
            if (_partyRoster != null && _partyRoster.Heroes.Count > 0)
            {
                var selected = HeroRoster.GetSelectedHeroes(_partyRoster, PartyCap());
                if (selected.Count > 0)
                {
                    return selected;
                }
            }
            return _heroDefinitions;
        }

        private static int PartyCap()
        {
            return MetaProgressManager.HasInstance
                ? MetaProgressManager.Instance.GetPartyCap()
                : PartySlots.BaseCap;
        }

        private RoomActionUI _roomActionUI;

        private RoomActionUI GetRoomActionUI()
        {
            if (_roomActionUI == null)
            {
                _roomActionUI = FindAnyObjectByType<RoomActionUI>(FindObjectsInactive.Include);
            }
            return _roomActionUI;
        }

        [SerializeField]
        private bool _randomGenerateOn;

        [SerializeField]
        private int _customSeed = 0;

        [SerializeField]
        private LevelDefinitionSO _testLevel;

        [SerializeField]
        private Sprite _exitRoomMarkerSprite;

        [Tooltip("The chests a cache room shows on a floor whose level names none of its own " +
                 "(LevelDefinitionSO.Chests). One is picked per room.")]
        [SerializeField]
        private List<ChestSkin> _genericChests = new List<ChestSkin>();

        public static int? SeedToLoad;
        public static LevelDefinitionSO LevelToLoad;
        public static RunDefinitionSO ActiveRun;
        public static int RunLevelIndex;

        /// <summary>How far into the campaign the active run sits, for fading out outgrown gear
        /// (<see cref="Items.LootRoller.DropChance(Items.ItemSO, int, int)"/>). 0 with no run.</summary>
        public static int LootCampaignStep => ActiveRun != null ? ActiveRun.SequenceIndex : 0;

        /// <summary>
        /// Tooling hand-off (the sandbox): when non-empty, these heroes enter the dungeon instead of
        /// the save's selected party — including heroes not in the roster catalog yet. Their XP and
        /// nodes still come from <c>Party.json</c> as usual. Null in normal play.
        /// </summary>
        public static List<HeroSO> PartyOverride;

        /// <summary>Tooling hand-off: the seed a freshly generated free-play dungeon uses, when set.
        /// Ignored when resuming a saved dungeon.</summary>
        public static int? SeedOverride;

        /// <summary>Tooling hand-off (the sandbox): draws every floor with this biome instead
        /// of the level's own. Null in normal play.</summary>
        public static BiomeSO BiomeOverride;

        /// <summary>
        /// Raised once a fresh dungeon is fully built and the party placed, just before the party
        /// enters the start room — the last moment rooms can be restocked unseen. Hands over the
        /// rooms (index order) and the start room. Not raised on a resume.
        /// </summary>
        public static event System.Action<List<Room>, Room> FreshDungeonSpawned;

        /// <summary>The active run's key (its asset name when it has none), or null outside a run.</summary>
        private static string CurrentRunKey =>
            ActiveRun == null ? null : (!string.IsNullOrEmpty(ActiveRun.Key) ? ActiveRun.Key : ActiveRun.name);

        /// <summary>True when the active run is on its last level (drives the run-complete fanfare).</summary>
        public static bool IsFinalRunLevel =>
            ActiveRun != null && RunLevelIndex == ActiveRun.Levels.Count - 1;
        public Party Party { get; private set; }
        public EquippedMagicState MagicState { get; private set; }

        /// <summary>The party's summons and their charges this run — on the same economy as
        /// <see cref="MagicState"/> (full at run start, restored at refuges, carried in Run.json).</summary>
        public SummonState Summons { get; private set; }

        /// <summary>Each hero's Ultra gauge, kept for the run and carried in Run.json beside the
        /// summons (COMBAT_DEPTH §13).</summary>
        public UltraGaugeState UltraGauges { get; private set; }

        /// <summary>
        /// Buffs and debuffs room events hung on the party, standing until the level is cleared.
        /// Level-scoped like health: <c>CombatManager</c> seeds each fight's buff tracker from here,
        /// so a curse picked up in a corridor is paid for in every encounter that follows.
        /// </summary>
        public Rooms.Events.LevelAfflictionTracker Afflictions { get; private set; }
            = new Rooms.Events.LevelAfflictionTracker();

        /// <summary>The level definition currently being played (drives the per-level combat backdrop).</summary>
        public LevelDefinitionSO CurrentLevel => _level;

        /// <summary>
        /// Every room on the floor, in generation order - so a room's index into this list is its
        /// <c>Room.RoomIndex</c>, the same key the dungeon save uses. Read-only on purpose: the
        /// floor's shape is generation's business, and the only caller so far is the map, which needs
        /// the whole graph rather than the room the party is standing in.
        /// </summary>
        public IReadOnlyList<Room> CurrentRooms =>
            _roomManager != null ? _roomManager.SpawnedRooms : null;

        /// <summary>
        /// The run entry for the level being played, or null in free-play. The entry is where a
        /// level's authored content that is not the room template lives - its boss, its rescue, and
        /// its enemy tuning.
        /// </summary>
        public RunLevelEntry CurrentLevelEntry =>
            ActiveRun != null && RunLevelIndex >= 0 && RunLevelIndex < ActiveRun.Levels.Count
                ? ActiveRun.Levels[RunLevelIndex]
                : null;

        private LevelDefinitionSO _level;
        private ManualLevelLayoutSO _manualLayout;
        private FileHandler _fileHandler;
        private int _currentSeed;

        private void Start()
        {
            _fileHandler = new FileHandler();
            _level = LevelToLoad != null ? LevelToLoad : _testLevel;
            LevelToLoad = null;

            // Defer inventory saves during dungeon play
            if (InventoryManager.HasInstance)
            {
                InventoryManager.Instance.SetDeferSaves(true);
            }

            // Subscribe to dungeon cleared event
            CombatManager.Instance.OnDungeonCleared += OnDungeonCleared;

            // Resolve manual layout from active run
            ManualLevelLayoutSO manualLayout = null;
            if (ActiveRun != null && RunLevelIndex >= 0 && RunLevelIndex < ActiveRun.Levels.Count)
            {
                manualLayout = ActiveRun.Levels[RunLevelIndex].ManualLayout;
            }

            if (manualLayout != null)
            {
                SpawnManualDungeon(manualLayout);
            }
            else if (SeedToLoad.HasValue)
            {
                var seed = SeedToLoad.Value;
                SeedToLoad = null;
                LoadSavedDungeon(seed);
            }
            else if (_randomGenerateOn)
            {
                SpawnDungeon();
            }
        }

        private void OnDestroy()
        {
            if (CombatManager.HasInstance)
            {
                CombatManager.Instance.OnDungeonCleared -= OnDungeonCleared;
            }
        }

        private void SpawnManualDungeon(ManualLevelLayoutSO layout)
        {
            _manualLayout = layout;
            var seed = layout.GetDeterministicSeed();
            _currentSeed = seed;
            Random.InitState(seed);

            // An EnemySO is a template; this level owns the numbers. Set before anything spawns,
            // and it covers SpawnSingle too - the boss, and whatever a room event wakes up.
            var levelEntry = CurrentLevelEntry;
            // The Fear level first: it rides on the tuning, so every spawn (and the boss, and
            // whatever a room event wakes) is scaled by the same rule the balance model prices.
            ApplyRunFear();
            EnemyManager.Instance.SetLevelTuning(
                LevelEnemyTuning.WithFear(levelEntry != null ? levelEntry.EnemyTuning : null, RunFear.Current));

            EnemyManager.Instance.CleanupEnemies();

            if (Party != null)
            {
                Destroy(Party.gameObject);
            }

            // Build dungeon from manual layout
            var rooms = _roomManager.BuildManualDungeon(layout, _level, seed, BiomeOverride);

            // Assign stable room indices
            for (int i = 0; i < rooms.Count; i++)
            {
                rooms[i].RoomIndex = i;
            }

            // Designate start and exit rooms
            var startRoom = rooms[layout.StartRoomIndex];
            var exitRoom = rooms[layout.ExitRoomIndex];
            exitRoom.IsExit = true;
            PlaceExitMarker(exitRoom);

            // Room kinds first, for the same reason as the generated path: a promoted room holds no
            // guards, and EnemyManager has to see the kind before it populates anything.
            PlaceRoomKinds(rooms, startRoom, layout);

            // Spawn enemies with manual overrides
            EnemyManager.Instance.SpawnEnemies(rooms, startRoom, layout.Rooms);
            PlaceBossIfConfigured(rooms);
            PlaceCaptiveIfConfigured(rooms, startRoom);
            PlaceRoomEvents(rooms, startRoom);

            // Check for saved state to resume
            DungeonSaveData saveData = null;
            if (SeedToLoad.HasValue)
            {
                saveData = DungeonSaveManager.Instance.Load(SeedToLoad.Value);
                SeedToLoad = null;
                if (saveData.Seed == 0)
                {
                    saveData = null;
                }
            }

            if (saveData != null && DungeonSaveCompatibility.IsCompatible(saveData, LevelKeyForSave(), rooms.Count, _roomManager.BiomeKey))
            {
                RestoreSavedState(saveData, rooms);
            }
            else
            {
                if (saveData != null)
                {
                    // The save is stale, not corrupt: start this level over rather than crashing on a
                    // room index that no longer exists. Everything outside the level - which run,
                    // which floor, XP, gear, meta progress - lives in other files and is untouched, so
                    // the run continues and only this floor's progress is lost.
                    Debug.LogWarning(
                        $"Dungeon save for seed {saveData.Seed} no longer matches the layout "
                        + $"'{LevelKeyForSave()}' generates ({DungeonSaveCompatibility.Describe(saveData, LevelKeyForSave(), rooms.Count, _roomManager.BiomeKey)}). "
                        + "Starting the level fresh.");
                }
                SpawnFreshDungeon(seed, rooms, startRoom);
            }
        }

        [ContextMenu("Spawn Dungeon")]
        private void SpawnDungeon()
        {
            SpawnDungeon(null);
        }

        private void SpawnDungeon(DungeonSaveData saveData)
        {
            var seed = _customSeed;

            if (saveData != null)
            {
                seed = saveData.Seed;
            }
            else if (SeedOverride.HasValue && SeedOverride.Value != 0)
            {
                seed = SeedOverride.Value;
            }
            else if (seed == 0)
            {
                seed = System.Guid.NewGuid().GetHashCode();
                Debug.Log(seed);
            }

            _currentSeed = seed;
            Random.InitState(seed);

            // An EnemySO is a template; this level owns the numbers. Set before anything spawns,
            // and it covers SpawnSingle too - the boss, and whatever a room event wakes up.
            var levelEntry = CurrentLevelEntry;
            // The Fear level first: it rides on the tuning, so every spawn (and the boss, and
            // whatever a room event wakes) is scaled by the same rule the balance model prices.
            ApplyRunFear();
            EnemyManager.Instance.SetLevelTuning(
                LevelEnemyTuning.WithFear(levelEntry != null ? levelEntry.EnemyTuning : null, RunFear.Current));

            EnemyManager.Instance.CleanupEnemies();

            if (Party != null)
            {
                Destroy(Party.gameObject);
            }

            // Step 1: Generate rooms, doors, and walls
            var rooms = _roomManager.GenerateDungeon(_level, seed, BiomeOverride);

            // Step 2: Assign stable room indices
            for (int i = 0; i < rooms.Count; i++)
            {
                rooms[i].RoomIndex = i;
            }

            // Step 3: Pick starting room (first room = graph root, always at one end)
            var startRoom = rooms[0];

            // Step 4: Designate exit room (farthest from start via BFS)
            DesignateExitRoom(rooms, startRoom);

            // Step 5: Decide what each room *is*, then populate it. Kinds come first because a
            // non-combat room holds no guards - EnemyManager reads the kind and skips it.
            PlaceRoomKinds(rooms, startRoom);

            // Step 6: Spawn enemies
            EnemyManager.Instance.SpawnEnemies(rooms, startRoom);
            PlaceBossIfConfigured(rooms);
            PlaceCaptiveIfConfigured(rooms, startRoom);
            PlaceRoomEvents(rooms, startRoom);

            if (saveData != null && DungeonSaveCompatibility.IsCompatible(saveData, LevelKeyForSave(), rooms.Count, _roomManager.BiomeKey))
            {
                RestoreSavedState(saveData, rooms);
            }
            else
            {
                if (saveData != null)
                {
                    // The save is stale, not corrupt: start this level over rather than crashing on a
                    // room index that no longer exists. Everything outside the level - which run,
                    // which floor, XP, gear, meta progress - lives in other files and is untouched, so
                    // the run continues and only this floor's progress is lost.
                    Debug.LogWarning(
                        $"Dungeon save for seed {saveData.Seed} no longer matches the layout "
                        + $"'{LevelKeyForSave()}' generates ({DungeonSaveCompatibility.Describe(saveData, LevelKeyForSave(), rooms.Count, _roomManager.BiomeKey)}). "
                        + "Starting the level fresh.");
                }
                SpawnFreshDungeon(seed, rooms, startRoom);
            }
        }

        /// <summary>The key a dungeon save for the current level is stamped with.</summary>
        private string LevelKeyForSave()
        {
            if (_level != null)
            {
                return _level.Key;
            }
            return _manualLayout != null ? _manualLayout.Key : "unknown";
        }

        private void SpawnFreshDungeon(int seed, List<Room> rooms, Room startRoom)
        {
            // Spawn party in the chosen starting room
            var partyObj = Instantiate(_partyPrefab, transform);
            Party = partyObj.GetComponent<Party>();
            Party.Initialize(FieldedHeroes());
            Party.HealAll();
            if (ActiveRun != null)
            {
                HealthCarry.Restore(Party, _fileHandler.Load<RunSaveData>(), CurrentRunKey, RunLevelIndex);
            }
            // Afflictions and the consumption ledger are level-scoped, so a fresh level starts clean
            // on both.
            Afflictions.Clear();
            if (ActiveRun != null)
            {
                Afflictions.Restore(_fileHandler.Load<RunSaveData>()?.RunAfflictions);
            }
            if (InventoryManager.HasInstance)
            {
                InventoryManager.Instance.BeginDungeonConsumption();
            }
            Party.PlaceInRoom(startRoom);
            GameManager.Instance.Initialize(Party, GetRoomActionUI());

            // Hide all rooms (fog of war), then reveal the starting room
            foreach (var room in rooms)
            {
                room.Hide();
            }
            startRoom.Reveal();

            // Initialize equipped-magic state, then fill it. Two sources, and which one applies is
            // decided by where in the run this level sits rather than by precedence:
            //
            //   mid-run  - restore Run.json, which holds the slots *and the spent charges* from the
            //              earlier floors of this run. Nothing else may touch them; re-seeding here
            //              would hand the party a free refill every time they took a staircase.
            //   run start - build the kit from scratch: each hero's chosen loadout (MagicLoadout.json)
            //              resolved against what their sphere grid says they know, at full charges.
            //
            // Before 2026-09-04 the loadout file held slots rather than choices, because Draw meant a
            // kit was something a run *accumulated* and had to be carried forward. Magic comes off
            // the grid now, so there is nothing to carry - only a choice to re-apply.
            MagicState = new EquippedMagicState();
            MagicState.Initialize(Party.Heroes);

            if (MagicCatalog.HasInstance)
            {
                var carried = ActiveRun != null ? _fileHandler.Load<RunSaveData>().EquippedMagic : null;
                if (carried != null && carried.Count > 0)
                {
                    MagicState.Restore(carried, MagicCatalog.Instance.GetMagic);
                }

                // Then the hub's loadout fills whatever slot is still empty, at full charges: a
                // hero with no entry (fielded for the first time) arrives fully armed like a
                // rescue, and a spell learned or a slot bought between floors lands in the space
                // it was paid for (playtest 2 finding 1). Seeding never overwrites, so a carried
                // spell keeps its spent charges and cannot be swapped for a fresh one mid-run.
                if (!EquippedMagicState.RefillsOnLevelStart(RunLevelIndex))
                {
                    var chosen = _fileHandler.Load<MagicLoadoutSaveData>();
                    MagicState.SeedFromLoadout(Party.Heroes, chosen.ChosenFor, MagicCatalog.Instance.GetMagic);
                }
            }

            // Charges are a *run* resource: spent across floors, restored only by resting in a
            // refuge. So the run's opening floor fills every slot; after that nothing here refills.
            // A per-level refill would hand the resource back before it ran out, and a per-fight one
            // (what this used to do) made magic effectively infinite.
            if (EquippedMagicState.RefillsOnLevelStart(RunLevelIndex))
            {
                if (MagicCatalog.HasInstance)
                {
                    var chosen = _fileHandler.Load<MagicLoadoutSaveData>();
                    MagicState.SeedFromLoadout(
                        Party.Heroes, chosen.ChosenFor, MagicCatalog.Instance.GetMagic);
                }
                MagicState.RefillCharges();
            }

            // Summons ride the same economy: full on a run's first floor, otherwise whatever the
            // earlier floors left (Run.json). Every summon a hero knows is carried - no loadout.
            Summons = new SummonState();
            Summons.Initialize(Party.Heroes, SummonCatalogSO.Resolve);
            if (ActiveRun != null && !EquippedMagicState.RefillsOnLevelStart(RunLevelIndex))
            {
                Summons.Restore(_fileHandler.Load<RunSaveData>().SummonCharges);
            }

            // Ultra gauges are kept for the run (COMBAT_DEPTH §13): empty on its first floor, otherwise
            // whatever the earlier floors built.
            UltraGauges = new UltraGaugeState();
            if (ActiveRun != null && !EquippedMagicState.RefillsOnLevelStart(RunLevelIndex))
            {
                UltraGauges.Restore(_fileHandler.Load<RunSaveData>().UltraGauges);
            }

            // Stock the potion belt - on a run's FIRST floor only (owner, playtest 3 finding 5): potions
            // drunk on floor 1 stay gone for floor 2. Each slotted type is filled to its capacity and an
            // unslotted type emptied: the belt is what the party carries, and potions are found nowhere
            // else. The balance model spends it the same way since 2026-11-01 - see docs/BALANCING.md
            // §5am.
            var belt = PotionBeltSO.Load();
            if (belt != null && InventoryManager.HasInstance && MetaProgressManager.HasInstance
                && EquippedMagicState.RefillsOnLevelStart(RunLevelIndex))
            {
                var stock = PotionBeltOps.RunStartStock(belt, PotionBeltState.Loadout(belt), PotionBeltState.Capacity);
                foreach (var line in stock)
                {
                    int before = InventoryManager.Instance.GetConsumableQuantity(line.Key.Key);
                    InventoryManager.Instance.SetBeltStock(line.Key, line.Value);
                    int refilled = line.Value - before;
                    if (refilled > 0)
                    {
                        // Saves are deferred, so the refill is not on disk: without this the level-clear
                        // summary would list the belt's own refill as potions found on the floor.
                        _levelStartGrants.Add(new ItemSaveData { ItemKey = line.Key.Key, Quantity = refilled });
                    }
                }
            }

            // Initialize save manager and persist initial state
            var levelKey = LevelKeyForSave();
            DungeonSaveManager.Instance.Initialize(seed, levelKey, _roomManager.BiomeKey, rooms, startRoom.RoomIndex);
            DungeonSaveManager.Instance.Save(startRoom);

            // Store active dungeon seed in run save so we can resume
            if (ActiveRun != null)
            {
                var runSave = _fileHandler.Load<RunSaveData>();
                runSave.ActiveDungeonSeed = seed;
                _fileHandler.Save(runSave);
            }

            FreshDungeonSpawned?.Invoke(rooms, startRoom);
            GameEvents.Publish(new LevelStarted { RunKey = CurrentRunKey, LevelIndex = RunLevelIndex, Fresh = true });

            GameManager.Instance.EnterRoom(startRoom);
        }

        private void RestoreSavedState(DungeonSaveData saveData, List<Room> rooms)
        {
            // Two shapes of resume, and the difference is one flag. An ordinary one puts the floor
            // back exactly as it was left. A *restart* (the player walked out through the pause menu)
            // stands the enemies back up and starts them at the door - but still restores everything
            // below, because the party is not what resets.
            bool restart = saveData.RestartAtEntrance;

            foreach (var roomData in saveData.Rooms)
            {
                if (roomData.RoomIndex < 0 || roomData.RoomIndex >= rooms.Count)
                {
                    continue;
                }

                var room = rooms[roomData.RoomIndex];

                // Re-apply the room's event state *before* trimming enemies: a consumed event may
                // have woken something, and those spawns have to exist again before the saved
                // enemy count decides how many of them the player has since killed. On a restart
                // the room already holds its full complement, so the wake-ups would be spawned on
                // top of them - the event is only marked resolved, so it cannot be re-rolled.
                RestoreRoomEvent(room, roomData, respawnAwakened: !restart);

                // A looted cache stays looted and a spent refuge stays spent, restart or not.
                // Otherwise "use the refuge, quit, use it again" would be a healing loop, which is
                // the exact thing carrying health across the quit is there to prevent.
                RestoreRoomKind(room, roomData);

                if (restart)
                {
                    continue;
                }

                // Remove killed enemies based on saved counts.
                while (room.Enemies.Count > roomData.EnemyCount)
                {
                    var last = room.Enemies[room.Enemies.Count - 1];
                    room.Enemies.RemoveAt(room.Enemies.Count - 1);
                    if (last != null)
                    {
                        Destroy(last.gameObject);
                    }
                }
            }

            // Spawn party in the saved current room. Clamped as well as gated: IsSaveCompatible is the
            // real check, and this is here so a future caller that forgets it lands the party in a real
            // room instead of throwing.
            var currentRoom = rooms[Mathf.Clamp(saveData.CurrentRoomIndex, 0, rooms.Count - 1)];
            var partyObj = Instantiate(_partyPrefab, transform);
            Party = partyObj.GetComponent<Party>();
            Party.Initialize(FieldedHeroes());

            // Health carries across the resume. Party.Initialize derives every hero full, which is
            // right for a fresh level and wrong here: health only refills on entering a *new*
            // dungeon, so restoring it full made quitting to the menu a heal, and undid the damage
            // every room event had already charged for.
            foreach (var hero in Party.Heroes)
            {
                if (hero == null || hero.Stats == null)
                {
                    continue;
                }
                HealthOps.Set(hero, PartyHealthSnapshot.HealthFor(saveData.HeroHealth, hero.HeroKey, hero.GetEffectiveMaxHealth()),
                    new HealthSource(null, HealthCause.Refill), null);
            }

            Party.PlaceInRoom(currentRoom);
            GameManager.Instance.Initialize(Party, GetRoomActionUI());

            // Hide all rooms, then reveal explored ones
            foreach (var room in rooms)
            {
                room.Hide();
            }

            // A restart re-walks the floor, so it re-explores it too - the map going dark again is
            // the readable half of "you are back at the start".
            if (!restart)
            {
                foreach (var roomData in saveData.Rooms)
                {
                    if (roomData.IsExplored && roomData.RoomIndex >= 0 && roomData.RoomIndex < rooms.Count)
                    {
                        rooms[roomData.RoomIndex].Reveal();
                    }
                }
            }

            // Restore equipped-magic state from the dungeon save (mid-level resume)
            MagicState = new EquippedMagicState();
            MagicState.Initialize(Party.Heroes);
            if (MagicCatalog.HasInstance)
            {
                MagicState.Restore(saveData.EquippedMagic, MagicCatalog.Instance.GetMagic);
                // Same rule as a fresh floor: an empty slot takes from the hub's loadout, so a
                // spell learned while the floor was paused is not lost until the next run.
                var chosen = _fileHandler.Load<MagicLoadoutSaveData>();
                MagicState.SeedFromLoadout(Party.Heroes, chosen.ChosenFor, MagicCatalog.Instance.GetMagic);
            }

            Summons = new SummonState();
            Summons.Initialize(Party.Heroes, SummonCatalogSO.Resolve);
            Summons.Restore(saveData.SummonCharges);

            UltraGauges = new UltraGaugeState();
            UltraGauges.Restore(saveData.UltraGauges);

            Afflictions.Restore(saveData.Afflictions);

            // Re-spend the consumables this level had already used. Consumables live in the item
            // collection, which is deferred until level clear, so a resume otherwise came back with
            // a full potion belt - the same free-heal this hero-health restore closes, in the other
            // half of the sustain pool. The reconcile is idempotent, so it is correct whether or not
            // InventoryManager survived the scene change with the potions already gone.
            if (InventoryManager.HasInstance)
            {
                InventoryManager.Instance.ReconcileDungeonConsumption(saveData.ConsumablesSpent);
            }

            DungeonSaveManager.Instance.Initialize(
                saveData.Seed, LevelKeyForSave(), _roomManager.BiomeKey, rooms, saveData.StartRoomIndex);
            GameEvents.Publish(new LevelStarted { RunKey = CurrentRunKey, LevelIndex = RunLevelIndex, Fresh = false });
            GameManager.Instance.EnterRoom(currentRoom);
        }

        private void DesignateExitRoom(List<Room> rooms, Room startRoom)
        {
            var distance = new Dictionary<Room, int>();
            var queue = new Queue<Room>();

            distance[startRoom] = 0;
            queue.Enqueue(startRoom);

            Room farthest = startRoom;
            int maxDist = 0;

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                foreach (var door in current.Doors)
                {
                    var neighbor = door.GetOtherRoom(current);
                    if (neighbor != null && !distance.ContainsKey(neighbor))
                    {
                        var dist = distance[current] + 1;
                        distance[neighbor] = dist;
                        queue.Enqueue(neighbor);

                        if (dist > maxDist)
                        {
                            maxDist = dist;
                            farthest = neighbor;
                        }
                    }
                }
            }

            farthest.IsExit = true;
            PlaceExitMarker(farthest);
        }

        /// <summary>
        /// If the active run's current level defines a boss, guarantees it in the exit room so the
        /// level climaxes in a boss fight. No-op for normal levels or free-play. Must run after the
        /// exit room is designated and normal enemies are spawned.
        ///
        /// The room's rolled spawns are wiped first, so the boss's only company is the level's
        /// authored <see cref="RunLevelEntry.BossAdds"/>. It used to be none at all, which put
        /// <c>MinBossToTrashRatio</c> in direct conflict with dense trash rooms: with trash capped
        /// at two bodies, a boss alone cannot stay proportionate to the floor leading up to it.
        /// </summary>
        private void PlaceBossIfConfigured(List<Room> rooms)
        {
            if (ActiveRun == null || RunLevelIndex < 0 || RunLevelIndex >= ActiveRun.Levels.Count)
            {
                return;
            }

            var entry = ActiveRun.Levels[RunLevelIndex];
            var boss = entry.BossEnemy;
            if (boss == null)
            {
                return;
            }

            var exitRoom = rooms.FirstOrDefault(r => r != null && r.IsExit);
            if (exitRoom == null)
            {
                Debug.LogWarning("Boss configured for this level but no exit room was found; boss not placed.");
                return;
            }

            // Clear the exit room's rolled enemies so the climax is the authored fight and nothing
            // else - the boss plus its escort, never a boss on top of whatever the room rolled.
            EnemyManager.Instance.ClearRoomEnemies(exitRoom);

            // The boss lands first so it takes the room's preferred position and the adds arrange
            // themselves around it (Room.ClaimSpot keeps clear of what is already placed).
            var placed = EnemyManager.Instance.SpawnSingle(boss, exitRoom);
            if (placed != null)
            {
                placed.PlacedAsBoss = true;
            }

            foreach (var add in entry.EnumerateBossAdds())
            {
                EnemyManager.Instance.SpawnSingle(add, exitRoom);
            }
        }

        /// <summary>
        /// If the active run's current level defines a captive hero the player does not already own,
        /// puts them in one room off the critical endpoints. Skips the start room (a free hero on
        /// turn one is not a discovery) and the exit room (entering a cleared exit ends the level, so
        /// the player would never get the chance to act). Must run after the exit room is designated.
        ///
        /// Placement is deliberately random among the remaining rooms: on a generated level the
        /// captive may sit off the path and be missed, which is the intended risk. Hand-authored
        /// levels guarantee the find by shape - every room in the tutorial layout is on the route.
        /// </summary>
        private void PlaceCaptiveIfConfigured(List<Room> rooms, Room startRoom)
        {
            if (ActiveRun == null || RunLevelIndex < 0 || RunLevelIndex >= ActiveRun.Levels.Count)
            {
                return;
            }

            var captive = ActiveRun.Levels[RunLevelIndex].RescueHero;
            if (captive == null)
            {
                return;
            }

            // Already owned (a starting hero, or rescued on an earlier level) - nothing to find.
            if (_partyRoster != null && HeroRoster.Owns(_partyRoster, captive))
            {
                return;
            }

            var candidates = rooms
                .Where(r => r != null && r != startRoom && !r.IsExit && !r.RoomSO.IsConnectorRoom
                            && r.Kind.AcceptsOtherSpecials())
                .ToList();

            if (candidates.Count == 0)
            {
                Debug.LogWarning($"Captive {captive.DisplayName} configured but no eligible room was found; not placed.");
                return;
            }

            var room = candidates[Random.Range(0, candidates.Count)];
            room.CaptiveHero = captive;
            PlaceCaptiveMarker(room, captive);
        }

        /// <summary>
        /// Puts a room's event back the way the save left it. Two jobs: mark a resolved event
        /// consumed so it cannot be re-rolled, and re-spawn whatever its outcome woke up so quitting
        /// to the menu is not an escape from a fight the player started.
        ///
        /// <para>Guarded on the event key. Placement is seed-deterministic, so the same event should
        /// land in the same room - but if the pools have been re-authored since the save, a stale
        /// consumed flag would silently eat a different event, so a mismatch is left alone.</para>
        /// </summary>
        private void RestoreRoomEvent(Room room, RoomSaveData roomData, bool respawnAwakened = true)
        {
            if (!roomData.EventConsumed || room.RoomEvent == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(roomData.EventKey) && roomData.EventKey != room.RoomEvent.SaveKey)
            {
                Debug.LogWarning($"Room {roomData.RoomIndex} saved event '{roomData.EventKey}' but "
                    + $"regenerated '{room.RoomEvent.SaveKey}'; leaving it unconsumed.");
                return;
            }

            room.MarkEventResolved(roomData.EventOptionIndex, roomData.EventOutcomeIndex, roomData.EventSucceeded);
            room.EventLootClaimed = roomData.EventLootClaimed;
            room.SideRoomCleared = roomData.SideRoomCleared;

            var outcome = ResolvedOutcome(room.RoomEvent, roomData);
            if (outcome == null || outcome.AwakenedEnemies == null)
            {
                return;
            }

            // A fight still guarding an item stands up again even on a restart, or quitting would
            // lose the item the event promised.
            bool guardsLoot = outcome.AwakenedEnemies.Count > 0 && outcome.LootOneOf != null
                && outcome.LootOneOf.Count > 0 && !room.EventLootClaimed;
            if (!respawnAwakened && !guardsLoot)
            {
                return;
            }
            if (guardsLoot)
            {
                room.PendingEventLoot = outcome.LootOneOf;
            }

            foreach (var definition in outcome.AwakenedEnemies)
            {
                if (definition != null)
                {
                    EnemyManager.Instance.SpawnSingle(definition, room);
                }
            }
        }

        /// <summary>
        /// Re-applies a taken payload. The kind itself is regenerated from the seed, so the saved kind
        /// is only a guard: if the quotas or the RNG stream have shifted since, a consumed flag would
        /// otherwise empty a cache the player never opened.
        /// </summary>
        private void RestoreRoomKind(Room room, RoomSaveData roomData)
        {
            if (!roomData.KindConsumed || !room.Kind.HasPayload())
            {
                return;
            }

            if (roomData.Kind != (int)room.Kind)
            {
                Debug.LogWarning($"Room {roomData.RoomIndex} saved kind '{(RoomKind)roomData.Kind}' but "
                    + $"regenerated '{room.Kind}'; leaving its payload unspent.");
                return;
            }

            room.MarkPayloadTaken();
        }

        /// <summary>The outcome <paramref name="room"/>'s event resolved to, or null.</summary>
        public Rooms.Events.RoomEventOutcome ResolvedOutcomeOf(Room room)
        {
            if (room == null || room.RoomEvent == null || !room.EventConsumed)
            {
                return null;
            }
            return ResolvedOutcome(room.RoomEvent, new RoomSaveData
            {
                EventOptionIndex = room.EventOptionIndex,
                EventOutcomeIndex = room.EventOutcomeIndex,
                EventSucceeded = room.EventSucceeded
            });
        }

        /// <summary>Writes what lasts the run into the run save, at once: a floor can still be lost.</summary>
        public void SaveRunAfflictions()
        {
            if (ActiveRun == null)
            {
                return;
            }
            var runSave = _fileHandler.Load<RunSaveData>();
            if (runSave != null)
            {
                runSave.RunAfflictions = Afflictions.GetRunSaveData();
                _fileHandler.Save(runSave);
            }
        }

        /// <summary>
        /// The side room hanging off <paramref name="host"/>, built the first time it is asked for. What
        /// stands in it comes from the host's place on the floor, so a resumed floor gets the same room.
        /// </summary>
        public Room SideRoomFor(Room host, Rooms.Events.SideRoomSpec spec, List<Items.ItemSO> pendingLoot = null)
        {
            if (host.SideRoom != null)
            {
                return host.SideRoom;
            }

            int seed = host.GridPosition.x * 73856093 ^ host.GridPosition.y * 19349663;
            var side = _roomManager.BuildSideRoom(spec.Template, seed);
            side.RoomIndex = -1;
            side.HostRoom = host;
            side.SideSpec = spec;
            side.PendingEventLoot = pendingLoot;
            host.SideRoom = side;

            if (!spec.Mandatory)
            {
                PlaceReturnMarker(side, host);
            }
            if (spec.Chest)
            {
                side.Kind = RoomKind.Treasure;
                PlaceKindMarker(side);
            }
            if (host.SideRoomCleared)
            {
                side.MarkPayloadTaken();
                return side;
            }

            foreach (var guard in spec.Guards)
            {
                EnemyManager.Instance.SpawnSingle(guard, side);
            }

            var rng = new System.Random(seed);
            int count = spec.RollEnemyCount(rng.NextDouble(), rng.NextDouble());
            for (int i = 0; i < count; i++)
            {
                EnemyManager.Instance.SpawnSingle(spec.Enemies[rng.Next(spec.Enemies.Count)], side);
            }
            return side;
        }

        private void PlaceReturnMarker(Room side, Room host)
        {
            var markerObj = new GameObject("WayBack");
            markerObj.transform.SetParent(side.transform, false);
            markerObj.transform.position = side.ClaimTile(
                markerObj, side.GridPosition + new Vector2Int(side.RoomSO.Width / 2, 0), -0.5f);
            var sr = markerObj.AddComponent<SpriteRenderer>();
            sr.sprite = host.RoomEvent != null ? host.RoomEvent.SpentSprite : null;
            sr.sortingOrder = RoomMarkerSortOrder;
            side.ReturnMarker = sr;
        }

        /// <summary>The outcome the save says resolved, or null when the indices no longer fit.</summary>
        private Rooms.Events.RoomEventOutcome ResolvedOutcome(Rooms.Events.RoomEventSO roomEvent, RoomSaveData roomData)
        {
            if (roomData.EventOptionIndex < 0 || roomData.EventOptionIndex >= roomEvent.Options.Count)
            {
                return null;
            }

            var option = roomEvent.Options[roomData.EventOptionIndex];
            var pool = roomData.EventSucceeded ? option.Success : option.Failure;

            if (pool == null || roomData.EventOutcomeIndex < 0 || roomData.EventOutcomeIndex >= pool.Count)
            {
                return null;
            }

            return pool[roomData.EventOutcomeIndex];
        }

        /// <summary>
        /// Hands out this level's room events. Each room template lists the events it <i>can</i>
        /// offer; the level says how many rooms actually get one, so scarcity is a level-design knob
        /// and a template used three times does not repeat its event three times.
        ///
        /// <para>Skips the start room, the exit room, connectors and any room already holding a
        /// captive - the specials stay spread out. No event is placed twice in one level, so a level
        /// is a set of distinct decisions rather than the same gamble repeated.</para>
        ///
        /// <para>Placement is random but seed-deterministic, exactly like captive placement, which is
        /// what lets the dungeon save record only <i>that</i> an event was consumed and trust
        /// regeneration to put the same event back in the same room.</para>
        /// </summary>
        /// <summary>
        /// Promotes some of the level's ordinary rooms into non-combat kinds - a treasure cache, a
        /// refuge - per the level's quotas. Runs <b>before</b> anything is placed in a room, because
        /// every later pass reads the kind: enemies skip a promoted room, and captives and events
        /// leave it alone so the room offers exactly one thing.
        ///
        /// <para>Drawn from the same seeded RNG stream as the rest of generation, so a resumed level
        /// reproduces its own caches and refuges.</para>
        ///
        /// <para>A hand-drawn <paramref name="layout"/> can pin kinds to rooms
        /// (<see cref="ManualRoomEntry.Kind"/>). Those are applied first and count against the
        /// quotas, so the random draw only places what is left - and never lands on the fight a
        /// layout was drawn around.</para>
        /// </summary>
        private void PlaceRoomKinds(List<Room> rooms, Room startRoom, ManualLevelLayoutSO layout = null)
        {
            if (rooms == null)
            {
                return;
            }

            // Every room starts as whatever its template says it is; promotion only moves rooms the
            // template left as ordinary Combat.
            foreach (var room in rooms)
            {
                if (room != null && room.RoomSO != null)
                {
                    room.Kind = room.RoomSO.Kind;
                }
            }

            int authoredTreasure = 0;
            int authoredRest = 0;
            if (layout != null)
            {
                // Manual rooms are built in layout order, so the indices line up.
                for (int i = 0; i < rooms.Count; i++)
                {
                    var kind = layout.AuthoredKindAt(i);
                    if (kind == RoomKind.Combat || rooms[i] == null || rooms[i] == startRoom || rooms[i].IsExit)
                    {
                        continue;
                    }

                    rooms[i].Kind = kind;
                    PlaceKindMarker(rooms[i]);
                    if (kind == RoomKind.Treasure)
                    {
                        authoredTreasure++;
                    }
                    else if (kind == RoomKind.Rest)
                    {
                        authoredRest++;
                    }
                }
            }

            int treasureQuota = _level != null ? Mathf.Max(0, _level.TreasureRooms - authoredTreasure) : 0;
            int restQuota = _level != null ? Mathf.Max(0, _level.RestRooms - authoredRest) : 0;
            if (treasureQuota <= 0 && restQuota <= 0)
            {
                return;
            }

            var eligible = new List<int>();
            for (int i = 0; i < rooms.Count; i++)
            {
                if (IsKindEligible(rooms[i], startRoom))
                {
                    eligible.Add(i);
                }
            }

            // Dead ends first (playtest 4 finding 56): a one-door room with nothing in it is a walk
            // for nothing.
            var deadEnds = new List<int>();
            foreach (int i in eligible)
            {
                if (IsDeadEnd(rooms[i]))
                {
                    deadEnds.Add(i);
                }
            }

            var plan = RoomKindPlanner.Plan(
                eligible, treasureQuota, restQuota, count => Random.Range(0, count), deadEnds);

            foreach (var entry in plan)
            {
                var room = rooms[entry.Key];
                room.Kind = entry.Value;
                PlaceKindMarker(room);
            }
        }

        /// <summary>
        /// Whether an ordinary room can be promoted. The start room is out (a reward on turn one is
        /// not a find, and a refuge there is wasted at full health), the exit room is out because it
        /// holds the stairs and possibly the boss, and connectors are out because a hallway with a
        /// treasure chest in it is not a hallway.
        /// </summary>
        private bool IsKindEligible(Room room, Room startRoom)
        {
            return room != null
                   && room != startRoom
                   && !room.IsExit
                   && room.RoomSO != null
                   && room.RoomSO.Kind == RoomKind.Combat
                   && room.Kind == RoomKind.Combat;
        }

        /// <summary>A room with exactly one door: the end of a branch.</summary>
        private static bool IsDeadEnd(Room room)
        {
            return room != null && room.Doors != null && room.Doors.Count == 1;
        }

        /// <summary>
        /// Marks a payload room on the map. A reward the player cannot see is a reward they walk past
        /// - but the glyph has to be its <b>own</b> silhouette, not the exit door under a tint: the
        /// first version of this reused the exit sprite recoloured and read as a second staircase,
        /// which is worse than no marker at all. Loaded from Resources so the marker needs no scene
        /// wiring. A missing glyph is logged, never replaced by something that means "the way down",
        /// and the marker is placed all the same: it is the only way to use the room.
        /// </summary>
        private void PlaceKindMarker(Room room)
        {
            if (!room.Kind.HasPayload())
            {
                return;
            }

            bool treasure = room.Kind == RoomKind.Treasure;
            var chest = treasure ? ChestFor(room) : null;
            var sprite = chest != null ? chest.Closed : Combat.CombatIcons.Get(treasure ? "chest" : "campfire");
            if (sprite == null)
            {
                Debug.LogError($"DungeonManager: no marker sprite for a {room.Kind} room in level '{CurrentLevel?.name}'.");
            }

            var markerObj = new GameObject(room.Kind + "Marker");
            markerObj.transform.SetParent(room.transform, false);
            markerObj.transform.position = room.ClaimSpot(markerObj, -0.5f);
            var sr = markerObj.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = RoomMarkerSortOrder;
            room.KindMarker = sr;
            room.KindMarkerSpent = chest != null
                ? chest.Open
                : Combat.CombatIcons.Get(treasure ? "chest_open" : "campfire_out");
        }

        /// <summary>
        /// The chest a cache room shows: one of its level's own (a sunken chest in the March), else one
        /// of the generic ones (playtest 3 finding 14). Picked from the room's index rather than the
        /// seeded RNG, so a resumed floor shows the same chest without shifting what the seed places.
        /// Null falls back to the Resources chest.
        /// </summary>
        private ChestSkin ChestFor(Room room)
        {
            var pool = new List<ChestSkin>();
            var source = CurrentLevel != null && CurrentLevel.Chests != null && CurrentLevel.Chests.Count > 0
                ? CurrentLevel.Chests
                : _genericChests;
            if (source != null)
            {
                foreach (var skin in source)
                {
                    if (skin != null && skin.IsValid)
                    {
                        pool.Add(skin);
                    }
                }
            }
            if (pool.Count == 0)
            {
                return null;
            }
            int index = Mathf.Abs(room.RoomIndex * 7 + 3) % pool.Count;
            return pool[index];
        }

        private void PlaceRoomEvents(List<Room> rooms, Room startRoom)
        {
            if (rooms == null)
            {
                return;
            }

            // A teaching floor opts out entirely (RunLevelEntry.AllowRoomEvents).
            var entry = CurrentLevelEntry;
            if (entry != null && !entry.AllowRoomEvents)
            {
                return;
            }

            var pool = CurrentLevel != null ? CurrentLevel.RoomEvents : null;
            if (pool == null || pool.Count == 0)
            {
                return;
            }

            // Read once, not per roll: these load the party save. Ownership is the committed roster,
            // so a hero met earlier on this floor does not move placement between a save and resume.
            var partyStats = BestRosterStats();
            var ownedHeroKeys = _fileHandler.Load<PartySaveData>()?.OwnedHeroKeys;

            // One of each event per floor: the Treasury room is a quarter of some pools, and its
            // hoard came up three times on one floor (playtest 2 finding 15). A room whose only
            // event is already placed simply offers nothing.
            var placed = new List<Rooms.Events.RoomEventSO>();

            // Dead ends roll first, so each event's one placement lands at the end of a branch when it
            // can (playtest 4 finding 56).
            foreach (var room in RoomKindPlanner.PreferredFirst(rooms, IsDeadEnd))
            {
                if (!IsEventEligible(room, startRoom))
                {
                    continue;
                }

                // Each candidate gets its own roll, in authored order, and the first to pass takes
                // the room - a room only ever offers one thing.
                foreach (var option in pool)
                {
                    var candidate = option != null ? option.Event : null;
                    if (candidate == null || placed.Contains(candidate))
                    {
                        continue;
                    }

                    // A level-long buff or curse beside the stairs lasts for nothing.
                    if (room.IsExit && Rooms.Events.RoomEventSpawn.HasLevelLongEffects(candidate))
                    {
                        continue;
                    }

                    // Someone to meet who has already joined is nobody to meet.
                    if (Rooms.Events.RoomEventSpawn.GrantsOnlyOwnedHeroes(candidate, ownedHeroKeys))
                    {
                        continue;
                    }

                    // A catalogue with nothing left in it is furniture.
                    if (Rooms.Events.RoomEventSpawn.PaysPoolRecipe(candidate) && OpenEventRecipes().Count == 0)
                    {
                        continue;
                    }

                    // A grate needs a stretch of north wall with no door in it.
                    if (candidate.Placement == Rooms.Events.RoomEventPlacement.NorthWall && room.FreeNorthWallTile() == null)
                    {
                        continue;
                    }

                    // Some things wait for a harder visit (the Altar of Infusion: a revisit at Fear 1).
                    if (!Rooms.Events.RoomEventSpawn.MeetsRevisitGate(candidate.MinRevisitFear,
                            Combat.RunFear.Current.IsRevisit, Combat.RunFear.Current.Level))
                    {
                        continue;
                    }

                    // An altar that works one thing is not there for a party without it.
                    if (!Rooms.Events.RoomEventSpawn.MeetsItemGate(candidate.SpawnNeedsItem,
                            item => InventoryManager.HasInstance && InventoryManager.Instance.Holds(item)))
                    {
                        continue;
                    }

                    // The gate first: no point rolling for a tome nobody can read.
                    if (!Rooms.Events.RoomEventSpawn.MeetsRequirements(candidate.SpawnRequirements, partyStats))
                    {
                        continue;
                    }

                    float chance = Rooms.Events.RoomEventSpawn.ChancePercent(
                        option.ChancePercent,
                        partyStats[candidate.SpawnModifierStat],
                        candidate.SpawnModifierRate);

                    if (Rooms.Events.RoomEventSpawn.Spawns(chance, Random.Range(0f, 100f)))
                    {
                        room.RoomEvent = candidate;
                        placed.Add(candidate);
                        PlaceEventMarker(room);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// The recipes this level's events can still teach: not known yet, and open at this run's Fear
        /// level (<see cref="LevelDefinitionSO.EventRecipes"/>).
        /// </summary>
        public List<Items.ItemSO> OpenEventRecipes()
        {
            var level = CurrentLevel;
            if (level == null || level.EventRecipes == null || !InventoryManager.HasInstance)
            {
                return new List<Items.ItemSO>();
            }
            return level.EventRecipes.FindAll(r => r != null
                && !RunFear.Current.Withholds(r) && !InventoryManager.Instance.AlreadyKnown(r));
        }

        /// <summary>Puts <paramref name="roomEvent"/> in the room in place of what it rolled: the sandbox's way in.</summary>
        public void ReplaceRoomEvent(Room room, Rooms.Events.RoomEventSO roomEvent)
        {
            if (room.EventMarker != null)
            {
                room.ReleaseSpot(room.EventMarker.gameObject);
                Destroy(room.EventMarker.gameObject);
                room.EventMarker = null;
            }
            room.RoomEvent = roomEvent;
            PlaceEventMarker(room);
        }

        /// <summary>
        /// Stands the event's object in the room, seen before any fight there. Claiming a tile draws
        /// nothing from the seeded stream (<see cref="RoomSpotOps"/>), and this is the last pass.
        /// </summary>
        private void PlaceEventMarker(Room room)
        {
            var sprite = room.RoomEvent != null ? room.RoomEvent.WorldSprite : null;
            if (sprite == null)
            {
                return;
            }

            var markerObj = new GameObject(room.RoomEvent.SaveKey + "Marker");
            markerObj.transform.SetParent(room.transform, false);
            var wallTile = room.RoomEvent.Placement == Rooms.Events.RoomEventPlacement.NorthWall
                ? room.FreeNorthWallTile()
                : null;
            // On the wall it claims no floor: it blocks nothing, and is used from the tile below.
            markerObj.transform.position = wallTile.HasValue
                ? new Vector3(wallTile.Value.x, wallTile.Value.y, -0.5f)
                : room.ClaimSpot(markerObj, -0.5f);
            var sr = markerObj.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = RoomMarkerSortOrder;
            room.EventMarker = sr;
        }

        /// <summary>
        /// Whether a room can hold an event at all. The start room is skipped (an event on turn one is
        /// not a discovery), as are connectors and any room already holding a captive - the specials
        /// stay spread out. The exit room <i>is</i> eligible: taking the stairs is a button, so the
        /// player gets their turn in the room before the level ends.
        /// </summary>
        private bool IsEventEligible(Room room, Room startRoom)
        {
            return room != null
                   && room != startRoom
                   && room.CaptiveHero == null
                   && room.RoomSO != null
                   && !room.RoomSO.IsConnectorRoom
                   && room.Kind.AcceptsOtherSpecials();
        }

        /// <summary>
        /// Party-best effective value per stat, for the party as it enters this level: authored base
        /// stats, plus every sphere-grid node its saved activations have bought, plus equipped gear.
        /// The *fielded* party, not the owned roster - a benched hero's Intelligence cannot open a
        /// tome they are not there to read.
        ///
        /// <para>Built through <see cref="HeroStatCalculator"/> rather than <c>Hero</c>, because
        /// placement runs before the party is instantiated - and has to, since a resumed dungeon
        /// re-applies its saved event state before the party exists. <c>Hero.GetEffectiveStat</c>
        /// needs a live scene; the calculator re-derives the same numbers from the asset, the saved
        /// node keys and the gear loadout.</para>
        ///
        /// <para>Computed once per placement pass, not once per roll: it reads the party save off
        /// disk. Stable across a save and resume, which placement relies on - node activation is
        /// hub-only and gear is committed only on level clear, so mid-dungeon progress cannot move
        /// a spawn threshold.</para>
        /// </summary>
        private StatBlock BestRosterStats()
        {
            var best = new StatBlock();
            var partySave = _fileHandler.Load<PartySaveData>();

            foreach (var heroSO in FieldedHeroes())
            {
                if (heroSO == null)
                {
                    continue;
                }

                var baseStats = HeroStatCalculator.BaseStatsForNodes(heroSO, SavedNodesFor(partySave, heroSO.SaveKey));
                var gear = InventoryManager.HasInstance
                    ? InventoryManager.Instance.GetEquippedGear(heroSO.SaveKey)
                    : null;
                var effective = HeroStatCalculator.WithGear(baseStats, gear);

                foreach (var stat in StatCatalog.Types)
                {
                    if (effective[stat] > best[stat])
                    {
                        best[stat] = effective[stat];
                    }
                }
            }

            return best;
        }

        private static List<string> SavedNodesFor(PartySaveData partySave, string heroKey)
        {
            if (partySave == null || partySave.Heroes == null || string.IsNullOrEmpty(heroKey))
            {
                return new List<string>();
            }

            var entry = partySave.Heroes.Find(h => h != null && h.HeroKey == heroKey);
            return entry != null && entry.ActivatedNodes != null ? entry.ActivatedNodes : new List<string>();
        }

        /// <summary>
        /// Shows the captive in the room using their own portrait, so the room reads as holding
        /// someone without needing bespoke cage art. Tinted down to suggest captivity and to keep it
        /// distinct from the hero sprites that appear during combat fan-out.
        /// </summary>
        private void PlaceCaptiveMarker(Room room, HeroSO captive)
        {
            if (captive.Sprite == null)
            {
                return;
            }

            var markerObj = new GameObject("Captive");
            markerObj.transform.SetParent(room.transform, false);
            markerObj.transform.position = room.ClaimSpot(markerObj, -0.5f);

            var sr = markerObj.AddComponent<SpriteRenderer>();
            sr.sprite = captive.Sprite;
            sr.sortingOrder = RoomMarkerSortOrder;
            sr.color = new Color(0.55f, 0.55f, 0.7f, 1f);
            _captiveMarkers[room] = markerObj;
        }

        /// <summary>
        /// Frees the captive in <paramref name="room"/>: they join the live party at once so the
        /// rescue pays off in this level's remaining fights, and ownership is recorded *deferred* -
        /// written only when the level is cleared, so dying loses them along with the run's XP and
        /// loot. Returns false when there was nobody to free.
        /// </summary>
        public bool TryRescueCaptive(Room room)
        {
            if (room == null || room.CaptiveHero == null || Party == null)
            {
                return false;
            }

            var captive = room.CaptiveHero;
            // Cleared either way, so an already-present hero cannot re-trigger the marker.
            room.CaptiveHero = null;
            RemoveCaptiveMarker(room);

            var hero = JoinParty(captive);
            if (hero == null)
            {
                return false;
            }

            Debug.Log($"Rescued {captive.DisplayName}; party is now {Party.Heroes.Count} strong.");
            return true;
        }

        /// <summary>
        /// Adds <paramref name="heroSO"/> to the live party at once and records ownership
        /// <i>deferred</i> - written on level clear, forfeited on a wipe like XP and loot. The one
        /// path every mid-level hero source goes through: a freed captive and a room event's
        /// <c>JoinsHero</c> outcome. Returns null when there is no party or they are already in it.
        /// </summary>
        public Hero JoinParty(HeroSO heroSO)
        {
            if (heroSO == null || Party == null)
            {
                return null;
            }

            var hero = Party.AddHero(heroSO);
            if (hero == null)
            {
                return null;
            }

            Party.MarkOwnedDeferred(heroSO);
            _joinedThisLevel.Add(new LevelClearSummary.Line(heroSO.DisplayName, 0, heroSO.Sprite)
            {
                GridStarted = SphereGridOps.JoinsWithGridStarted(heroSO.SphereGrid),
            });

            // Give the newcomer their own magic slots, or they cannot cast anything this run - and
            // fill them from their loadout, since the run-start seeding already happened and a hero
            // who joined on floor three would otherwise be unarmed for the rest of it.
            if (MagicState != null)
            {
                MagicState.AddHero(hero);
                if (MagicCatalog.HasInstance)
                {
                    var chosen = _fileHandler.Load<MagicLoadoutSaveData>();
                    MagicState.SeedFromLoadout(
                        new List<Hero> { hero }, chosen.ChosenFor, MagicCatalog.Instance.GetMagic);
                }
            }

            Summons?.AddHero(hero, SummonCatalogSO.Resolve);
            return hero;
        }

        private void RemoveCaptiveMarker(Room room)
        {
            if (_captiveMarkers.TryGetValue(room, out var marker))
            {
                room.ReleaseSpot(marker);
                if (marker != null)
                {
                    Destroy(marker);
                }
                _captiveMarkers.Remove(room);
            }
        }

        private readonly Dictionary<Room, GameObject> _captiveMarkers = new Dictionary<Room, GameObject>();

        // Heroes freed on this floor, for the level-clear summary. Per scene, like the Party.
        private readonly List<LevelClearSummary.Line> _joinedThisLevel = new List<LevelClearSummary.Line>();

        // What the floor handed out before play began (the potion-belt refill), held in memory like
        // everything else while saves are deferred. The summary counts it as already owned.
        private readonly List<ItemSaveData> _levelStartGrants = new List<ItemSaveData>();

        private void PlaceExitMarker(Room room)
        {
            // The level's own stairs (a flooded stair in the March), else the default.
            var stairs = CurrentLevel != null && CurrentLevel.ExitMarker != null
                ? CurrentLevel.ExitMarker
                : _exitRoomMarkerSprite;
            if (stairs == null)
            {
                // Placed all the same: the marker is the only way off the floor, drawn or not.
                Debug.LogError($"DungeonManager: no exit sprite for level '{CurrentLevel?.name}'.");
            }

            var markerObj = new GameObject("ExitMarker");
            markerObj.transform.SetParent(room.transform, false);
            markerObj.transform.position = room.ClaimSpot(markerObj, -0.5f);
            room.ExitMarker = markerObj.transform;
            var sr = markerObj.AddComponent<SpriteRenderer>();
            sr.sprite = stairs;
            sr.sortingOrder = RoomMarkerSortOrder;
        }

        /// <summary>
        /// Pays out <see cref="LevelDefinitionSO.GuaranteedMaterials"/> — the one drop a floor
        /// promises. Rolled through <see cref="LootRoller"/> like any other table so the quantity
        /// range still applies; the guarantee lives in the fact that this is called unconditionally
        /// on clear, not in a special meaning for <c>LootDrop.Chance</c> (which must be 1 here, and
        /// <c>MaterialContentTests</c> says so).
        /// </summary>
        private void AwardGuaranteedMaterials()
        {
            var level = CurrentLevel;
            if (level == null || level.GuaranteedMaterials == null || level.GuaranteedMaterials.Count == 0)
            {
                return;
            }

            var awards = LootRoller.Roll(
                level.GuaranteedMaterials, RunLevelIndex, () => UnityEngine.Random.Range(0f, 1f));
            foreach (var award in awards)
            {
                if (!award.IsEmpty && !RunFear.Current.Withholds(award.Item)
                    && !InventoryManager.Instance.AlreadyKnown(award.Item))
                {
                    InventoryManager.Instance.AddItem(award, EconomySource.LevelClear);
                }
            }
        }

        /// <summary>
        /// Rolls <see cref="LevelDefinitionSO.RecipeTable"/> on a clear: each recipe on its own chance,
        /// skipped once known (<see cref="InventoryManager.AlreadyKnown"/>), so a floor teaches its
        /// recipe once and then pays its other rewards.
        /// </summary>
        private void AwardClearRecipes()
        {
            var level = CurrentLevel;
            if (level == null || level.RecipeTable == null || level.RecipeTable.Count == 0)
            {
                return;
            }

            var unknown = level.RecipeTable
                .Where(d => d != null && d.Item != null && !InventoryManager.Instance.AlreadyKnown(d.Item))
                .ToList();
            foreach (var award in LootRoller.Roll(unknown, RunLevelIndex, () => UnityEngine.Random.Range(0f, 1f)))
            {
                if (!award.IsEmpty && !RunFear.Current.Withholds(award.Item))
                {
                    InventoryManager.Instance.AddItem(award, EconomySource.LevelClear);
                }
            }
        }

        /// <summary>
        /// Resolves the run's revisit conditions into <see cref="RunFear.Current"/> before anything
        /// spawns. Set on every level build rather than once per run, so a resume, a Continue straight
        /// to the next floor and a fresh scene all read the same thing, and free play or the sandbox
        /// (no active run) can never inherit a previous run's fear.
        /// </summary>
        private void ApplyRunFear()
        {
            if (ActiveRun == null)
            {
                RunFear.Current = RunFear.None;
                return;
            }

            var runSave = _fileHandler.Load<RunSaveData>();
            var rules = RevisitRulesSO.Load();
            var fear = RevisitOps.Resolve(rules, runSave.IsRevisit, runSave.Modifiers);
            RevisitOps.ApplyScarcity(fear, rules,
                MetaProgressManager.Instance.GetBestRevisitFear(CampaignOps.RunKeyOf(ActiveRun)));
            RunFear.Current = fear;
            if (RunFear.Current.IsRevisit)
            {
                Debug.Log($"Revisit of {ActiveRun.DisplayName}: Fear level {RunFear.Current.Level}, "
                          + $"enemy health x{RunFear.Current.EnemyHealthMultiplier:0.##}, "
                          + $"damage x{RunFear.Current.EnemyDamageMultiplier:0.##}, "
                          + $"rewards x{RunFear.Current.RewardMultiplier:0.##}.");
            }
        }

        private void OnDungeonCleared()
        {
            // Read before the run advances (and, on its last level, is cleared away).
            var cleared = new LevelCleared
            {
                RunKey = CurrentRunKey,
                LevelIndex = RunLevelIndex,
                Revisit = RunFear.Current.IsRevisit
            };

            GrantRunClearHero();

            // Commit all deferred progress to persistent save files
            if (Party != null)
            {
                Party.CommitProgress();
            }

            // Read before the award banks it: the pending pool is what the floor paid out.
            var summary = new LevelClearSummary
            {
                GoldFound = MetaProgressManager.Instance.PendingRunGold,
                GoldBonus = RunFear.Current.ScaleReward(MetaProgressManager.GoldPerLevelCleared),
                // Essence is the revisit currency (docs/plans/HUB.md §3c): a first clear pays none.
                Essence = RunFear.Current.IsRevisit
                    ? RunFear.Current.ScaleReward(MetaProgressManager.EssencePerRevisitLevel)
                    : 0,
            };

            // Award persistent meta-currency for clearing the level. A revisit pays the flat clear
            // bonus and the Essence at its reward multiplier; kill-gold was already scaled per kill.
            MetaProgressManager.Instance.AwardLevelClear(summary.GoldBonus, summary.Essence);

            if (InventoryManager.HasInstance)
            {
                // Before the commit, so the promised materials ride the same write as everything
                // else the floor produced - and are forfeited by the same rule if the party wipes
                // instead of clearing.
                AwardGuaranteedMaterials();
                AwardClearRecipes();
                TutorialRewards.OnLevelCleared(ActiveRun, RunLevelIndex);
                // Diffed against disk *before* the commit: with saves deferred, disk still holds the
                // bags as the level found them.
                FillItemGains(summary);
                InventoryManager.Instance.CommitInventory();
                InventoryManager.Instance.SetDeferSaves(false);
            }

            FillRunAndXp(summary);

            // Delete dungeon save
            if (DungeonSaveManager.HasInstance)
            {
                DungeonSaveManager.Instance.DeleteCurrentSave();
            }

            // Advance run progress
            if (ActiveRun != null)
            {
                var runSave = _fileHandler.Load<RunSaveData>();
                runSave.RunKey = !string.IsNullOrEmpty(ActiveRun.Key) ? ActiveRun.Key : ActiveRun.name;
                runSave.CurrentLevelIndex = RunLevelIndex + 1;
                runSave.ActiveDungeonSeed = 0;

                // Health is a run resource: the next floor starts where this one ended, the fallen
                // included. A revive could only reach them in the fight they fell in.
                HealthCarry.Record(runSave, Party);

                // Carry equipped magic to the next level of the run - merged, like summons, so a
                // hero benched for this floor keeps their slots. The opening floor replaces.
                if (MagicState != null)
                {
                    runSave.EquippedMagic = EquippedMagicState.RefillsOnLevelStart(RunLevelIndex)
                        ? MagicState.GetSaveData()
                        : EquippedMagicState.MergeSaveData(runSave.EquippedMagic, MagicState.GetSaveData());
                }
                if (Summons != null)
                {
                    // Merged, so a hero benched for this floor keeps what they had spent. The run's
                    // opening floor replaces instead: anything older in Run.json is a previous run's.
                    runSave.SummonCharges = EquippedMagicState.RefillsOnLevelStart(RunLevelIndex)
                        ? Summons.GetSaveData()
                        : SummonState.MergeSaveData(runSave.SummonCharges, Summons.GetSaveData());
                }
                if (UltraGauges != null)
                {
                    // Merged like summons, so a benched hero keeps the gauge they built.
                    runSave.UltraGauges = EquippedMagicState.RefillsOnLevelStart(RunLevelIndex)
                        ? UltraGauges.GetSaveData()
                        : UltraGaugeState.MergeSaveData(runSave.UltraGauges, UltraGauges.GetSaveData());
                }

                _fileHandler.Save(runSave);
                Debug.Log($"Run advanced to level {runSave.CurrentLevelIndex}/{ActiveRun.Levels.Count}, RunKey={runSave.RunKey}");

                if (runSave.CurrentLevelIndex >= ActiveRun.Levels.Count)
                {
                    // Run complete — record it permanently (gates non-repeatable runs like the
                    // tutorial out of the New Run button), then clear the run save.
                    MetaProgressManager.Instance.MarkRunCompleted(runSave.RunKey);
                    if (runSave.IsRevisit)
                    {
                        MetaProgressManager.Instance.RecordRevisitFear(runSave.RunKey, RunFear.Current.Level);
                    }
                    _fileHandler.Delete(runSave);
                    ActiveRun = null;
                    cleared.RunCompleted = true;
                    Assets.Scripts.Hub.HubManager.MarkRunCompleted(runSave.RunKey,
                        runSave.IsRevisit ? RunFear.Current.Level : -1, RunFear.Current.RewardMultiplier);
                }
            }

            GameEvents.Publish(cleared);

            // Everything is banked by now, so the summary is a statement, not a choice: quitting the
            // game while it is up loses nothing. Mid-run the only way on is the next level - the town
            // is reached only at the end of a run (owner, 2026-10-30) - and at the end it is the hub,
            // never the title screen: the loop is hub -> dungeon -> hub.
            var next = NextLevelAction(summary);
            System.Action toTown = () => SceneManager.LoadScene("HubScene");
            var ui = GetRoomActionUI();
            if (ui != null)
            {
                ui.ShowLevelCleared(summary, next == null ? toTown : null, next);
            }
            else
            {
                (next ?? toTown).Invoke();
            }
        }

        /// <summary>
        /// The run's <see cref="RunDefinitionSO.JoinsOnClear"/> hero, on its final level only. Called
        /// before <c>Party.CommitProgress</c> so ownership rides the same write as the floor's XP -
        /// the level is already won, so nothing can forfeit it. They do not join the live party: there
        /// is nothing left to fight. <c>MarkOwnedDeferred</c> fields them for the next run if the
        /// party has room, and the level-clear window names them.
        /// </summary>
        private void GrantRunClearHero()
        {
            if (Party == null || ActiveRun == null || ActiveRun.JoinsOnClear == null
                || RunLevelIndex + 1 < ActiveRun.Levels.Count)
            {
                return;
            }

            var joiner = ActiveRun.JoinsOnClear;
            if (Party.IsOwned(joiner))
            {
                return;
            }

            Party.MarkOwnedDeferred(joiner);
            // Nobody has met this hero yet, so the window introduces them (playtest 4 finding 22).
            _joinedThisLevel.Add(new LevelClearSummary.Line(joiner.DisplayName, 0, joiner.Sprite)
            {
                Blurb = joiner.Blurb,
                GridStarted = SphereGridOps.JoinsWithGridStarted(joiner.SphereGrid),
            });
            Debug.Log($"{joiner.DisplayName} joins for clearing {ActiveRun.DisplayName}.");
        }

        /// <summary>
        /// The summary's <b>Continue</b>: straight down to the run's next level. Mid-run it is the only
        /// way on - the town is reached only at a run's end (owner, 2026-10-30), which is why the
        /// tutorial's town steps each follow a whole run (docs/TUTORIAL.md). Null on the run's last
        /// level, where Back to Town takes its place.
        ///
        /// <para>Everything the hub would have done is already on disk: the run save was advanced
        /// above and carries the equipped magic, summons and Ultra gauges, so this hands the next level
        /// over exactly as <c>HubManager.OnEnterDungeon</c> does.</para>
        /// </summary>
        private System.Action NextLevelAction(LevelClearSummary summary)
        {
            if (summary.RunCompleted || ActiveRun == null)
            {
                return null;
            }

            int next = RunLevelIndex + 1;
            if (next >= ActiveRun.Levels.Count || ActiveRun.Levels[next].LevelTemplate == null)
            {
                return null;
            }

            var run = ActiveRun;
            return () =>
            {
                RunLevelIndex = next;
                LevelToLoad = run.Levels[next].LevelTemplate;
                SeedToLoad = null;
                SceneManager.LoadScene("MainGameScene");
            };
        }

        /// <summary>
        /// The run/level naming and per-hero XP half of the summary. Called before the run save is
        /// advanced, so <see cref="RunLevelIndex"/> is still the level just cleared.
        /// </summary>
        private void FillRunAndXp(LevelClearSummary summary)
        {
            if (ActiveRun != null && RunLevelIndex >= 0 && RunLevelIndex < ActiveRun.Levels.Count)
            {
                summary.RunName = !string.IsNullOrEmpty(ActiveRun.DisplayName) ? ActiveRun.DisplayName : ActiveRun.name;
                summary.LevelName = ActiveRun.Levels[RunLevelIndex].LevelName;
                summary.LevelNumber = RunLevelIndex + 1;
                summary.LevelCount = ActiveRun.Levels.Count;
                summary.RunCompleted = RunLevelIndex + 1 >= ActiveRun.Levels.Count;
                summary.NextLevelName = summary.RunCompleted ? null : ActiveRun.Levels[RunLevelIndex + 1].LevelName;
            }

            if (Party != null)
            {
                foreach (var hero in Party.Heroes)
                {
                    if (hero != null && Party.XpEarnedThisLevel.TryGetValue(hero, out int xp) && xp > 0)
                    {
                        summary.Xp.Add(new LevelClearSummary.Line(hero.DisplayName, xp, hero.Icon));
                    }
                }
            }

            summary.Joined.AddRange(_joinedThisLevel);
        }

        /// <summary>What the floor added to the bags, split into materials and everything else.</summary>
        private void FillItemGains(LevelClearSummary summary)
        {
            var inventory = InventoryManager.Instance;
            var before = new List<ItemSaveData>(inventory.GetCommittedItems());
            before.AddRange(_levelStartGrants);
            var gains = LevelClearSummary.ItemGains(before, inventory.GetItems(), inventory.GetDungeonConsumption());
            foreach (var gain in gains)
            {
                var item = inventory.GetItemSO(gain.Key);
                if (item == null)
                {
                    continue;
                }
                var line = new LevelClearSummary.Line(item.DisplayName, gain.Value, item.Icon, item);
                if (item.Category == ItemCategory.Material)
                {
                    summary.Materials.Add(line);
                }
                else
                {
                    summary.Items.Add(line);
                }
            }
        }

        public void HandlePartyDeath()
        {
            var forfeited = new LevelForfeited
            {
                RunKey = CurrentRunKey, LevelIndex = RunLevelIndex, Reason = ForfeitReason.PartyDied
            };

            // Award consolation meta-currency for run progress before wiping saves.
            // Meta-progress persists immediately, so this survives the death wipe.
            if (ActiveRun != null)
            {
                MetaProgressManager.Instance.AwardRunProgressOnDeath(RunLevelIndex);
            }

            MetaProgressManager.Instance.RecordPartyDeath();
            EndRunDiscardingFloor(forfeited);
        }

        /// <summary>
        /// Gives up the run from the pause menu (owner, playtest 2026-11-28). It ends exactly as a
        /// wipe does - the floor in progress loses its XP, kill-gold and loot, and the run is over -
        /// but pays <b>no</b> consolation Essence and counts as no death: giving up must never be worth
        /// more than fighting on. Floors already cleared keep what they paid, as with a wipe, since
        /// each one banked its rewards when it was cleared. The caller loads the town.
        /// </summary>
        public void HandleSurrender()
        {
            EndRunDiscardingFloor(new LevelForfeited
            {
                RunKey = CurrentRunKey, LevelIndex = RunLevelIndex, Reason = ForfeitReason.Surrendered
            });
        }

        /// <summary>The half of a wipe a surrender shares: the floor's gains are dropped and the run ends.</summary>
        private void EndRunDiscardingFloor(LevelForfeited forfeited)
        {
            // Forfeit this level's un-banked kill-gold.
            MetaProgressManager.Instance.DiscardPendingGold();

            // Delete dungeon save — all in-memory XP/items are discarded with the scene
            if (DungeonSaveManager.HasInstance)
            {
                DungeonSaveManager.Instance.DeleteCurrentSave();
            }

            // Delete run save — run is over
            if (ActiveRun != null)
            {
                var runSave = new RunSaveData();
                _fileHandler.Delete(runSave);
                ActiveRun = null;
            }

            // Reload inventory from disk to discard in-memory changes
            if (InventoryManager.HasInstance)
            {
                InventoryManager.Instance.Load();
                InventoryManager.Instance.SetDeferSaves(false);
            }

            GameEvents.Publish(forfeited);
        }

        /// <summary>
        /// Leaves a run in progress from the pause menu, for the title screen (never the town: it is
        /// reached only at a run's end, owner 2026-10-30). The run is left standing, and the title's
        /// Continue sends the party straight back down to it (<c>HubManager.Start</c>) - but <b>the
        /// floor is not</b>: it is written with
        /// <see cref="DungeonSaveData.RestartAtEntrance"/>, so on the way back in the enemies stand
        /// up again and the party starts at the door.
        ///
        /// <para><b>What does not reset is the party.</b> Health, ability charges, level afflictions
        /// and the potions this floor has already drunk are all captured and restored, so a hero who
        /// went down is still down and a party at a sliver of health walks back in at a sliver of
        /// health. That asymmetry is the whole design: leaving costs you the floor, and it can never
        /// buy back a death, a heal, a cure or a refill.</para>
        ///
        /// <para><b>Nor does anything the floor already paid out.</b> A looted cache stays looted, a
        /// spent refuge stays spent and a resolved room event stays resolved
        /// (<c>RestoreSavedState</c>). Without that the restart would put the refuge back and
        /// "heal, quit, heal again" would be an unbounded healing loop - the very thing carrying
        /// health across the quit exists to close.</para>
        ///
        /// <para><b>It is still not a cheaper death.</b> Dying deletes the run save and ends the run;
        /// this does not. What stops it being the obvious move in a fight you are losing is that it
        /// buys nothing: the same enemies are waiting, in the same places, and you meet them exactly
        /// as hurt as you left - having thrown away the floor's un-banked XP, kill-gold and loot to
        /// do it.</para>
        /// </summary>
        public void HandleQuitToTitle()
        {
            // Order matters: the save reads the inventory's per-level consumption, so it has to be
            // written before the in-memory inventory is thrown away.
            if (DungeonSaveManager.HasInstance && Party != null && Party.CurrentRoom != null)
            {
                DungeonSaveManager.Instance.SaveForRestart(Party.CurrentRoom);
            }

            // Un-banked kill-gold is a plain field on a DontDestroyOnLoad singleton, so without this
            // it would ride into the hub and get banked by the *next* run's first level clear.
            if (MetaProgressManager.HasInstance)
            {
                MetaProgressManager.Instance.DiscardPendingGold();
            }

            // Reload from disk to discard this level's un-committed loot, as HandlePartyDeath does.
            if (InventoryManager.HasInstance)
            {
                InventoryManager.Instance.Load();
                InventoryManager.Instance.SetDeferSaves(false);
            }

            GameEvents.Publish(new LevelForfeited
            {
                RunKey = CurrentRunKey, LevelIndex = RunLevelIndex, Reason = ForfeitReason.LeftTheDungeon
            });
        }

        public void LoadSavedDungeon(int seed)
        {
            var saveData = DungeonSaveManager.Instance.Load(seed);
            if (saveData.Seed != 0)
            {
                SpawnDungeon(saveData);
            }
        }
    }
}
