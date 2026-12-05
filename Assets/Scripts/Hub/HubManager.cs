using System.Collections.Generic;
using Assets.Scripts.Audio;
using Assets.Scripts.Cards.UI;
using Assets.Scripts.Dungeon;
using Assets.Scripts.Enemies.UI;
using Assets.Scripts.Heroes;
using Assets.Scripts.Heroes.UI;
using Assets.Scripts.Hub.UI;
using Assets.Scripts.IO;
using Assets.Scripts.Items;
using Assets.Scripts.Items.UI;
using Assets.Scripts.Progression;
using Assets.Scripts.Tutorial;
using ImmoralityGaming.Menu;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Assets.Scripts.Events;
using ImmoralityGaming.Localization;

namespace Assets.Scripts.Hub
{
    /// <summary>
    /// The hub scene (UI Toolkit). Drives one UIDocument holding the town plus every service that
    /// hangs off it — run progress, run complete, merchant, campfire/party, forge, bestiary,
    /// inventory, sphere grid and the campaign map. Each panel is a plain view-controller operating
    /// on its own subtree; this class is wiring, view toggling and the run hand-off.
    ///
    /// <para><b>The town replaced a column of ten buttons.</b> Home used to be a
    /// <c>cd-window--tall</c> list with ~85 units of headroom left — one more button — which is what
    /// <c>docs/plans/HUB.md</c> §7 was written to fix. Services are lots on a painted town now, and
    /// the hub can grow without a layout budget.</para>
    ///
    /// <para><b>This scene is where the game lives.</b> MenuScene is a title screen that opens a save
    /// file; from the moment it does, the loop is hub → dungeon → hub. Both ways out of a dungeon —
    /// <c>DungeonManager.OnDungeonCleared</c> and the death screen — load HubScene, never MenuScene.</para>
    ///
    /// <para>Party select is reachable from two places on purpose: from the campfire like any other
    /// service, and from the run-progress screen next to "Enter Dungeon", which is the moment the
    /// choice actually matters. Closing it returns to whichever of the two opened it.</para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class HubManager : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("Fallback run for a scene with no Campaign asset in Resources. With a campaign the " +
                 "run is resolved from the graph by the key in Run.json, so this is not the run that plays.")]
        private RunDefinitionSO _runDefinition;
        [SerializeField] private PartyRosterSO _partyRoster;
        [SerializeField] private UIDocument _document;

        private VisualElement _hubView;
        private VisualElement _hubScrim;
        private VisualElement _campaignView;
        private VisualElement _backdrop;
        private BackdropAmbienceView _backdropFx;
        private VisualElement _progressView;
        private VisualElement _completeView;
        private VisualElement _merchantView;
        private VisualElement _partyView;
        private VisualElement _gridView;
        private VisualElement _forgeView;
        private VisualElement _bestiaryView;
        private VisualElement _tavernView;
        private VisualElement _inventoryView;
        private VisualElement _lotView;

        private Button _roadButton;
        private Button _menuButton;
        private Button _lotActionButton;
        private Button _lotEnterButton;
        private Button _lotCloseButton;
        private Button _progressPartyButton;
        private Button _backButton;
        private Button _enterButton;
        private Button _returnButton;

        private Label _goldLabel;
        private Label _essenceLabel;
        private Label _hubFeedback;
        private Label _lotName;
        private Label _lotBlurb;
        private Label _lotStatus;
        private Label _lotGrant;
        private Label _lotFeedback;
        private Label _lotReason;
        private VisualElement _lotArt;
        private VisualElement _lotCosts;
        private Label _lotCostsTitle;
        private Label _lotGrantTitle;
        private Label _levelIndicator;
        private Label _levelName;
        private Label _progressParty;
        private Label _levelCount;
        private VisualElement _levelPips;
        private VisualElement _progressPartyTiles;

        private VisualElement _root;
        private KeyboardNavigator _nav;
        private bool _armCursor;

        private HubSO _hub;
        private HubView _town;

        private CampaignSO _campaign;
        private CampaignMapUI _campaignMap;
        private MerchantUI _merchant;
        private PartySelectUI _partySelect;
        // The potion belt on the level-entry screen (packed on the way in since 2026-11-27, owner).
        private PotionBeltPanel _belt;
        private SphereGridUI _sphereGrid;
        private MagicForgeUI _forge;
        private BestiaryUI _bestiary;
        private TavernUI _tavern;
        private InventoryHubUI _inventory;

        private FileHandler _fileHandler;
        private RunSaveData _runSaveData;

        /// <summary>
        /// Set by <c>DungeonManager</c> on the way out of a finished run, read once here to decide
        /// whether the victory screen is owed. A static because it has to survive the scene load and
        /// there is nothing else crossing that boundary but <c>DungeonManager</c>'s own statics.
        /// </summary>
        private static bool _justCompletedRun;

        /// <summary>Which run it was, so the run-complete screen can name it and what it opened.</summary>
        private static string _completedRunKey;

        /// <summary>
        /// Set by the title screen when its button said <b>New Game</b>. Read once here: a new game
        /// starts the tutorial and goes straight into its first floor. A static for the same reason
        /// <see cref="_justCompletedRun"/> is — MenuScene reads no save, so it cannot start anything
        /// itself, only say what the player asked for.
        /// </summary>
        private static bool _newGameRequested;

        // The guided first hour (docs/TUTORIAL.md). The step is recomputed from the save on every
        // state change (RefreshTutorial) and cached here, so the per-frame banner read never touches
        // Party.json.
        private TutorialSO _tutorial;
        private TutorialStep _tutorialStep;
        private VisualElement _tutorialBanner;
        private Label _tutorialText;

        // Until when the banner says "Not yet" in front of its line: the tutorial just refused a key or
        // a click, and says so instead of ignoring it (playtest 4 finding 40).
        private float _tutorialNudgeUntil;

        // The story map's one challenge warning, for the visit it is shown on; empty otherwise.
        private string _challengeWarning = string.Empty;

        // The first-time hints the hub says (docs/TUTORIAL.md, "First-time hints"), for the visit they
        // are shown on: the story map's revisit line, and the town's full-party line (checked once a visit).
        private string _revisitHint = string.Empty;
        private string _townHint = string.Empty;
        private bool _townHintChecked;

        // Which view the party screen was opened from, so Back goes where the player came from.
        private bool _partyOpenedFromProgress;
        private bool _merchantOpenedFromProgress;
        private Button _progressMerchantButton;

        // The lot whose panel is open, so Build/Upgrade knows what it is acting on.
        private BuildingSO _selectedLot;

        public static void MarkRunCompleted(string runKey)
        {
            MarkRunCompleted(runKey, -1, 1f);
        }

        /// <summary>
        /// <see cref="MarkRunCompleted(string)"/> for a run that may have been a revisit:
        /// <paramref name="revisitFear"/> is its fear, or -1 for a first clear. The screen names the
        /// fear and the bonus instead of re-listing roads the first clear already opened (revisit
        /// playtest finding 1).
        /// </summary>
        public static void MarkRunCompleted(string runKey, int revisitFear, float rewardMultiplier)
        {
            _justCompletedRun = true;
            _completedRunKey = runKey;
            _completedRevisitFear = revisitFear;
            _completedRewardMultiplier = rewardMultiplier;
        }

        private static int _completedRevisitFear = -1;
        private static float _completedRewardMultiplier = 1f;

        /// <summary>The title screen's New Game: start the tutorial on arrival.</summary>
        /// <summary>Every hero in the game, for the bot's visits to town (docs/BOT.md).</summary>
        public PartyRosterSO Roster => _partyRoster;

        public static void RequestNewGame()
        {
            _newGameRequested = true;
        }

        // The purse follows every gold or Essence change, so it stays right while a screen that spends
        // or pays (the tavern, the merchant, the forge) is open over the town.
        private void OnEnable()
        {
            GameEvents.Subscribe<CurrencyChanged>(OnCurrencyChanged);
        }

        private void OnDisable()
        {
            GameEvents.Unsubscribe<CurrencyChanged>(OnCurrencyChanged);
        }

        private void OnCurrencyChanged(CurrencyChanged change)
        {
            if (_goldLabel == null || _essenceLabel == null || !MetaProgressManager.HasInstance)
            {
                return;
            }
            RefreshCurrencyHeader();
        }

        private void Start()
        {
            _fileHandler = new FileHandler();
            _runSaveData = _fileHandler.Load<RunSaveData>();

            // Both Resources-loaded like the item catalog, so the hub resolves the run graph and the
            // town without scene wiring - and without AssetDatabase, which does not exist in a build.
            _campaign = UnityEngine.Resources.Load<CampaignSO>(CampaignSO.ResourcePath);
            _hub = UnityEngine.Resources.Load<HubSO>(HubSO.ResourcePath);
            _tutorial = UnityEngine.Resources.Load<TutorialSO>(TutorialSO.ResourcePath);

            // A save from before a chapter was split into runs cleared only its last part's key.
            foreach (var key in CampaignOps.ImpliedCompletions(_campaign, MetaProgressManager.Instance.GetCompletedRunKeys()))
            {
                MetaProgressManager.Instance.MarkRunCompleted(key);
            }

            // The town is reached only at a run's end (owner, 2026-10-30). A run still underway here
            // was left from the pause menu (Quit to Title) or by closing the game, and the title's
            // Continue goes straight back down to it - never into town mid-run.
            if (!_newGameRequested && CampaignOps.LocksParty(_runSaveData) && ActiveRunDefinition() != null)
            {
                OnEnterDungeon();
                return;
            }

            // Back in town every hero is whole again: wounds and the fallen last only for the floors
            // of a run (HealthCarry).
            if (_runSaveData != null && _runSaveData.HeroHealth != null && _runSaveData.HeroHealth.Count > 0)
            {
                _runSaveData.HeroHealth.Clear();
                _fileHandler.Save(_runSaveData);
            }

            // A spell a hero starts with is never "bought", so nothing else would ever record it as
            // discovered and the Forge would refuse to upgrade the one spell everyone owns.
            HeroRoster.MarkDefaultUnlocksDiscovered(_partyRoster);

            if (_document == null)
            {
                _document = GetComponent<UIDocument>();
            }
            var root = _document.rootVisualElement;
            // UXML texts are keys (#ui...); turn them into words before any screen reads the tree.
            global::ImmoralityGaming.Localization.Loc.Localize(root);
            _root = root;

            _hubView = root.Q<VisualElement>("hub-view");
            _hubScrim = root.Q<VisualElement>("hub-scrim");
            _campaignView = root.Q<VisualElement>("campaign-view");
            _backdrop = root.Q<VisualElement>("bg");
            // The backdrops' torches and lanterns (BackdropAmbienceSO); RefreshBackdrop picks which.
            _backdropFx = BackdropAmbienceView.AttachTo(_backdrop);
            _progressView = root.Q<VisualElement>("progress-view");
            _completeView = root.Q<VisualElement>("complete-view");
            _merchantView = root.Q<VisualElement>("merchant-view");
            _partyView = root.Q<VisualElement>("party-view");
            _gridView = root.Q<VisualElement>("grid-view");
            _forgeView = root.Q<VisualElement>("forge-view");
            _bestiaryView = root.Q<VisualElement>("bestiary-view");
            _tavernView = root.Q<VisualElement>("tavern-view");
            _inventoryView = root.Q<VisualElement>("inventory-view");
            _lotView = root.Q<VisualElement>("lot-view");

            _roadButton = root.Q<Button>("road-btn");
            _menuButton = root.Q<Button>("hub-menu-btn");
            // The Controls screen (playtest 4 finding 58): F1 on any hub screen, or the town bar's button.
            // It takes the keyboard itself while open, so no screen here needs a branch for it.
            Assets.Scripts.Tutorial.ControlsPanel.Attach(root, openWithF1: true)?.AddOpener(root.Q<Button>("hub-controls-btn"));
            _progressPartyButton = root.Q<Button>("progress-party-btn");
            _progressMerchantButton = root.Q<Button>("progress-belt-merchant");
            _backButton = root.Q<Button>("back-btn");
            _enterButton = root.Q<Button>("enter-btn");
            _returnButton = root.Q<Button>("return-btn");
            _lotActionButton = root.Q<Button>("lot-action");
            _lotEnterButton = root.Q<Button>("lot-enter");
            _lotCloseButton = root.Q<Button>("lot-close");

            _goldLabel = root.Q<Label>("hub-gold");
            _essenceLabel = root.Q<Label>("hub-essence");
            _hubFeedback = root.Q<Label>("hub-feedback");
            _levelIndicator = root.Q<Label>("level-indicator");
            _levelName = root.Q<Label>("level-name");
            _progressParty = root.Q<Label>("progress-party");
            _levelCount = root.Q<Label>("level-count");
            _levelPips = root.Q<VisualElement>("level-pips");
            _progressPartyTiles = root.Q<VisualElement>("progress-party-tiles");
            _lotName = root.Q<Label>("lot-name");
            _lotBlurb = root.Q<Label>("lot-blurb");
            _lotStatus = root.Q<Label>("lot-status");
            _lotGrant = root.Q<Label>("lot-grant");
            _lotFeedback = root.Q<Label>("lot-feedback");
            _lotReason = root.Q<Label>("lot-reason");
            _lotArt = root.Q<VisualElement>("lot-art");
            _lotCosts = root.Q<VisualElement>("lot-costs");
            _lotCostsTitle = root.Q<Label>("lot-costs-title");
            _lotGrantTitle = root.Q<Label>("lot-grant-title");
            _tutorialBanner = root.Q<VisualElement>("tutorial-banner");
            _tutorialText = root.Q<Label>("tutorial-text");

            _roadButton.clicked += OnTakeTheRoad;
            _menuButton.clicked += OnLeaveToMainMenu;
            _enterButton.clicked += OnEnterDungeon;
            _backButton.clicked += OnBack;
            _returnButton.clicked += OnRunCompleteReturn;
            _progressPartyButton.clicked += OnChangePartyFromProgress;
            if (_progressMerchantButton != null)
            {
                _progressMerchantButton.clicked += OnMerchantFromProgress;
            }
            _lotActionButton.clicked += OnLotAction;
            _lotEnterButton.clicked += OnLotEnter;
            _lotCloseButton.clicked += ShowTown;
            // A click on the dimmed town around a window closes it, like its Back (playtest 4 finding 4).
            _hubScrim?.RegisterCallback<ClickEvent>(OnScrimClicked);

            BuildTown();

            _campaignMap = _campaignView != null && _campaign != null
                ? new CampaignMapUI(_campaignView, _campaign, _partyRoster)
                : null;
            _merchant = new MerchantUI(_merchantView, _partyRoster);
            _partySelect = new PartySelectUI(_partyView, _partyRoster);
            _belt = new PotionBeltPanel(_progressView, "progress");
            _sphereGrid = new SphereGridUI(_gridView, _partyRoster);
            _forge = new MagicForgeUI(_forgeView);
            _bestiary = new BestiaryUI(_bestiaryView, _partyRoster);
            _tavern = new TavernUI(_tavernView, _partyRoster);
            _inventory = new InventoryHubUI(_inventoryView, _partyRoster);

            if (_campaignMap != null)
            {
                _campaignMap.OnClosed += ShowTown;
                _campaignMap.OnRunChosen += OnRunChosen;
            }
            _merchant.OnClosed += OnMerchantClosed;
            _merchant.CanClose = () => AllowsOrNudges(_tutorialStep != TutorialStep.UpgradeBelt);
            _merchant.BeltBought += OnBeltBought;
            _partySelect.OnClosed += OnPartyClosed;
            _belt.Changed += RefreshTutorial;
            _sphereGrid.OnClosed += OnGridClosed;
            _sphereGrid.NodeActivated += OnGridNodeActivated;
            _sphereGrid.SelectionChanged += RefreshTutorial;
            _sphereGrid.GuideRefused += NudgeTutorial;
            _forge.OnClosed += ShowTown;
            // Equip on a piece just crafted: straight to the Storehouse with it ready to put on.
            _forge.EquipRequested += OnForgeEquip;
            _bestiary.OnClosed += ShowTown;
            _tavern.OnClosed += ShowTown;
            _inventory.OnClosed += ShowTown;
            _inventory.CanClose = () => AllowsOrNudges(TutorialOps.AllowsLeaving(_tutorialStep));
            _inventory.Equipped += RefreshTutorial;

            SetUpKeyboardNavigation();

            // The hub's own bed. Requesting the track already playing is a no-op, so arriving from
            // MenuScene does not restart it - the walk from the title screen into town is seamless.
            MusicPlayer.Play(MusicTrack.Hub);

            // The tutorial's pointers pulse by toggling one class on the root; the USS transitions
            // do the easing. One scheduler for every screen, and it costs nothing when nothing is
            // pointed at.
            _root.schedule.Execute(() => _root.ToggleInClassList(TutorialPulseClass)).Every(600);

            // A New Game is taken by the hand from the first second: straight into the opening floor,
            // with no town to wonder about first.
            if (_newGameRequested)
            {
                _newGameRequested = false;
                if (TryBeginTutorial())
                {
                    return;
                }
            }

            // Run complete only when we arrived from clearing the final level.
            if (DungeonManager.ActiveRun == null && string.IsNullOrEmpty(_runSaveData.RunKey) && _justCompletedRun)
            {
                ShowRunCompletePanel();
            }
            else
            {
                ShowTown();
            }
        }

        // ============================================================
        //  THE TOWN
        // ============================================================

        /// <summary>
        /// Builds the town once. The lots come from <see cref="HubPresenter.BuildViewModel"/> already
        /// in paint order — UI Toolkit has no z-index, so the order they are added *is* the order they
        /// are drawn, and nothing may re-sort them afterwards.
        /// </summary>
        private void BuildTown()
        {
            var host = _root.Q<VisualElement>("hub-town");
            if (host == null)
            {
                Debug.LogError("Hub.uxml has no hub-town host; the town cannot be drawn.");
                return;
            }

            _town = new HubView();
            _town.LotClicked += OnLotClicked;
            // Inserted at 0 so the road, authored in the UXML, keeps painting over the town.
            host.Insert(0, _town);

            if (_hub == null)
            {
                Debug.LogError($"No hub at Assets/Resources/{HubSO.ResourcePath}.asset; the town is empty.");
                return;
            }

            // The backdrop's life first: it also hands the view the glow every lot's light paints with.
            _town.SetBackdropAmbience(_hub.GlowSprite, _hub.BackdropLights, _hub.TwinklingStars, _hub.StarField);
            var lots = new List<HubView.LotInfo>();
            HubPresenter.BuildViewModel(_hub, Progress(), lots);
            _town.SetTown(_hub.ReferenceSize, _hub.Backdrop, lots, _hub.BackdropSafeArea);
            RefreshTown();
        }

        /// <summary>
        /// The save as the hub rules see it. Read fresh every time rather than cached, because a
        /// build, an upgrade and a cleared run all change it and a stale copy would render a town
        /// that disagrees with the save.
        /// </summary>
        private static HubProgress Progress()
        {
            return HubState.Progress();
        }

        /// <summary>Repaints each lot's state. Cheap, and run on every return to the town so a
        /// building placed on another screen shows up without a scene reload.</summary>
        private void RefreshTown()
        {
            if (_town == null || _hub == null)
            {
                return;
            }

            var progress = Progress();
            foreach (var building in BuildingOps.InDrawOrder(_hub))
            {
                var state = BuildingOps.StateOf(building, progress);
                _town.SetLotState(building.SaveKey, HubPresenter.StateClass(state));
                _town.SetLotBadge(building.SaveKey, BadgeWithNews(building, progress));
            }
        }

        /// <summary>
        /// The presenter's badge, except that a built lot with something waiting inside shows the
        /// gold "new" pip instead (2026-09-30): the town looked identical whether or not the Hall had XP
        /// to spend or the Bestiary a new entry. Information, not hand-holding - it says there is
        /// something to do, not what to do. It beats the hammer: an upgrade can wait a visit.
        /// </summary>
        private LotBadge BadgeWithNews(BuildingSO building, HubProgress progress)
        {
            int gold = MetaProgressManager.HasInstance ? MetaProgressManager.Instance.Gold : 0;
            var lotState = BuildingOps.StateOf(building, progress);
            bool canPayMaterials = lotState == BuildingState.Available ? CanPayFor(building, progress)
                : lotState != BuildingState.Built || InventoryManager.Instance.CanAfford(BuildingOps.UpgradeMaterials(building, progress));
            var badge = HubPresenter.BadgeFor(building, progress, gold, canPayMaterials);
            if (BuildingOps.StateOf(building, progress) == BuildingState.Built && HasNews(building.Service))
            {
                return LotBadge.New;
            }
            return badge;
        }

        private bool HasNews(HubService service)
        {
            switch (service)
            {
                case HubService.SphereGrid:
                    return AnyGridNodeAffordable();
                case HubService.Forge:
                    return AnyForgeUpgradeAffordable() || ForgeHasNewRecipes();
                case HubService.Bestiary:
                    return BestiaryHasNewEntries();
                case HubService.Tavern:
                    return TavernHasNews();
                default:
                    return false;
            }
        }

        /// <summary>Some owned hero can buy some node on their grid right now.</summary>
        private bool AnyGridNodeAffordable()
        {
            if (_partyRoster == null)
            {
                return false;
            }
            foreach (var hero in HeroRoster.GetOwnedHeroes(_partyRoster))
            {
                if (hero == null || hero.SphereGrid == null || hero.SphereGrid.Nodes == null)
                {
                    continue;
                }
                // No XP is not "nothing to buy": an Essence node costs no XP.
                var save = HeroRoster.GetHeroSave(hero);
                if (save == null)
                {
                    continue;
                }
                var activated = save.ActivatedNodes ?? new List<string>();
                foreach (var node in hero.SphereGrid.Nodes)
                {
                    if (node != null && SphereGridOps.CanActivate(hero.SphereGrid, activated, save.CurrentXp, node.Key)
                        && HeroRoster.CanPayNonXpCost(node))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>A discovered combo whose next upgrade the purse covers.</summary>
        private static bool AnyForgeUpgradeAffordable()
        {
            if (!MetaProgressManager.HasInstance)
            {
                return false;
            }
            var meta = MetaProgressManager.Instance;
            if (Cards.MagicComboCatalog.HasInstance)
            {
                foreach (var combo in Cards.MagicComboCatalog.Instance.AllCombos)
                {
                    if (combo != null && meta.IsComboDiscovered(combo.Key) && meta.CanUpgradeCombo(combo.Key))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>More enemies met than the bestiary had recorded when it was last opened.</summary>
        /// <summary>Recipes found since the Forge was last opened (the ones it teaches count on a first visit).</summary>
        private static bool ForgeHasNewRecipes()
        {
            if (!MetaProgressManager.HasInstance)
            {
                return false;
            }
            return Cards.UI.MagicForgeUI.KnownRecipeCount() > MetaProgressManager.Instance.RecipesViewedCount;
        }

        private static bool BestiaryHasNewEntries()
        {
            var catalog = Enemies.EnemyCatalogSO.Load();
            if (catalog == null || catalog.Enemies == null || !MetaProgressManager.HasInstance)
            {
                return false;
            }
            var meta = MetaProgressManager.Instance;
            int seen = Enemies.BestiaryPresenter.SeenCount(catalog.Enemies, meta.GetBestiary());
            return seen > meta.BestiaryViewedCount;
        }

        /// <summary>
        /// A lot was clicked.
        ///
        /// <para>A lot with nothing to decide — built, and at its ceiling — opens its service
        /// immediately. Anything else stops at the lot panel first, because there is a choice to
        /// make: build it, or pay to raise it. Making the player pass through a panel on every
        /// merchant visit would be a tax on the common case, so the panel only appears when it has
        /// something to say.</para>
        /// </summary>
        private void OnLotClicked(string buildingKey)
        {
            var building = _hub != null ? _hub.Find(buildingKey) : null;
            if (building == null)
            {
                return;
            }

            SetFeedback(string.Empty);
            if (!TutorialOps.AllowsLot(_tutorialStep, building.SaveKey, GuidedLot()))
            {
                return;
            }
            if (HubPresenter.NeedsPanel(building, Progress()))
            {
                ShowLotPanel(building);
                return;
            }
            OpenService(building.Service);
        }

        // ============================================================
        //  BUILDING AND UPGRADING
        // ============================================================

        /// <summary>The lot's own screen: what it is, what state it is in, and what can be done
        /// about that.</summary>
        private void ShowLotPanel(BuildingSO building)
        {
            _selectedLot = building;
            CoverTown();
            SetShown(_lotView, true);
            SetLotFeedback(string.Empty);
            RefreshLotPanel();
            ResetKeyboardNavigation();
        }

        private void RefreshLotPanel()
        {
            if (_selectedLot == null)
            {
                return;
            }

            var progress = Progress();
            var state = BuildingOps.StateOf(_selectedLot, progress);
            bool built = state == BuildingState.Built;
            _lotName.text = _selectedLot.Label;
            _lotBlurb.text = _selectedLot.Blurb ?? string.Empty;
            _lotStatus.text = LotStateLine(_selectedLot, progress);
            RefreshLotArt(state, progress);

            // What it costs, as have / need rows - the button no longer repeats it.
            bool canPlace = BuildingOps.CanPlace(_selectedLot, progress);
            bool canUpgrade = BuildingOps.CanUpgrade(_selectedLot, progress);
            string shortfall = BuildLotCosts(canPlace, canUpgrade, progress);

            // The promise beside the price, labelled rather than told apart by colour alone.
            string grant = BuildingOps.GrantForNext(_selectedLot, progress);
            bool hasGrant = !string.IsNullOrWhiteSpace(grant) && (canPlace || canUpgrade);
            SetShown(_lotGrantTitle, hasGrant);
            SetShown(_lotGrant, hasGrant);
            if (_lotGrantTitle != null)
            {
                _lotGrantTitle.text = canPlace ? Loc.Get("hub.lot.grant.once-built") : Loc.Format("hub.lot.grant.level", ("level", BuildingOps.NextLevel(_selectedLot, progress)));
            }
            _lotGrant.text = hasGrant ? grant : string.Empty;

            string action = HubPresenter.ActionLabel(_selectedLot, progress);
            bool canPay = CanPayFor(_selectedLot, progress);
            SetShown(_lotActionButton, !string.IsNullOrEmpty(action));
            _lotActionButton.text = action;
            _lotActionButton.SetEnabled(canPay);
            SetShown(_lotEnterButton, built);
            _lotEnterButton.text = Loc.Get("hub.lot.enter");

            if (_lotReason != null)
            {
                _lotReason.text = state == BuildingState.Absent
                    ? Loc.Format("hub.lot.status-sentence", ("status", DescribeLotStatus(_selectedLot, progress)))
                    : !string.IsNullOrEmpty(action) && !canPay ? shortfall : string.Empty;
            }

            RefreshTutorial();
        }

        /// <summary>The header's state line: the level for a built lot, "Not built yet", or the lock.</summary>
        private string LotStateLine(BuildingSO building, HubProgress progress)
        {
            switch (BuildingOps.StateOf(building, progress))
            {
                case BuildingState.Built:
                    int level = BuildingOps.LevelOf(building, progress);
                    return building.MaxLevel > 1 ? Loc.Format("hub.lot.state.level-of", ("level", level), ("max", building.MaxLevel)) : Loc.Get("hub.lot.state.built");
                case BuildingState.Available:
                    return Loc.Get("hub.lot.state.not-built");
                default:
                    return Loc.Get("hub.lot.locked");
            }
        }

        /// <summary>
        /// The building itself: what stands there now, or - before it is built - what it will be,
        /// dimmed, so the player sees what the materials buy.
        /// </summary>
        private void RefreshLotArt(BuildingState state, HubProgress progress)
        {
            if (_lotArt == null)
            {
                return;
            }
            Sprite sprite = BuildingOps.SpriteFor(_selectedLot, progress);
            bool preview = state != BuildingState.Built;
            if (preview && _selectedLot.LevelSprites != null && _selectedLot.LevelSprites.Length > 0)
            {
                sprite = _selectedLot.LevelSprites[0];
            }
            _lotArt.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
            _lotArt.EnableInClassList("hub-lotpanel__art--preview", preview);
        }

        /// <summary>
        /// Fills the cost table and returns the shortfall as a sentence ("Need 2 more Rotted Timber"),
        /// or empty when everything is covered.
        /// </summary>
        private string BuildLotCosts(bool canPlace, bool canUpgrade, HubProgress progress)
        {
            _lotCosts?.Clear();
            var missing = new List<string>();

            if (canPlace && _selectedLot.PlacementCost != null)
            {
                foreach (var line in _selectedLot.PlacementCost)
                {
                    if (line == null || !line.IsValid)
                    {
                        continue;
                    }
                    int need = Mathf.Max(1, line.Amount);
                    int have = InventoryManager.Instance.GetMaterialQuantity(line.Material.Key);
                    string name = string.IsNullOrEmpty(line.Material.DisplayName) ? line.Material.Key : line.Material.DisplayName;
                    AddLotCostRow(line.Material.Icon, name, have, need);
                    if (have < need)
                    {
                        missing.Add(Loc.Format("hub.lot.missing-material", ("amount", need - have), ("material", name)));
                    }
                }
            }
            else if (canUpgrade)
            {
                int need = BuildingOps.UpgradeCost(_selectedLot, progress);
                int have = MetaProgressManager.HasInstance ? MetaProgressManager.Instance.Gold : 0;
                AddLotCostRow(null, Loc.Get("hub.lot.cost.gold"), have, need);
                if (have < need)
                {
                    missing.Add(Loc.Format("hub.lot.missing-gold", ("amount", need - have)));
                }
                // An upgrade can ask for materials too (the Merchant's quest-only ones, 2026-12-05).
                foreach (var line in BuildingOps.UpgradeMaterials(_selectedLot, progress))
                {
                    int needed = Mathf.Max(1, line.Amount);
                    int held = InventoryManager.Instance.GetMaterialQuantity(line.Material.Key);
                    string name = string.IsNullOrEmpty(line.Material.DisplayName) ? line.Material.Key : line.Material.DisplayName;
                    AddLotCostRow(line.Material.Icon, name, held, needed);
                    if (held < needed)
                    {
                        missing.Add(Loc.Format("hub.lot.missing-material", ("amount", needed - held), ("material", name)));
                    }
                }
            }

            bool any = _lotCosts != null && _lotCosts.childCount > 0;
            SetShown(_lotCostsTitle, any);
            SetShown(_lotCosts, any);
            return missing.Count == 0 ? string.Empty : Loc.Format("hub.lot.shortfall", ("missing", string.Join(" " + Loc.Get("hub.list.and") + " ", missing)));
        }

        private void AddLotCostRow(Sprite icon, string name, int have, int need)
        {
            if (_lotCosts == null)
            {
                return;
            }
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("hub-lotpanel__cost");
            var tile = new VisualElement { pickingMode = PickingMode.Ignore };
            tile.AddToClassList("hub-lotpanel__cost-icon");
            if (icon != null)
            {
                tile.style.backgroundImage = new StyleBackground(icon);
            }
            row.Add(tile);
            var label = new Label(name) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("hub-lotpanel__cost-name");
            row.Add(label);
            var count = new Label(Loc.Format("hub.lot.cost.count", ("have", have), ("need", need))) { pickingMode = PickingMode.Ignore };
            count.AddToClassList("hub-lotpanel__cost-count");
            count.EnableInClassList("hub-lotpanel__cost-count--short", have < need);
            row.Add(count);
            _lotCosts.Add(row);
        }

        /// <summary>
        /// The status line. A locked lot names the run standing in its way rather than saying
        /// "Locked" — a gate the player cannot see the far side of is just a dead button.
        /// </summary>
        private string DescribeLotStatus(BuildingSO building, HubProgress progress)
        {
            if (BuildingOps.StateOf(building, progress) != BuildingState.Absent)
            {
                return HubPresenter.DescribeState(building, progress);
            }

            var missing = new List<string>();
            foreach (var runKey in building.RequiredRunKeys)
            {
                if (string.IsNullOrEmpty(runKey) || progress.HasCleared(runKey))
                {
                    continue;
                }
                var node = _campaign != null ? _campaign.FindNode(runKey) : null;
                missing.Add(node?.Run != null && !string.IsNullOrEmpty(node.Run.DisplayName)
                    ? node.Run.DisplayName
                    : runKey);
            }
            return missing.Count == 0 ? Loc.Get("hub.lot.not-yet") : Loc.Format("hub.lot.clear-first", ("runs", string.Join(" " + Loc.Get("hub.list.and") + " ", missing)));
        }

        /// <summary>
        /// Whether the player can pay for the lot's next step right now. Money lives in singletons,
        /// so this is deliberately here rather than in <c>BuildingOps</c> — the same split
        /// <c>SphereGridOps.CanActivate</c> makes about material costs, and what lets the balance
        /// model reason about a hub state it has no wallet for.
        /// </summary>
        private static bool CanPayFor(BuildingSO building, HubProgress progress)
        {
            if (BuildingOps.CanPlace(building, progress))
            {
                if (building.PlacementCost == null || building.PlacementCost.Count == 0)
                {
                    return true;
                }
                // Instance, not HasInstance: the hub scene places no inventory, and on the first
                // frame nothing has created it yet - which read the timber in the bag as missing and
                // made the tutorial skip its build step. It auto-creates and loads from disk in Awake.
                return InventoryManager.Instance.CanAfford(building.PlacementCost);
            }
            if (BuildingOps.CanUpgrade(building, progress))
            {
                return MetaProgressManager.HasInstance
                    && MetaProgressManager.Instance.Gold >= BuildingOps.UpgradeCost(building, progress)
                    && InventoryManager.Instance.CanAfford(BuildingOps.UpgradeMaterials(building, progress));
            }
            return false;
        }

        /// <summary>
        /// Pays for the lot's next step and raises it. Placement spends materials, an upgrade spends
        /// gold — materials gate <i>whether</i>, gold gates <i>when</i> — and, where the lot asks for
        /// them, the rung's materials too (<see cref="BuildingSO.UpgradeMaterials"/>).
        ///
        /// <para>The level is recorded only after the payment succeeds, so a failed spend cannot
        /// leave a building standing for free.</para>
        /// </summary>
        private void OnLotAction()
        {
            if (_selectedLot == null)
            {
                return;
            }

            var progress = Progress();
            int nextLevel = BuildingOps.NextLevel(_selectedLot, progress);
            if (nextLevel <= 0)
            {
                return;
            }

            bool placing = BuildingOps.CanPlace(_selectedLot, progress);
            if (!CanPayFor(_selectedLot, progress))
            {
                bool goldShort = !MetaProgressManager.HasInstance
                    || MetaProgressManager.Instance.Gold < BuildingOps.UpgradeCost(_selectedLot, progress);
                SetLotFeedback(placing
                    ? Loc.Format("hub.lot.feedback.no-materials", ("price", HubPresenter.DescribePlacementCost(_selectedLot)))
                    : goldShort
                        ? Loc.Format("hub.lot.feedback.no-gold", ("cost", BuildingOps.UpgradeCost(_selectedLot, progress)))
                        : Loc.Format("hub.lot.feedback.no-materials", ("price", HubPresenter.DescribeMaterials(BuildingOps.UpgradeMaterials(_selectedLot, progress)))));
                return;
            }

            if (placing)
            {
                if (_selectedLot.PlacementCost != null && _selectedLot.PlacementCost.Count > 0
                    && !InventoryManager.Instance.SpendMaterials(_selectedLot.PlacementCost))
                {
                    SetLotFeedback(Loc.Get("hub.lot.feedback.materials-missing"));
                    return;
                }
            }
            else
            {
                // Read before the gold goes: the price is the rung's, and both were checked above.
                var upgradeMaterials = BuildingOps.UpgradeMaterials(_selectedLot, progress);
                if (!MetaProgressManager.Instance.TrySpendGold(BuildingOps.UpgradeCost(_selectedLot, progress), EconomySource.Building))
                {
                    SetLotFeedback(Loc.Get("hub.lot.feedback.gold-missing"));
                    return;
                }
                if (upgradeMaterials.Count > 0 && !InventoryManager.Instance.SpendMaterials(upgradeMaterials))
                {
                    SetLotFeedback(Loc.Get("hub.lot.feedback.materials-missing"));
                    return;
                }
            }

            MetaProgressManager.Instance.SetBuildingLevel(_selectedLot.SaveKey, nextLevel);
            if (_selectedLot.Service == HubService.Merchant)
            {
                // The bigger shop opens with its new shelves full, rather than waiting on a paid restock.
                MetaProgressManager.Instance.SetShopStock(MerchantUI.GenerateStock(MerchantUI.StockSizeFor(nextLevel), nextLevel));
            }

            // The sprite swap is the payoff, so it phases in rather than popping - and it happens
            // here, on a confirmed build, which is why a build is confirmed in the hub at all.
            var after = Progress();
            _town.SetLotSprite(_selectedLot.SaveKey, BuildingOps.SpriteFor(_selectedLot, after), phaseIn: true);
            // A built fire starts burning (and an upgraded one keeps burning): the loop and the lights
            // follow the lot's new state.
            _town.SetLotAmbience(_selectedLot.SaveKey, BuildingOps.FramesFor(_selectedLot, after), _selectedLot.IdleFps,
                BuildingOps.LightsFor(_selectedLot, after), BuildingOps.DrawRect(_selectedLot).position);
            _town.SetLotState(_selectedLot.SaveKey,
                HubPresenter.StateClass(BuildingOps.StateOf(_selectedLot, after)));
            _town.SetLotBadge(_selectedLot.SaveKey, BadgeWithNews(_selectedLot, after));

            SetLotFeedback(placing
                ? Loc.Format("hub.lot.feedback.built", ("building", _selectedLot.Label))
                : Loc.Format("hub.lot.feedback.raised", ("building", _selectedLot.Label), ("level", nextLevel)));
            RefreshLotPanel();
        }

        private void OnLotEnter()
        {
            if (_selectedLot == null)
            {
                return;
            }
            SetShown(_lotView, false);
            OpenService(_selectedLot.Service);
        }

        private void SetLotFeedback(string message)
        {
            if (_lotFeedback != null)
            {
                _lotFeedback.text = message ?? string.Empty;
            }
        }

        private void OpenService(HubService service)
        {
            switch (service)
            {
                case HubService.Party:
                    OnVisitParty();
                    break;
                case HubService.Merchant:
                    OnVisitMerchant();
                    break;
                case HubService.Forge:
                    OnVisitForge();
                    break;
                case HubService.Inventory:
                    OnVisitInventory();
                    break;
                case HubService.Bestiary:
                    OnVisitBestiary();
                    break;
                case HubService.SphereGrid:
                    OnVisitSphereGrid();
                    break;
                case HubService.Tavern:
                    OnVisitTavern();
                    break;
            }
        }

        // ============================================================
        //  KEYBOARD NAVIGATION
        // ============================================================

        /// <summary>
        /// Arrow keys for the hub, matching how combat is driven. One
        /// <see cref="KeyboardNavigator"/> serves every screen this class owns, because it navigates
        /// whatever buttons are visible rather than a list wired per screen - and only one of these
        /// views is ever displayed at a time.
        ///
        /// <para>The town is included rather than excluded: its lots are ordinary Buttons, and the
        /// navigator moves between them spatially on <c>worldBound</c> centres, which carry the town's
        /// letterbox transform. So the arrows follow the town as drawn, and the road and the menu
        /// button join the same cursor for free.</para>
        ///
        /// <para>The screens that build their own cursors - the campaign map, the sphere grid, the
        /// bestiary, the inventory - are excluded by <see cref="NavigatesCurrentView"/>. They are
        /// children of this same root, so without that gate a key they chose not to handle would
        /// bubble up here and be acted on twice.</para>
        /// </summary>
        private void SetUpKeyboardNavigation()
        {
            _nav = new KeyboardNavigator(_root);
            // Runtime panels draw no tooltips; this shows them on hover and under the cursor.
            _nav.Tips = HoverTips.Attach(_root);
            _nav.Cancelled += OnNavigatorCancelled;

            _root.focusable = true;
            _root.RegisterCallback<KeyDownEvent>(OnMenuKeyDown);

            // UI Toolkit must never move focus on its own here: an arrow's navigation event or a click
            // on a non-focusable button used to carry focus out from under the screen that owned the
            // keys, which is why the grid, the Storehouse and the tavern heard only the first press
            // (playtest 4 findings 12, 45, 46). StopPropagation alone no longer stops that in Unity 6.
            PanelKeyboard.HoldFocus(_root);
            _root.RegisterCallback<NavigationMoveEvent>(evt => { if (NavigatesCurrentView()) { evt.StopPropagation(); } });
            _root.RegisterCallback<NavigationCancelEvent>(evt => { if (NavigatesCurrentView()) { evt.StopPropagation(); } });
        }

        private void OnMenuKeyDown(KeyDownEvent evt)
        {
            // Page Up/Down read a long detail column on any screen, the ones with their own cursors
            // too: they leave these keys alone, so they bubble up to here (playtest 4 finding 65).
            if (PageDetail(KeyboardNavigator.PageDirection(evt.keyCode)))
            {
                evt.StopPropagation();
                return;
            }
            if (!NavigatesCurrentView())
            {
                return;
            }
            var before = _nav.Selected;
            if (_nav.HandleKey(evt))
            {
                evt.StopPropagation();
            }
            NudgeIfLockedTownIgnored(evt.keyCode, before);
        }

        /// <summary>The detail column the screen up is showing, paged one step. Returns whether it scrolled.</summary>
        private bool PageDetail(int direction)
        {
            if (direction == 0)
            {
                return false;
            }
            bool moved = false;
            KeyboardOwner().Query<ScrollView>(className: DetailBodyClass).ForEach(scroll =>
            {
                if (!moved && IsShownInHierarchy(scroll))
                {
                    moved = KeyboardNavigator.Page(scroll, direction);
                }
            });
            return moved;
        }

        /// <summary>Every screen's text column (Hub.uxml): the merchant's, the forge's, the Storehouse's, ...</summary>
        private const string DetailBodyClass = "cd-inv-detail__body";

        private static bool IsShownInHierarchy(VisualElement element)
        {
            for (var e = element; e != null; e = e.hierarchy.parent)
            {
                if (e.resolvedStyle.display == DisplayStyle.None)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// The element that should hold keyboard focus right now: the root of a screen that keeps its
        /// own cursor (they listen on their own root), else the document root, where the shared cursor
        /// listens. <see cref="Update"/> hands focus back to it whenever it strays.
        /// </summary>
        private VisualElement KeyboardOwner()
        {
            if (IsShown(_gridView))
            {
                return _gridView;
            }
            if (IsShown(_inventoryView))
            {
                return _inventoryView;
            }
            if (IsShown(_tavernView))
            {
                return _tavernView;
            }
            if (IsShown(_bestiaryView))
            {
                return _bestiaryView;
            }
            if (IsShown(_campaignView))
            {
                return _campaignView;
            }
            return _root;
        }

        /// <summary>The views whose buttons the shared cursor drives - see <see cref="SetUpKeyboardNavigation"/>.</summary>
        private bool NavigatesCurrentView()
        {
            return IsTownActive() || IsShown(_lotView) || IsShown(_progressView)
                || IsShown(_completeView) || IsShown(_merchantView) || IsShown(_partyView)
                || IsShown(_forgeView);
        }

        /// <summary>
        /// Escape leaves the screen by pressing its own Back button rather than calling the panel's
        /// Hide directly, so backing out with the keyboard runs exactly the same path as clicking it -
        /// the panels raise <c>OnClosed</c> from there and this class depends on that to get home again.
        /// </summary>
        private void OnNavigatorCancelled()
        {
            var cancel = CancelButtonForCurrentView();
            if ((cancel == null || !cancel.enabledInHierarchy) && !IsTownActive())
            {
                // A guided screen with its way out shut: say so rather than swallow the key.
                NudgeTutorial();
                return;
            }
            KeyboardNavigator.Press(cancel);
        }

        private Button CancelButtonForCurrentView()
        {
            if (!TutorialOps.AllowsLeaving(_tutorialStep))
            {
                // A guided screen has no way out but forward - Escape included.
                return null;
            }
            if (IsShown(_lotView))
            {
                return _lotCloseButton;
            }
            if (IsShown(_merchantView))
            {
                return _root.Q<Button>("merchant-close");
            }
            if (IsShown(_partyView))
            {
                return _root.Q<Button>("party-close");
            }
            if (IsShown(_forgeView))
            {
                return _root.Q<Button>("forge-close");
            }
            if (IsShown(_progressView))
            {
                // The potion picker first, then the screen itself (playtest 4 finding 50).
                return _belt != null && _belt.CancelButton != null ? _belt.CancelButton : _backButton;
            }
            if (IsShown(_completeView))
            {
                return _returnButton;
            }
            // The town has nowhere to back out to. Leaving for the title screen is a deliberate
            // click, not something Escape should do by accident mid-run.
            return null;
        }

        /// <summary>
        /// A click on the scrim - the dimmed town around the lot panel or a service window - presses
        /// that window's own Back button, exactly as Escape does (playtest 4 finding 4), so the panel's
        /// <c>CanClose</c> and the tutorial's refusals apply unchanged: a guided screen whose way out
        /// is shut answers "Not yet." instead. Only the views that sit on the scrim (<c>CoverTown</c>)
        /// can be closed this way; the story map, level entry and run summary have no scrim.
        /// </summary>
        private void OnScrimClicked(ClickEvent evt)
        {
            if (evt.button != 0)
            {
                return;
            }
            // A confirm dialog over a window (the Storehouse's reassign, the grid's carry prompt) is
            // answered inside it, never dismissed with the window behind it.
            if (IsShown(_root.Q<VisualElement>("inv-confirm")) || IsShown(_root.Q<VisualElement>("grid-learn")))
            {
                return;
            }
            var close = ScrimCloseButton();
            if (close == null)
            {
                return;
            }
            if (!TutorialOps.AllowsLeaving(_tutorialStep) || !close.enabledInHierarchy)
            {
                NudgeTutorial();
                return;
            }
            KeyboardNavigator.Press(close);
        }

        /// <summary>The Back button of the window shown over the scrim, or null when none is.</summary>
        private Button ScrimCloseButton()
        {
            if (!IsShown(_hubScrim))
            {
                return null;
            }
            if (IsShown(_lotView))
            {
                return _lotCloseButton;
            }
            if (IsShown(_merchantView))
            {
                return _root.Q<Button>("merchant-close");
            }
            if (IsShown(_partyView))
            {
                return _root.Q<Button>("party-close");
            }
            if (IsShown(_forgeView))
            {
                return _root.Q<Button>("forge-close");
            }
            if (IsShown(_bestiaryView))
            {
                return _root.Q<Button>("bestiary-close");
            }
            if (IsShown(_tavernView))
            {
                return _root.Q<Button>("tavern-close");
            }
            if (IsShown(_inventoryView))
            {
                return _root.Q<Button>("inventory-close");
            }
            if (IsShown(_gridView))
            {
                return _root.Q<Button>("grid-close");
            }
            return null;
        }

        /// <summary>
        /// Puts keyboard focus back on the root and drops the cursor. Called from every panel switch:
        /// the cursor pointed at a button on the screen that just went away, and focus may have been
        /// taken by a panel that builds its own (the inventory and sphere grid both focus their
        /// subtree).
        /// </summary>
        private void ResetKeyboardNavigation()
        {
            if (_nav == null)
            {
                return;
            }
            _nav.Reset();
            if (_root.panel != null)
            {
                _root.Focus();
            }
            PanelKeyboard.Claim();
        }

        /// <summary>
        /// Keeps the keyboard reachable. A UITK panel receives the OS keyboard only while its
        /// PanelEventHandler is the EventSystem's selected object; clicking a UITK element selects it
        /// as a side effect and clicking the background clears it again, so without this the arrows
        /// would quietly stop working with nothing on screen to explain why.
        /// </summary>
        private void Update()
        {
            PanelKeyboard.Claim();
            if (_root != null)
            {
                PanelKeyboard.KeepFocusIn(KeyboardOwner());
            }
            RefreshBackdrop();
            RefreshTutorialBanner();
            ArmCursorOnModalScreen();
            CursorToTutorialTarget();
        }

        /// <summary>
        /// While the tutorial guides a button the shared cursor can reach, an empty cursor starts on
        /// it, so the forced step answers Enter at once and the arrows still work (playtest
        /// 2026-10-30: "if you're forced into doing something, the keyboard doesn't work"). The
        /// buttons the step locks are disabled, so the cursor cannot leave for them.
        /// </summary>
        private void CursorToTutorialTarget()
        {
            if (_nav == null || _nav.HasSelection || _tutorialStep == TutorialStep.None || !NavigatesCurrentView())
            {
                return;
            }
            VisualElement target = null;
            _root.Query<Button>(className: HubView.TutorialTargetClass).ForEach(button =>
            {
                if (target == null && button.enabledInHierarchy && button.resolvedStyle.display != DisplayStyle.None)
                {
                    target = button;
                }
            });
            if (target != null)
            {
                _nav.SelectElement(target);
            }
        }

        /// <summary>
        /// The run-complete and level-entry screens take Enter from the moment they open: the cursor
        /// starts on their first button (playtest 2026-10-30: the summary needed Tab, then Enter). The
        /// town keeps its "no cursor until the first arrow" rule. Done from Update because on the
        /// frame a view is shown its buttons are not laid out yet.
        /// </summary>
        private void ArmCursorOnModalScreen()
        {
            if (!_armCursor)
            {
                return;
            }
            if (_nav == null || !(IsShown(_completeView) || IsShown(_progressView)))
            {
                _armCursor = false;
                return;
            }
            // Enter Dungeon first on the level entry, though the belt's slots stand above it.
            bool onEnter = IsShown(_progressView) && _nav.SelectElement(_enterButton);
            if (onEnter || _nav.SelectFirst())
            {
                _armCursor = false;
            }
        }

        /// <summary>
        /// The painted backdrop behind the views that have no town behind them: the level entry and
        /// the story map (POLISH_CONTENT 21). Read off which view is up rather than set at each of
        /// the many places a view is shown, so no path can leave a stale backdrop behind.
        /// </summary>
        private void RefreshBackdrop()
        {
            if (_backdrop == null)
            {
                return;
            }
            SetClass(_backdrop, "cd-bg--level-entry", IsShown(_progressView));
            SetClass(_backdrop, "cd-bg--story-map", IsShown(_campaignView));
            _backdropFx?.Show(IsShown(_progressView) ? "cd-bg--level-entry"
                : IsShown(_campaignView) ? "cd-bg--story-map"
                : null);
        }

        private static void SetClass(VisualElement element, string className, bool on)
        {
            if (element != null && element.ClassListContains(className) != on)
            {
                element.EnableInClassList(className, on);
            }
        }

        // ============================================================
        //  VIEW SWITCHING
        // ============================================================

        /// <summary>
        /// The town stays up, dimmed and inert, behind the lot panel and every service. Disabled
        /// rather than hidden, so the shared keyboard cursor (which walks enabled, visible buttons)
        /// cannot wander onto a lot behind the window; the scrim takes the mouse.
        /// </summary>
        private void CoverTown()
        {
            SetShown(_hubView, true);
            SetShown(_hubScrim, true);
            _hubView.SetEnabled(false);
        }

        /// <summary>The screens with a painted backdrop of their own (the story map, the level entry,
        /// the run summary) have no town behind them.</summary>
        private void HideTown()
        {
            SetShown(_hubView, false);
            SetShown(_hubScrim, false);
        }

        /// <summary>The town is the screen - shown and not covered by a service.</summary>
        private bool IsTownActive()
        {
            return IsShown(_hubView) && !IsShown(_hubScrim);
        }

        private void ShowTown()
        {
            SetShown(_hubView, true);
            SetShown(_hubScrim, false);
            _hubView.SetEnabled(true);
            SetShown(_campaignView, false);
            SetShown(_progressView, false);
            SetShown(_completeView, false);
            SetShown(_merchantView, false);
            SetShown(_partyView, false);
            SetShown(_gridView, false);
            SetShown(_forgeView, false);
            SetShown(_bestiaryView, false);
            SetShown(_tavernView, false);
            SetShown(_inventoryView, false);
            SetShown(_lotView, false);
            _selectedLot = null;
            ResetKeyboardNavigation();

            RefreshTown();
            RefreshCurrencyHeader();
            RefreshTutorial();
        }

        private static string RunKeyOf(RunDefinitionSO run)
        {
            return CampaignOps.RunKeyOf(run);
        }

        /// <summary>
        /// The run this save is on: looked up in the campaign by the key in <c>Run.json</c>, so the
        /// progress screen and the dungeon load whichever branch the player actually chose. Falls back
        /// to the single serialized run for a scene with no campaign authored.
        /// </summary>
        private RunDefinitionSO ActiveRunDefinition()
        {
            if (_campaign != null)
            {
                var node = _campaign.FindNode(_runSaveData.RunKey);
                if (node?.Run != null)
                {
                    return node.Run;
                }
            }
            return _runDefinition;
        }

        private void RefreshCurrencyHeader()
        {
            // The chips carry the currency's name beneath the number (Hub.uxml, hub-purse).
            _goldLabel.text = MetaProgressManager.Instance.Gold.ToString();
            _essenceLabel.text = MetaProgressManager.Instance.Essence.ToString();
        }

        private void SetFeedback(string message)
        {
            if (_hubFeedback != null)
            {
                _hubFeedback.text = message ?? string.Empty;
            }
        }

        private void ShowRunProgressPanel()
        {
            HideTown();
            SetShown(_lotView, false);
            SetShown(_campaignView, false);
            SetShown(_progressView, true);
            SetShown(_completeView, false);
            SetShown(_partyView, false);
            ResetKeyboardNavigation();
            _armCursor = true;

            var run = ActiveRunDefinition();
            if (run == null || run.Levels.Count == 0)
            {
                Debug.LogError($"No run definition resolves for RunKey '{_runSaveData.RunKey}'.");
                ShowTown();
                return;
            }

            var levelIndex = Mathf.Clamp(_runSaveData.CurrentLevelIndex, 0, run.Levels.Count - 1);
            var levelEntry = run.Levels[levelIndex];

            // The run's name too - the screen used to name the floor and not the run it belongs to
            // (playtest 2026-09-28, finding 14).
            _levelIndicator.text = CampaignOps.DisplayNameOf(run);
            if (_levelCount != null)
            {
                _levelCount.text = Loc.Format("hub.progress.level-count", ("level", levelIndex + 1), ("count", run.Levels.Count));
                if (_runSaveData.IsRevisit)
                {
                    _levelCount.text = Loc.Format("hub.progress.level-count-revisit", ("count-line", _levelCount.text));
                }
            }

            // A revisit says what it does before the player commits, not just its fear number
            // (revisit playtest finding 3).
            var revisitLine = _progressView.Q<Label>("progress-revisit");
            if (revisitLine != null)
            {
                string summary = _runSaveData.IsRevisit
                    ? RevisitOps.Summary(RevisitOps.Resolve(RevisitRulesSO.Load(), true, _runSaveData.Modifiers))
                    : string.Empty;
                revisitLine.text = summary;
                SetShown(revisitLine, !string.IsNullOrEmpty(summary));
            }
            _levelName.text = levelEntry.LevelName;
            BuildLevelPips(run.Levels.Count, levelIndex);
            BuildPartyTiles();
            // Locked from the first floor on - the tiles still say who is going, and a line says why
            // Change Party is gone rather than leaving the player to look for it (playtest 2 finding 11).
            bool locked = PartyLockedReason() != null;
            if (_belt != null)
            {
                _belt.Close();
                _belt.Refresh(locked);
            }
            SetShown(_progressPartyButton, !locked);
            SetShown(_progressMerchantButton, !locked && CanVisitMerchantFromProgress());
            if (locked && _progressParty != null && string.IsNullOrEmpty(_progressParty.text))
            {
                _progressParty.text = Loc.Get("hub.progress.party-locked");
            }
        }

        /// <summary>One pip per floor of the run: cleared, the one about to be entered, the rest ahead.</summary>
        private void BuildLevelPips(int count, int current)
        {
            if (_levelPips == null)
            {
                return;
            }
            _levelPips.Clear();
            for (int i = 0; i < count; i++)
            {
                var pip = new VisualElement { pickingMode = PickingMode.Ignore };
                pip.AddToClassList("hub-entry__pip");
                pip.AddToClassList(i < current ? "hub-entry__pip--done" : i == current ? "hub-entry__pip--current" : "hub-entry__pip--ahead");
                _levelPips.Add(pip);
            }
        }

        /// <summary>
        /// Who is going in, as portrait tiles with their health - "Enter Dungeon" is never pressed
        /// without seeing the party. Health is the hero's full bar (base + grid + gear): a run starts
        /// every floor at full.
        /// </summary>
        private void BuildPartyTiles()
        {
            if (_progressPartyTiles == null)
            {
                return;
            }
            _progressPartyTiles.Clear();
            var heroes = _partyRoster != null
                ? HeroRoster.GetSelectedHeroes(_partyRoster, MetaProgressManager.Instance.GetPartyCap())
                : new List<HeroSO>();
            foreach (var hero in heroes)
            {
                var tile = new VisualElement { pickingMode = PickingMode.Ignore };
                tile.AddToClassList("hub-entry__hero");
                var sprite = new VisualElement { pickingMode = PickingMode.Ignore };
                sprite.AddToClassList("hub-entry__hero-sprite");
                if (hero.Sprite != null)
                {
                    sprite.style.backgroundImage = new StyleBackground(hero.Sprite);
                }
                tile.Add(sprite);
                var name = new Label(hero.DisplayName) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("hub-entry__hero-name");
                tile.Add(name);

                var save = HeroRoster.GetHeroSave(hero);
                var nodes = save != null && save.ActivatedNodes != null ? save.ActivatedNodes : new List<string>();
                var stats = Balance.HeroStatCalculator.WithGear(
                    Balance.HeroStatCalculator.BaseStatsForNodes(hero, nodes),
                    InventoryManager.Instance.GetEquippedGear(hero.SaveKey));
                var hp = new Label(Loc.Format("hub.progress.hero-hp", ("hp", stats[UnitStats.StatType.MaxHealth]))) { pickingMode = PickingMode.Ignore };
                hp.AddToClassList("hub-entry__hero-hp");
                tile.Add(hp);
                _progressPartyTiles.Add(tile);
            }
            if (_progressParty != null)
            {
                _progressParty.text = heroes.Count == 0 ? Loc.Get("hub.progress.no-party") : string.Empty;
            }
        }

        private void ShowRunCompletePanel()
        {
            HideTown();
            SetShown(_progressView, false);
            FillRunComplete();
            SetShown(_completeView, true);
            ResetKeyboardNavigation();
            _armCursor = true;
            _justCompletedRun = false;
            _completedRunKey = null;
            _completedRevisitFear = -1;
            _completedRewardMultiplier = 1f;
        }

        /// <summary>
        /// Names the run that fell and lists what clearing it opened on the story map
        /// (<see cref="CampaignOps.OpenedBy"/>) - the one thing the player wants to know next.
        /// </summary>
        private void FillRunComplete()
        {
            var node = _campaign != null && !string.IsNullOrEmpty(_completedRunKey) ? _campaign.FindNode(_completedRunKey) : null;
            var run = node != null ? node.Run : null;

            var runLabel = _completeView.Q<Label>("complete-run");
            var message = _completeView.Q<Label>("complete-message");
            var rewards = _completeView.Q<VisualElement>("complete-rewards");
            if (runLabel != null)
            {
                runLabel.text = run != null ? CampaignOps.DisplayNameOf(run) : Loc.Get("hub.complete.fallback-run");
            }
            if (rewards == null)
            {
                return;
            }
            rewards.Clear();

            if (_completedRevisitFear >= 0)
            {
                // A revisit opens nothing new - the first clear did that - so say what this one was.
                int bonus = Mathf.RoundToInt((_completedRewardMultiplier - 1f) * 100f);
                if (message != null)
                {
                    message.text = Loc.Format("hub.complete.revisit-message", ("fear", _completedRevisitFear), ("bonus", bonus));
                }
                int best = run != null ? MetaProgressManager.Instance.GetBestRevisitFear(CampaignOps.RunKeyOf(run)) : -1;
                if (best >= 0)
                {
                    rewards.Add(CompleteRow(Loc.Get("hub.complete.best-fear"), best.ToString()));
                }
                rewards.Add(CompleteRow(Loc.Get("hub.complete.next-time"), Loc.Get("hub.complete.next-time-value")));
                AddRunTotals(rewards, run);
                SetShown(rewards, true);
                return;
            }

            var owned = _partyRoster != null ? HeroRoster.GetOwnedKeys(_partyRoster) : null;
            var opened = CampaignOps.OpenedBy(_campaign, run, MetaProgressManager.Instance.GetCompletedRunKeys(), owned);
            if (message != null)
            {
                message.text = opened.Count > 0
                    ? Loc.Get("hub.complete.message-new-roads")
                    : Loc.Get("hub.complete.message-victorious");
            }
            foreach (var next in opened)
            {
                rewards.Add(CompleteRow(Loc.Get("hub.complete.now-open"), CampaignOps.DisplayNameOf(next)));
            }

            // A first clear of a run that can be revisited says so: revisits were invisible until
            // the button appeared (revisit playtest finding 4).
            bool revisitable = RevisitOps.IsRevisitable(run);
            if (revisitable)
            {
                rewards.Add(CompleteRow(Loc.Get("hub.complete.revisit"), Loc.Get("hub.complete.revisit-value")));
            }
            bool totals = AddRunTotals(rewards, run);
            SetShown(rewards, opened.Count > 0 || revisitable || totals);
        }

        /// <summary>
        /// What the attempt that just cleared the run added up to, from the run history
        /// (docs/plans/POLISH_CONTENT.md §15). Returns false when there is no record of it.
        /// </summary>
        private static bool AddRunTotals(VisualElement rewards, RunDefinitionSO run)
        {
            var record = RunHistoryRecorder.Latest;
            if (run == null || record == null || record.Outcome != RunOutcome.Cleared
                || record.RunKey != CampaignOps.RunKeyOf(run))
            {
                return false;
            }
            rewards.Add(CompleteRow(Loc.Get("hub.complete.enemies-felled"), record.BossKills > 0
                ? (record.BossKills == 1
                    ? Loc.Format("hub.complete.kills-with-boss", ("kills", record.Kills), ("bosses", record.BossKills))
                    : Loc.Format("hub.complete.kills-with-bosses", ("kills", record.Kills), ("bosses", record.BossKills)))
                : record.Kills.ToString()));
            rewards.Add(CompleteRow(Loc.Get("hub.complete.gold-earned"), record.GoldKept.ToString()));
            if (record.EssenceKept > 0)
            {
                rewards.Add(CompleteRow(Loc.Get("hub.complete.essence-earned"), record.EssenceKept.ToString()));
            }
            rewards.Add(CompleteRow(Loc.Get("hub.complete.xp-earned"), record.XpKept.ToString()));
            if (record.Retreats > 0)
            {
                rewards.Add(CompleteRow(Loc.Get("hub.complete.retreats"), record.Retreats.ToString()));
            }
            return true;
        }

        private static VisualElement CompleteRow(string labelText, string valueText)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("cd-victory-row");
            var label = new Label(labelText) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("cd-victory-row__label");
            var value = new Label(valueText) { pickingMode = PickingMode.Ignore };
            value.AddToClassList("cd-victory-row__value");
            row.Add(label);
            row.Add(value);
            return row;
        }

        // ============================================================
        //  THE ROAD — starting and continuing a run
        // ============================================================

        /// <summary>
        /// The way out of town. Always available: the story is not a building, and per-node
        /// startability is <c>CampaignOps</c>' decision, not the hub's.
        ///
        /// <para>The map already renders the active run as continuable, which is why there is no
        /// separate "Continue Run" affordance here — one door, two meanings, decided by the save.</para>
        /// </summary>
        private void OnTakeTheRoad()
        {
            // Still on the opening floor (a wipe, or a quit to town): straight back down, no map.
            if (_tutorialStep == TutorialStep.ClearFirstFloor && TryEnterTutorialRun())
            {
                return;
            }
            if (!TutorialOps.AllowsRoad(_tutorialStep))
            {
                return;
            }
            if (_campaignMap != null)
            {
                HideTown();
                SetShown(_lotView, false);
                // A level picked but never entered is not underway: the map leaves every level open
                // until the party has gone down (owner, 2026-11-21 - picking the Warrens by mistake
                // locked the map onto it).
                bool started = CampaignOps.LocksParty(_runSaveData);
                _campaignMap.Show(started ? _runSaveData.RunKey : null, started ? _runSaveData.CurrentLevelIndex : 0);
                WarnOfChallengeOnce();
                HintRevisitOnce();
                return;
            }

            // No campaign authored: fall back to the single serialized run, and never restart a
            // completed one-shot.
            if (_runDefinition == null)
            {
                Debug.LogError("No campaign in Resources and no fallback run assigned; nowhere to go.");
                return;
            }

            var runKey = RunKeyOf(_runDefinition);
            if (!_runDefinition.Repeatable && MetaProgressManager.Instance.HasCompletedRun(runKey))
            {
                SetFeedback(Loc.Get("hub.progress.nothing-left"));
                return;
            }

            if (_runSaveData.RunKey != runKey)
            {
                _runSaveData = new RunSaveData { RunKey = runKey, CurrentLevelIndex = 0 };
                _fileHandler.Save(_runSaveData);
            }
            ShowRunProgressPanel();
        }

        /// <summary>
        /// A run picked on the campaign map. Continuing the active run just re-opens the progress
        /// screen; anything else starts fresh. This is the only place besides <see cref="OnTakeTheRoad"/>
        /// that writes <c>Run.json</c>, so the map cannot overwrite a run in progress by accident -
        /// <c>CampaignOps</c> has already refused to mark another node startable while one is underway.
        /// </summary>
        private void OnRunChosen(RunDefinitionSO run, List<RunModifierSelection> revisitConditions)
        {
            if (run == null)
            {
                return;
            }

            var runKey = RunKeyOf(run);
            // A run that was picked but never entered is replaced by the new pick, revisit conditions
            // and all; one that has started is only ever continued.
            if (_runSaveData.RunKey != runKey || !CampaignOps.LocksParty(_runSaveData))
            {
                // A revisit carries its conditions from here: they are fixed for the whole run, and
                // DungeonManager reads them back on every floor (docs/plans/REVISITS.md).
                bool isRevisit = revisitConditions != null;
                _runSaveData = new RunSaveData
                {
                    RunKey = runKey,
                    CurrentLevelIndex = 0,
                    IsRevisit = isRevisit,
                    Modifiers = isRevisit ? revisitConditions : new List<RunModifierSelection>()
                };
                _fileHandler.Save(_runSaveData);
            }

            SetShown(_campaignView, false);
            ShowRunProgressPanel();
        }

        private void OnEnterDungeon()
        {
            var run = ActiveRunDefinition();
            if (run == null || run.Levels.Count == 0)
            {
                Debug.LogError($"No run definition resolves for RunKey '{_runSaveData.RunKey}'.");
                return;
            }

            var levelIndex = Mathf.Clamp(_runSaveData.CurrentLevelIndex, 0, run.Levels.Count - 1);
            var levelEntry = run.Levels[levelIndex];

            DungeonManager.ActiveRun = run;
            DungeonManager.RunLevelIndex = levelIndex;
            DungeonManager.LevelToLoad = levelEntry.LevelTemplate;

            DungeonManager.SeedToLoad = _runSaveData.ActiveDungeonSeed != 0
                ? _runSaveData.ActiveDungeonSeed
                : (int?)null;

            // The tutorial's last step is "go on" (after the belt step); going down is how it is finished.
            if (TutorialOps.FinishesOnDescent(_tutorialStep) && MetaProgressManager.HasInstance)
            {
                MetaProgressManager.Instance.FinishTutorial();
            }

            SceneManager.LoadScene("MainGameScene");
        }

        // ============================================================
        //  THE TUTORIAL
        // ============================================================
        //
        // The rules are TutorialOps (pure); this is where they meet the screens. Nothing here is
        // written down but the tutorial's two ends - the step is read off the save on every change.

        public const string TutorialPulseClass = "cd-tutorial--pulse";

        /// <summary>The tutorial banner's smaller form, for screens that leave little room above them.</summary>
        private const string TutorialCompactClass = "cd-tutorial-banner--compact";

        /// <summary>The banner while it says "Not yet" (<see cref="NudgeTutorial"/>).</summary>
        private const string TutorialNudgeClass = "cd-tutorial-banner--nudge";

        /// <summary>
        /// The tutorial just refused something the player tried - Escape on a screen it keeps open, an
        /// arrow with nowhere it may go, another node on the guided grid. For a few seconds the banner
        /// puts "Not yet" in front of its line, so the input is answered rather than silently eaten
        /// (playtest 4 finding 40). Does nothing outside the tutorial.
        /// </summary>
        private void NudgeTutorial()
        {
            if (_tutorialStep == TutorialStep.None)
            {
                return;
            }
            _tutorialNudgeUntil = Time.unscaledTime + TutorialOps.NudgeSeconds;
            RefreshTutorialBanner();
        }

        /// <summary><paramref name="allowed"/>, nudging the banner when it is false - for the guided screens' <c>CanClose</c>.</summary>
        private bool AllowsOrNudges(bool allowed)
        {
            if (!allowed)
            {
                NudgeTutorial();
            }
            return allowed;
        }

        /// <summary>
        /// In a town the tutorial has locked to one lot, an arrow that could not move the cursor (every
        /// other lot is disabled) is answered with the nudge, not silence - the town after the first
        /// level looked like its keyboard was broken (playtest 4 finding 60).
        /// </summary>
        private void NudgeIfLockedTownIgnored(KeyCode key, VisualElement selectedBefore)
        {
            bool arrow = key == KeyCode.UpArrow || key == KeyCode.DownArrow
                || key == KeyCode.LeftArrow || key == KeyCode.RightArrow;
            if (arrow && selectedBefore != null && _nav.Selected == selectedBefore
                && IsTownActive() && TutorialOps.LocksTown(_tutorialStep))
            {
                NudgeTutorial();
            }
        }

        private string GuideKey()
        {
            return _tutorial != null ? _tutorial.GuideBuildingKey : null;
        }

        /// <summary>The lot the current step walks the player to: the hall, or the Storehouse for the gear step.</summary>
        private string GuidedLot()
        {
            return TutorialOps.GuidedLotKey(_tutorialStep, GuideKey(),
                _tutorial != null ? _tutorial.GearBuildingKey : null,
                _tutorial != null ? _tutorial.BeltBuildingKey : null);
        }

        /// <summary>The hero the tutorial walks through the grid: the first starting hero the save owns.</summary>
        private HeroSO TutorialHero()
        {
            if (_partyRoster == null || _partyRoster.StartingHeroes == null)
            {
                return null;
            }
            foreach (var hero in _partyRoster.StartingHeroes)
            {
                if (hero != null && hero.SphereGrid != null && HeroRoster.Owns(_partyRoster, hero))
                {
                    return hero;
                }
            }
            return null;
        }

        /// <summary>
        /// The save as the tutorial rules see it. Reads Party.json for the hero's bank, so it runs on
        /// state changes only, never per frame.
        /// </summary>
        private TutorialProgress ReadTutorialProgress()
        {
            var progress = new TutorialProgress();
            if (_tutorial == null || !MetaProgressManager.HasInstance)
            {
                return progress;
            }

            var meta = MetaProgressManager.Instance;
            progress.Started = meta.TutorialStarted;
            progress.Finished = meta.TutorialFinished;
            if (!progress.Started || progress.Finished)
            {
                return progress;
            }

            var hub = Progress();
            var guide = _hub != null ? _hub.Find(GuideKey()) : null;
            bool guideStands = guide != null && BuildingOps.IsBuilt(guide, hub);
            // A missing guide lot reads as built, so its steps are skipped rather than waited on.
            progress.GuideBuilt = guide == null || guideStands;
            progress.CanAffordGuide = guide != null && BuildingOps.CanPlace(guide, hub) && CanPayFor(guide, hub);
            progress.FirstFloorCleared = guideStands || TutorialOps.FirstFloorCleared(
                RunKeyOf(_tutorial.FirstRun), hub.CompletedRunKeys,
                _runSaveData.RunKey, _runSaveData.CurrentLevelIndex);

            var hero = TutorialHero();
            if (hero != null)
            {
                var save = HeroRoster.GetHeroSave(hero);
                progress.HeroHasSpent = save.ActivatedNodes != null && save.ActivatedNodes.Count > 0;
                progress.HeroCanAffordNode = TutorialOps.GuidedNodeKey(
                    hero.SphereGrid, save.ActivatedNodes, save.CurrentXp) != null;
            }

            progress.GearFloorCleared = TutorialOps.LevelCleared(
                RunKeyOf(_tutorial.GearRunOrFirst), hub.CompletedRunKeys,
                _runSaveData.RunKey, _runSaveData.CurrentLevelIndex, _tutorial.GearLevelIndex);
            // Instance, not HasInstance (learning 1 in docs/TUTORIAL.md): the hub places no inventory.
            var inventory = InventoryManager.Instance;
            int bagGear = inventory.GetBagEquipment().Count;
            progress.HasGearToEquip = bagGear > 0;
            progress.AnyGearEquipped = inventory.GetAllEquipment().Count > bagGear;
            progress.HallRevisited = meta.TutorialHallRevisited;
            ReadBeltProgress(ref progress, hub);
            return progress;
        }

        /// <summary>The belt step's half of <see cref="ReadTutorialProgress"/>.</summary>
        private void ReadBeltProgress(ref TutorialProgress progress, HubProgress hub)
        {
            progress.BeltRunCleared = _tutorial.BeltRun == null || hub.HasCleared(RunKeyOf(_tutorial.BeltRun));

            var merchant = _hub != null ? _hub.Find(_tutorial.BeltBuildingKey) : null;
            progress.BeltBuildingBuilt = merchant == null || BuildingOps.IsBuilt(merchant, hub);
            progress.CanAffordBeltBuilding = merchant != null && BuildingOps.CanPlace(merchant, hub) && CanPayFor(merchant, hub);

            var belt = PotionBeltSO.Load();
            var healing = belt != null ? belt.Find(PotionBeltState.HealingKey) : null;
            if (healing != null)
            {
                int capacity = PotionBeltState.Capacity(healing);
                var step = PotionBeltOps.NextCapacity(healing, capacity);
                progress.BeltUpgraded = capacity > healing.BaseCapacity;
                progress.CanAffordBeltUpgrade = step != null && MerchantUI.CanPay(step);
            }

            var potion = belt != null ? belt.Find(_tutorial.BeltPotionKey) : null;
            progress.BeltPotionKnown = potion != null && PotionBeltState.Unlocked(potion);
            progress.BeltPotionPacked = potion != null && PotionBeltState.Loadout(belt).Contains(potion.Key);
        }

        /// <summary>
        /// A New Game: start the tutorial and go straight into its first floor. False — and the town
        /// shows as usual — when there is no tutorial asset or the save already had one.
        /// </summary>
        private bool TryBeginTutorial()
        {
            if (_tutorial == null || _tutorial.FirstRun == null || !MetaProgressManager.HasInstance)
            {
                return false;
            }
            var meta = MetaProgressManager.Instance;
            if (meta.TutorialStarted || meta.TutorialFinished)
            {
                return false;
            }

            meta.StartTutorial();
            RefreshTutorial();
            return _tutorialStep == TutorialStep.ClearFirstFloor && TryEnterTutorialRun();
        }

        /// <summary>Points the run save at the tutorial run (resuming it if it is already underway) and goes down.</summary>
        private bool TryEnterTutorialRun()
        {
            var run = _tutorial != null ? _tutorial.FirstRun : null;
            if (run == null || run.Levels.Count == 0)
            {
                return false;
            }

            var runKey = RunKeyOf(run);
            if (_runSaveData.RunKey != runKey)
            {
                _runSaveData = new RunSaveData { RunKey = runKey, CurrentLevelIndex = 0 };
                _fileHandler.Save(_runSaveData);
            }
            OnEnterDungeon();
            return true;
        }

        /// <summary>
        /// Re-reads the step and repaints everything it locks or points at. Run on every state change:
        /// arriving in town, opening a lot, a build, a grid selection, a node bought.
        /// </summary>
        private void RefreshTutorial()
        {
            _tutorialStep = TutorialOps.CurrentStep(ReadTutorialProgress());
            var step = _tutorialStep;
            var guideKey = GuidedLot();

            if (_town != null && _hub != null)
            {
                foreach (var building in _hub.Buildings)
                {
                    if (building == null)
                    {
                        continue;
                    }
                    _town.SetLotEnabled(building.SaveKey, TutorialOps.AllowsLot(step, building.SaveKey, guideKey));
                    _town.SetLotGuided(building.SaveKey, TutorialOps.GuidesLot(step, building.SaveKey, guideKey));
                }
            }

            SetEnabled(_roadButton, TutorialOps.AllowsRoad(step));
            SetClass(_roadButton, HubView.TutorialTargetClass, TutorialOps.GuidesRoad(step));
            SetEnabled(_menuButton, !TutorialOps.LocksTown(step));

            bool onGuideLot = _selectedLot != null && _selectedLot.SaveKey == guideKey;
            SetEnabled(_lotCloseButton, !onGuideLot || TutorialOps.AllowsLeaving(step));
            SetClass(_lotActionButton, HubView.TutorialTargetClass,
                onGuideLot && (step == TutorialStep.BuildHall || step == TutorialStep.BuildMerchant));
            SetClass(_lotEnterButton, HubView.TutorialTargetClass,
                onGuideLot && (step == TutorialStep.SpendXp || step == TutorialStep.EquipGear
                               || step == TutorialStep.RevisitHall || step == TutorialStep.UpgradeBelt));

            // Once the node is bought the only way on is back to town, so the grid's Back is what gets
            // pointed at. Keyed on the step alone: the class only shows while the grid does.
            SetClass(_root.Q<Button>("grid-close"), HubView.TutorialTargetClass, step == TutorialStep.TakeTheRoad);
            // The gear step's screen: shut until something is worn, then its Back is the way on.
            var inventoryClose = _root.Q<Button>("inventory-close");
            SetEnabled(inventoryClose, step != TutorialStep.EquipGear);
            SetClass(inventoryClose, HubView.TutorialTargetClass,
                step == TutorialStep.GoOn || step == TutorialStep.RevisitHall);

            // The belt step's screens work the same way: shut until the thing is done, then Back.
            SetClass(_root.Q<Button>("merchant-action"), HubView.TutorialTargetClass, step == TutorialStep.UpgradeBelt);
            var merchantClose = _root.Q<Button>("merchant-close");
            SetEnabled(merchantClose, step != TutorialStep.UpgradeBelt);
            SetClass(merchantClose, HubView.TutorialTargetClass, step == TutorialStep.EquipPotion);
            // The belt is packed on the level entry: its empty slot first, then Enter Dungeon.
            var emptySlot = _belt != null ? _belt.FirstEmptySlot() : null;
            foreach (var slot in _progressView.Query<Button>(className: "hub-entry__belt-slot").ToList())
            {
                SetClass(slot, HubView.TutorialTargetClass, step == TutorialStep.EquipPotion && slot == emptySlot);
            }
            SetEnabled(_enterButton, step != TutorialStep.EquipPotion);
            SetClass(_enterButton, HubView.TutorialTargetClass, step == TutorialStep.BeltReady);

            RefreshTutorialBanner();
        }

        /// <summary>The one line the tutorial is saying on the screen that is up, if any. Cheap: runs per frame.</summary>
        private void RefreshTutorialBanner()
        {
            if (_tutorialBanner == null || _tutorialText == null)
            {
                return;
            }

            var screen = CurrentTutorialScreen();
            var cue = TutorialOps.CueFor(_tutorialStep, screen,
                _sphereGrid != null && _sphereGrid.IsGuidedNodeSelected);
            // The grid window leaves only ~90px above it, and the full-size banner ran over its top
            // edge (playtest 2 finding 7): over the grid the banner is set smaller and tighter.
            bool compact = screen == TutorialScreen.Grid || screen == TutorialScreen.Inventory
                || screen == TutorialScreen.CampaignMap || screen == TutorialScreen.Merchant
                || screen == TutorialScreen.Campfire || screen == TutorialScreen.LevelEntry;
            if (_tutorialBanner.ClassListContains(TutorialCompactClass) != compact)
            {
                SetClass(_tutorialBanner, TutorialCompactClass, compact);
            }
            string text = _tutorial != null ? _tutorial.TextFor(cue) : string.Empty;
            if (screen == TutorialScreen.CampaignMap && !string.IsNullOrEmpty(_challengeWarning))
            {
                text = _challengeWarning;
            }
            else if (screen == TutorialScreen.CampaignMap && string.IsNullOrEmpty(text))
            {
                text = _revisitHint;
            }
            if (string.IsNullOrEmpty(text) && screen == TutorialScreen.Town)
            {
                text = TownHint();
            }
            if (string.IsNullOrEmpty(text) && screen == TutorialScreen.Town)
            {
                text = RecipeNudge();
            }
            bool nudging = TutorialOps.NudgeShows(_tutorialStep, cue, Time.unscaledTime, _tutorialNudgeUntil);
            if (nudging)
            {
                text = Loc.Format("tutorial.nudge", ("line", text));
            }
            if (_tutorialBanner.ClassListContains(TutorialNudgeClass) != nudging)
            {
                SetClass(_tutorialBanner, TutorialNudgeClass, nudging);
            }
            if (_tutorialText.text != text)
            {
                _tutorialText.text = text;
            }
            bool shown = !string.IsNullOrEmpty(text);
            if (IsShown(_tutorialBanner) != shown)
            {
                SetShown(_tutorialBanner, shown);
            }
        }

        /// <summary>The town's one line about a found recipe, until the Forge has been opened with one
        /// in the bags. Only this: where recipes come from stays for the player to discover.</summary>
        private string RecipeNudge()
        {
            var meta = MetaProgressManager.Instance;
            var inventory = InventoryManager.Instance;
            if (!meta.TutorialFinished || meta.RecipeNudgeDone
                || !CraftingOps.HasFoundRecipe(inventory.GetItems(), inventory.GetItemSO))
            {
                return string.Empty;
            }
            var forge = _hub != null ? _hub.Buildings.Find(b => b != null && b.Service == HubService.Forge) : null;
            return forge != null && BuildingOps.IsBuilt(forge, Progress())
                ? Loc.Get("hub.recipe-nudge.forge")
                : Loc.Get("hub.recipe-nudge.no-forge");
        }

        private TutorialScreen CurrentTutorialScreen()
        {
            if (IsShown(_gridView))
            {
                return TutorialScreen.Grid;
            }
            if (IsShown(_inventoryView))
            {
                return TutorialScreen.Inventory;
            }
            if (IsShown(_campaignView))
            {
                return TutorialScreen.CampaignMap;
            }
            if (IsShown(_merchantView))
            {
                return TutorialScreen.Merchant;
            }
            if (IsShown(_partyView))
            {
                return TutorialScreen.Campfire;
            }
            if (IsShown(_progressView))
            {
                return TutorialScreen.LevelEntry;
            }
            if (IsShown(_lotView))
            {
                return _selectedLot != null && _selectedLot.SaveKey == GuidedLot()
                    ? TutorialScreen.GuideLot
                    : TutorialScreen.Other;
            }
            return IsTownActive() ? TutorialScreen.Town : TutorialScreen.Other;
        }

        /// <summary>
        /// The map was just opened: if a challenge run is open and the save was never warned, say so
        /// on this visit (the banner reads <see cref="_challengeWarning"/>) and write the warning down,
        /// so it is said once. "{run}" in the line becomes the run's name.
        /// </summary>
        private void WarnOfChallengeOnce()
        {
            _challengeWarning = string.Empty;
            if (_tutorial == null || _campaignMap == null || !MetaProgressManager.HasInstance)
            {
                return;
            }
            var meta = MetaProgressManager.Instance;
            var run = TutorialOps.ChallengeToWarnOf(meta.ChallengeWarned, _campaignMap.States);
            string line = _tutorial.TextFor(TutorialCue.ChallengeAhead);
            if (run == null || string.IsNullOrEmpty(line))
            {
                return;
            }
            _challengeWarning = line.Replace("{run}", CampaignOps.DisplayNameOf(run));
            meta.MarkChallengeWarned();
        }

        /// <summary>
        /// The map was just opened: the first time it offers a cleared level to play again, say what a
        /// revisit is (the Fear picker, Essence) for this visit, and write it down. Waits a visit when the
        /// challenge warning has the banner, and until the tutorial is over.
        /// </summary>
        private void HintRevisitOnce()
        {
            _revisitHint = string.Empty;
            if (_tutorial == null || _campaignMap == null || !MetaProgressManager.HasInstance
                || !string.IsNullOrEmpty(_challengeWarning))
            {
                return;
            }
            var meta = MetaProgressManager.Instance;
            if (!meta.TutorialFinished || meta.HasSeenHint(TutorialCue.RevisitAndFear)
                || !TutorialHints.OffersRevisit(_campaignMap.States))
            {
                return;
            }
            string line = _tutorial.TextFor(TutorialCue.RevisitAndFear);
            if (string.IsNullOrEmpty(line))
            {
                return;
            }
            _revisitHint = line;
            meta.MarkHintSeen(TutorialCue.RevisitAndFear);
        }

        /// <summary>
        /// The town's first-time line, checked once a visit: the first time more heroes are owned than
        /// the party takes down, say that the campfire chooses who goes and that XP goes only to them.
        /// Kept for the rest of the visit once said.
        /// </summary>
        private string TownHint()
        {
            if (_townHintChecked)
            {
                return _townHint;
            }
            _townHintChecked = true;
            var meta = MetaProgressManager.Instance;
            if (_tutorial == null || _partyRoster == null || !meta.TutorialFinished
                || meta.HasSeenHint(TutorialCue.PartyFull))
            {
                return _townHint;
            }
            int owned = HeroRoster.GetOwnedKeys(_partyRoster).Count;
            string line = _tutorial.TextFor(TutorialCue.PartyFull);
            if (!TutorialHints.PartyIsFull(owned, meta.GetPartyCap()) || string.IsNullOrEmpty(line))
            {
                return _townHint;
            }
            _townHint = line;
            meta.MarkHintSeen(TutorialCue.PartyFull);
            return _townHint;
        }

        /// <summary>
        /// The grid was left. During the return to the hall that is the whole step - nothing had to be
        /// bought - so it is written down and the town opens.
        /// </summary>
        private void OnGridClosed()
        {
            if (_tutorialStep == TutorialStep.RevisitHall && MetaProgressManager.HasInstance)
            {
                MetaProgressManager.Instance.MarkTutorialHallRevisited();
            }
            ShowTown();
        }

        /// <summary>
        /// The hero the return to the hall opens on: the first owned hero with a grid who is not
        /// <see cref="TutorialHero"/> - the Paladin, rescued on floor 1. Null leaves the grid's own choice.
        /// </summary>
        private HeroSO SecondTutorialHero()
        {
            var first = TutorialHero();
            foreach (var hero in HeroRoster.GetOwnedHeroes(_partyRoster))
            {
                if (hero != null && hero != first && hero.SphereGrid != null)
                {
                    return hero;
                }
            }
            return null;
        }

        /// <summary>A belt step was bought at the Merchant. If that closed the guided step, the screen is handed back.</summary>
        private void OnBeltBought()
        {
            RefreshTutorial();
            if (_tutorialStep != TutorialStep.UpgradeBelt)
            {
                _merchant.ClearGuide();
            }
        }

        /// <summary>A node was bought on the grid. If that closed the guided step, the screen is handed back.</summary>
        private void OnGridNodeActivated(string nodeKey)
        {
            RefreshTutorial();
            if (_tutorialStep != TutorialStep.SpendXp && _sphereGrid.IsGuiding)
            {
                _sphereGrid.ClearGuide();
                RefreshTutorial();
            }
        }

        private static void SetEnabled(VisualElement element, bool enabled)
        {
            if (element != null && element.enabledSelf != enabled)
            {
                element.SetEnabled(enabled);
            }
        }

        // ============================================================
        //  SERVICES
        // ============================================================

        private void OnVisitMerchant()
        {
            _merchantOpenedFromProgress = false;
            CoverTown();
            SetShown(_lotView, false);
            _merchant.Show();
            if (_tutorialStep == TutorialStep.UpgradeBelt)
            {
                _merchant.GuideBelt(PotionBeltState.HealingKey);
            }
            RefreshTutorial();
            ResetKeyboardNavigation();
        }

        private void OnVisitSphereGrid()
        {
            CoverTown();
            SetShown(_lotView, false);

            RefreshTutorial();
            if (_tutorialStep == TutorialStep.RevisitHall)
            {
                // Back after the gear step: open on the hero the tutorial has not walked through yet.
                _sphereGrid.PreferredHero = SecondTutorialHero();
            }
            var hero = _tutorialStep == TutorialStep.SpendXp ? TutorialHero() : null;
            if (hero != null)
            {
                var save = HeroRoster.GetHeroSave(hero);
                _sphereGrid.SetGuide(hero, TutorialOps.GuidedNodeKey(hero.SphereGrid, save.ActivatedNodes, save.CurrentXp));
            }
            else
            {
                _sphereGrid.ClearGuide();
            }
            _sphereGrid.Show();
            RefreshTutorial();
        }

        private void OnVisitParty()
        {
            _partyOpenedFromProgress = false;
            CoverTown();
            SetShown(_lotView, false);
            _partySelect.Show(PartyLockedReason());
            ResetKeyboardNavigation();
        }

        /// <summary>
        /// The level-entry screen's way to the Merchant's potions (playtest 2026-11-28 finding 5): only
        /// once it stands, and not while the tutorial runs, whose Merchant step comes from the town.
        /// </summary>
        private bool CanVisitMerchantFromProgress()
        {
            if (!MetaProgressManager.Instance.TutorialFinished || _hub == null)
            {
                return false;
            }
            var merchant = _hub.Find(HubService.Merchant);
            return merchant != null && BuildingOps.IsBuilt(merchant, Progress());
        }

        private void OnMerchantFromProgress()
        {
            _merchantOpenedFromProgress = true;
            SetShown(_progressView, false);
            CoverTown();
            _merchant.ShowPotions();
            ResetKeyboardNavigation();
        }

        /// <summary>Back out of the Merchant: to the level entry if it was opened from there, else the town.</summary>
        private void OnMerchantClosed()
        {
            if (_merchantOpenedFromProgress)
            {
                _merchantOpenedFromProgress = false;
                SetShown(_merchantView, false);
                ShowRunProgressPanel();
                return;
            }
            ShowTown();
        }

        private void OnChangePartyFromProgress()
        {
            _partyOpenedFromProgress = true;
            SetShown(_progressView, false);
            _partySelect.Show(PartyLockedReason());
            ResetKeyboardNavigation();
        }

        /// <summary>
        /// Why the lineup cannot change, or null when it can: once a run's first floor is entered the
        /// party is set until the run is cleared or lost (<see cref="CampaignOps.LocksParty"/>).
        /// </summary>
        private string PartyLockedReason()
        {
            if (!CampaignOps.LocksParty(_runSaveData))
            {
                return null;
            }
            return Loc.Format("hub.party.locked-reason", ("run", CampaignOps.DisplayNameOf(ActiveRunDefinition())));
        }

        /// <summary>
        /// Back out of party select. Returning to the run-progress screen re-renders it, so the lineup
        /// line reflects whatever was just changed.
        /// </summary>
        private void OnPartyClosed()
        {
            if (_partyOpenedFromProgress)
            {
                ShowRunProgressPanel();
                return;
            }
            ShowTown();
        }

        private void OnVisitForge()
        {
            CoverTown();
            SetShown(_lotView, false);
            _forge.Show();
            var inventory = InventoryManager.Instance;
            if (CraftingOps.HasFoundRecipe(inventory.GetItems(), inventory.GetItemSO))
            {
                MetaProgressManager.Instance.MarkRecipeNudgeDone();
            }
            ResetKeyboardNavigation();
        }

        private void OnVisitBestiary()
        {
            CoverTown();
            SetShown(_lotView, false);
            _bestiary.Show();
        }

        private void OnVisitTavern()
        {
            CoverTown();
            SetShown(_lotView, false);
            _tavern.Show();
        }

        /// <summary>A quest on the board not yet taken, or one done and waiting to be collected.</summary>
        private static bool TavernHasNews()
        {
            return Assets.Scripts.Hub.Quests.QuestOps.HasNews(
                Assets.Scripts.Hub.Quests.QuestRewards.LoadBoard(), Assets.Scripts.Hub.Quests.QuestRewards.Pool());
        }

        private void OnVisitInventory()
        {
            CoverTown();
            SetShown(_lotView, false);
            _inventory.Show();
        }

        /// <summary>The Forge's Equip: the Storehouse opens on the crafted piece, cursor on it. The
        /// Forge has already closed itself without going back to the town, so the town stays covered.</summary>
        private void OnForgeEquip(ItemSO item)
        {
            CoverTown();
            SetShown(_lotView, false);
            _inventory.ShowFor(item);
            ResetKeyboardNavigation();
        }

        private void OnBack()
        {
            ShowTown();
        }

        private void OnRunCompleteReturn()
        {
            ShowTown();
        }

        /// <summary>
        /// Back to the title screen — the only route out of the hub, and where Options lives. Nothing
        /// is lost by leaving: every manager here reloads from disk, and progress is written as it
        /// happens rather than on exit.
        /// </summary>
        private void OnLeaveToMainMenu()
        {
            SceneManager.LoadScene("MenuScene");
        }

        private static void SetShown(VisualElement element, bool shown)
        {
            if (element != null)
            {
                element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private static bool IsShown(VisualElement element)
        {
            return element != null && element.resolvedStyle.display != DisplayStyle.None;
        }
    }
}
