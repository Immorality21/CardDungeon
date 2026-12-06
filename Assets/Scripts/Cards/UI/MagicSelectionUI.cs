using System;
using System.Collections.Generic;
using Assets.Scripts.Combat;
using Assets.Scripts.Dungeon;
using Assets.Scripts.Enemies;
using Assets.Scripts.Enemies.UI;
using Assets.Scripts.Heroes;
using Assets.Scripts.Items;
using Assets.Scripts.Progression;
using Assets.Scripts.Rooms;
using Assets.Scripts.UnitStats;
using UnityEngine;
using UnityEngine.UIElements;
using ImmoralityGaming.Localization;

namespace Assets.Scripts.Cards.UI
{
    /// <summary>
    /// In-combat selection UI for the magic/item commands, built on UI Toolkit.
    /// Three compact windows: a "list" window (equipped magic slots, or the party's consumables),
    /// a "target" window (pick a combat unit), and the "inspect" page - everything the party has
    /// learned about one enemy.
    /// Driven entirely by CombatManager events. Rows are built as VisualElements.
    ///
    /// Inspect is the odd one out: every other flow here ends in a Submit that spends the hero's
    /// turn, while Inspect submits nothing and hands the turn straight back.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MagicSelectionUI : MonoBehaviour
    {
        private enum SelectionMode
        {
            Idle,
            Cast,
            AttackTarget,
            ItemChoice,
            ItemTarget,
            InspectTarget,
            InspectDetail,
            SummonChoice,
            SummonAbilityTarget,

            // Life Tap (a RestoreCharge ability): which of the target's abilities gets charges back.
            ChargeChoice,

            // The Ultra command: which Ultra to use (always a list, even of one).
            UltraChoice,

            // An Ultra that takes a target: which ally is given (Sacrifice), mended or revived.
            UltraTarget,

            // A summon aimed at one ally or one fallen ally: which one.
            SummonTarget
        }

        [SerializeField] private UIDocument _document;

        // Cached visual elements (queried from the UIDocument on first use).
        private VisualElement _root;
        private VisualElement _listPanel;
        private VisualElement _targetPanel;
        private Label _listTitle;
        private Label _listDesc;
        private Label _targetDesc;
        private Label _targetPrompt;
        private ScrollView _listScroll;
        private ScrollView _targetScroll;
        private Button _listBack;
        private Button _targetBack;
        private VisualElement _inspectPanel;
        private VisualElement _inspectPortrait;
        private Label _inspectName;
        private Label _inspectHealth;
        private ScrollView _inspectBody;
        private VisualElement _inspectLeft;
        private VisualElement _inspectRight;
        private Button _inspectClose;
        private Label _inspectLearn;
        private bool _refsReady;

        private ICombatUnit _currentHero;
        private SelectionMode _mode = SelectionMode.Idle;

        private int _selectedSlotIndex;
        private MagicSO _selectedMagic;
        private ItemSO _selectedItem;
        private MagicSO _selectedSummonAbility;

        // The Ultra list as it was opened, and the Ultra whose target is being picked, so Back from the
        // target list returns to the list.
        private List<UltraSO> _ultraList;
        private UltraSO _selectedUltra;

        // The ability list was opened by MultiCast (the Mage's Ultra): the cast it submits repeats.
        private bool _multiCast;

        // The summon list on screen, and the summon waiting for its one ally (or fallen ally) to be picked.
        private List<SummonSlot> _summonList;
        private SummonSlot _selectedSummon;

        // The unit a RestoreCharge ability is refilling, while the player picks which ability.
        private ICombatUnit _chargeTarget;

        // Whether the charge picker was reached through the ally picker, so Back steps to it.
        private bool _chargeFromAllyPicker;

        // Enemies offered to the last Inspect, so closing a page can step back to the picker rather
        // than all the way out - comparing two enemies is the main reason to open it twice.
        private List<ICombatUnit> _inspectTargets;

        // Cursor-driven keyboard navigation over the currently shown selectable rows.
        private readonly List<Button> _navRows = new List<Button>();
        private readonly List<Label> _navCursors = new List<Label>();
        private readonly List<Action> _navActions = new List<Action>();
        private readonly List<string> _navDescriptions = new List<string>();
        private int _navSelected = -1;

        private void OnEnable()
        {
            EnsureRefs();
            CombatManager.Instance.OnMagicSlotsRequested += ShowSlotListForCast;
            CombatManager.Instance.OnAttackTargetRequested += ShowAttackTargets;
            CombatManager.Instance.OnItemListRequested += ShowItemList;
            CombatManager.Instance.OnInspectTargetRequested += ShowInspectTargets;
            CombatManager.Instance.OnSummonListRequested += ShowSummonList;
            CombatManager.Instance.OnUltraListRequested += ShowUltraList;
            CombatManager.Instance.OnSummonAbilityTargetRequested += ShowSummonAbilityTargets;
            CombatManager.Instance.OnHeroTurnStarted += OnHeroTurnStarted;
            CombatManager.Instance.OnCombatEnded += OnCombatEnded;
        }

        private void OnDisable()
        {
            if (CombatManager.HasInstance)
            {
                CombatManager.Instance.OnMagicSlotsRequested -= ShowSlotListForCast;
                CombatManager.Instance.OnAttackTargetRequested -= ShowAttackTargets;
                CombatManager.Instance.OnItemListRequested -= ShowItemList;
                CombatManager.Instance.OnInspectTargetRequested -= ShowInspectTargets;
                CombatManager.Instance.OnSummonListRequested -= ShowSummonList;
                CombatManager.Instance.OnUltraListRequested -= ShowUltraList;
                CombatManager.Instance.OnSummonAbilityTargetRequested -= ShowSummonAbilityTargets;
                CombatManager.Instance.OnHeroTurnStarted -= OnHeroTurnStarted;
                CombatManager.Instance.OnCombatEnded -= OnCombatEnded;
            }
        }

        /// <summary>
        /// Resolves and caches visual elements. UIDocument builds its tree in its own
        /// OnEnable, whose order relative to this component isn't guaranteed, so we query
        /// lazily and tolerate a not-yet-ready document.
        /// </summary>
        private bool EnsureRefs()
        {
            if (_refsReady)
            {
                return true;
            }

            if (_document == null)
            {
                _document = GetComponent<UIDocument>();
            }

            var root = _document != null ? _document.rootVisualElement : null;
            if (root == null)
            {
                return false;
            }

            // UXML texts are keys (#ui...); turn them into words once, as the tree is first bound.

            global::ImmoralityGaming.Localization.Loc.Localize(root);

            global::ImmoralityGaming.Menu.HoverTips.Attach(root);
            _root = root;
            // Only focusable while a picker is open (set in BeginNavigation) — otherwise this
            // idle panel root would steal keyboard focus from the command menu's arrow nav.
            _root.focusable = false;
            // Own the arrow/submit/cancel input so keyboard focus stays on the root instead of
            // UI Toolkit's default focus navigation stealing it (which killed arrows after one press).
            _root.RegisterCallback<KeyDownEvent>(OnKeyDown);
            _root.RegisterCallback<NavigationMoveEvent>(OnNavMove);
            _root.RegisterCallback<NavigationSubmitEvent>(OnNavSubmit);
            _root.RegisterCallback<NavigationCancelEvent>(OnNavCancel);
            // See PanelKeyboard.HoldFocus: arrows and clicks otherwise move focus off the picker (playtest 4 finding 35).
            global::ImmoralityGaming.Menu.PanelKeyboard.HoldFocus(root);

            _listPanel = root.Q<VisualElement>("magic-list-panel");
            _targetPanel = root.Q<VisualElement>("target-panel");
            _listTitle = root.Q<Label>("list-title");
            _listDesc = root.Q<Label>("list-desc");
            _targetDesc = root.Q<Label>("target-desc");
            _targetPrompt = root.Q<Label>("target-prompt");
            _listScroll = root.Q<ScrollView>("list-scroll");
            _listScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _targetScroll = root.Q<ScrollView>("target-scroll");
            _listBack = root.Q<Button>("list-back");
            _targetBack = root.Q<Button>("target-back");

            _inspectPanel = root.Q<VisualElement>("inspect-panel");
            _inspectPortrait = root.Q<VisualElement>("inspect-portrait");
            _inspectName = root.Q<Label>("inspect-name");
            _inspectHealth = root.Q<Label>("inspect-health");
            _inspectBody = root.Q<ScrollView>("inspect-body");
            _inspectLeft = root.Q<VisualElement>("inspect-col-left");
            _inspectRight = root.Q<VisualElement>("inspect-col-right");
            _inspectClose = root.Q<Button>("inspect-close");
            _inspectLearn = root.Q<Label>("inspect-learn");
            if (_inspectBody != null)
            {
                _inspectBody.focusable = false;
            }
            if (_inspectClose != null)
            {
                _inspectClose.focusable = false;
                _inspectClose.clicked += OnInspectBack;
            }

            // ScrollViews are focusable by default and would grab focus on the first arrow key.
            if (_listScroll != null)
            {
                _listScroll.focusable = false;
            }
            if (_targetScroll != null)
            {
                _targetScroll.focusable = false;
            }

            // Keep keyboard focus on the panel root (not individual buttons) so our cursor nav
            // owns the arrow keys instead of UI Toolkit's default focus navigation.
            if (_listBack != null)
            {
                _listBack.focusable = false;
                _listBack.clicked += OnListBack;
            }
            if (_targetBack != null)
            {
                _targetBack.focusable = false;
                _targetBack.clicked += OnTargetBack;
            }

            HidePanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);

            _refsReady = _listPanel != null && _targetPanel != null;
            return _refsReady;
        }

        // ============================================================
        //  CAST FLOW
        // ============================================================

        private void ShowSlotListForCast(ICombatUnit hero, List<MagicSlot> slots)
        {
            if (!EnsureRefs())
            {
                return;
            }

            _currentHero = hero;
            _mode = SelectionMode.Cast;
            _multiCast = false;
            _selectedMagic = null;
            _listTitle.text = Loc.Get("abilities.menu.title-ability");
            PopulateSlotRows(slots);
        }

        /// <summary>MultiCast: the hero's run slots, and what is picked is cast once more per point of Focus.</summary>
        private void ShowMultiCastList()
        {
            var hero = _currentHero as Hero;
            if (hero == null || !DungeonManager.HasInstance || DungeonManager.Instance.MagicState == null)
            {
                return;
            }
            _mode = SelectionMode.Cast;
            _multiCast = true;
            _selectedMagic = null;
            _listTitle.text = SlotListTitle();
            PopulateSlotRows(DungeonManager.Instance.MagicState.GetSlots(hero.HeroKey));
        }

        /// <summary>"Ability", or what a MultiCast will do ("Triple-cast").</summary>
        private string SlotListTitle()
        {
            return _multiCast
                ? Combat.FocusOps.CastName(CombatManager.Instance.FocusOf(_currentHero))
                : Loc.Get("abilities.menu.title-ability");
        }

        private void PopulateSlotRows(List<MagicSlot> slots)
        {
            _listScroll.Clear();
            ClearNav();

            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                // An empty slot is not a choice: listing "(empty)" only made the picker taller.
                if (slot.IsEmpty)
                {
                    continue;
                }
                // A MultiCast is free, so an empty slot still casts; a cloak does not stack, so it does not.
                bool selectable = _multiCast ? UltraOps.Repeats(slot.Magic) : slot.CanCast;

                string name = slot.IsEmpty ? Loc.Get("abilities.menu.empty-slot") : slot.Magic.DisplayName;
                string meta = slot.IsEmpty ? "" : slot.Unlimited ? Loc.Get("abilities.menu.unlimited") : Loc.Format("abilities.menu.charges", ("charges", slot.Charges), ("max", slot.MaxCharges));
                Sprite icon = slot.IsEmpty ? null : slot.Magic.Icon;

                // A spell with a health cost shows its price and is refused when the caster cannot
                // pay it and stay standing — the same treatment a slot with no charges gets. The cost
                // is deterministic, so the number shown here is the number that will be charged.
                if (_mode == SelectionMode.Cast && !slot.IsEmpty)
                {
                    int healthCost = SpellPower.TotalHealthCost(slot.Magic, _currentHero, 0);
                    if (healthCost > 0)
                    {
                        meta = Loc.Format("abilities.menu.meta-health-cost", ("meta", meta), ("cost", healthCost));
                        if (!SpellPower.CanAfford(slot.Magic, _currentHero, 0))
                        {
                            selectable = false;
                        }
                    }

                    // A Revive with nobody down has nothing to do.
                    if (slot.Magic.TargetType == MagicTargetType.FallenAlly
                        && CombatManager.Instance.GetFallenHeroes().Count == 0)
                    {
                        selectable = false;
                        meta = Loc.Format("abilities.menu.meta-nobody-fallen", ("meta", meta));
                    }

                    // A Life Tap with nothing spent to refill would charge its price for nothing.
                    if (slot.Magic.HasEffectType(SpellEffectType.RestoreCharge)
                        && ChargeTargets(slot.Magic, i).Count == 0)
                    {
                        selectable = false;
                        meta = Loc.Format("abilities.menu.meta-nothing-spent", ("meta", meta));
                    }
                }

                if (_multiCast && !UltraOps.Repeats(slot.Magic))
                {
                    meta = Loc.Format("abilities.menu.meta-no-stack", ("meta", meta));
                }
                else if (_multiCast)
                {
                    // A MultiCast costs no charge and casts from an empty slot too (owner, 2026-10-31):
                    // say so beside the count, or "0/2" on a castable row reads as a bug (playtest 4
                    // finding 7).
                    meta = Loc.Format("abilities.menu.meta-free", ("meta", meta));
                }

                int captured = i;
                var slotRef = slot;
                _listScroll.Add(CreateRow(icon, name, meta, selectable, () => OnSlotSelected(captured, slotRef),
                    DescribeSlot(slot)));
            }

            ShowPanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            BeginNavigation();
        }

        private void OnSlotSelected(int slotIndex, MagicSlot slot)
        {
            _selectedSlotIndex = slotIndex;
            _selectedMagic = slot.Magic;

            // A restore aimed at one unit asks which ability gets the charges back.
            bool restores = slot.Magic.HasEffectType(SpellEffectType.RestoreCharge);
            if (restores && slot.Magic.TargetType == MagicTargetType.Self)
            {
                ShowChargeChoice(_currentHero, fromAllyPicker: false);
                return;
            }
            if (restores && slot.Magic.TargetType == MagicTargetType.SingleAlly)
            {
                var allies = ChargeTargets(slot.Magic, slotIndex);
                if (allies.Count == 1)
                {
                    ShowChargeChoice(allies[0], fromAllyPicker: false);
                    return;
                }
                PopulateTargetRows(allies, Loc.Get("abilities.menu.prompt-ally"));
                return;
            }

            switch (slot.Magic.TargetType)
            {
                case MagicTargetType.Self:
                    SubmitCast(new List<ICombatUnit> { _currentHero });
                    return;
                case MagicTargetType.AllEnemies:
                    SubmitCast(CombatManager.Instance.GetTargetableEnemies());
                    return;
                case MagicTargetType.AllAllies:
                    SubmitCast(CombatManager.Instance.GetAliveHeroes(GameManager.Instance.Party));
                    return;
                default:
                    ShowCastTargetSelection(slot.Magic.TargetType);
                    return;
            }
        }

        private void ShowCastTargetSelection(MagicTargetType targetType)
        {
            List<ICombatUnit> targets;
            string prompt;
            if (targetType == MagicTargetType.SingleEnemy)
            {
                targets = CombatManager.Instance.GetTargetableEnemies();
                prompt = Loc.Get("abilities.menu.prompt-enemy");
            }
            else if (targetType == MagicTargetType.FallenAlly)
            {
                targets = CombatManager.Instance.GetFallenHeroes();
                prompt = Loc.Get("abilities.menu.prompt-fallen");
            }
            else
            {
                targets = CombatManager.Instance.GetAliveHeroes(GameManager.Instance.Party);
                prompt = Loc.Get("abilities.menu.prompt-ally");
            }

            // Only one valid target — cast straight at it, no picker.
            if (targets.Count == 1)
            {
                SubmitCast(new List<ICombatUnit> { targets[0] });
                return;
            }
            PopulateTargetRows(targets, prompt);
        }

        private void SubmitCast(List<ICombatUnit> targets, int chargeSlot = SpellcastAction.AnyChargeSlot)
        {
            _mode = SelectionMode.Idle;
            HidePanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            ReleaseFocus();
            bool multiCast = _multiCast;
            _multiCast = false;
            CombatManager.Instance.SubmitCastAction(_selectedMagic, _selectedSlotIndex, _currentHero, targets, chargeSlot, multiCast);
        }

        // ============================================================
        //  LIFE TAP (which ability gets its charges back)
        // ============================================================

        /// <summary>The run's slots for a hero, or none for anything that carries no abilities.</summary>
        private static List<MagicSlot> SlotsOf(ICombatUnit unit)
        {
            var hero = unit as Hero;
            if (hero == null || !DungeonManager.HasInstance || DungeonManager.Instance.MagicState == null)
            {
                return new List<MagicSlot>();
            }
            return DungeonManager.Instance.MagicState.GetSlots(hero.HeroKey);
        }

        /// <summary>The slot of <paramref name="target"/>'s that the cast itself comes out of, which a
        /// restore must not offer - a Life Tap refilling itself is a free cast.</summary>
        private int ExcludedSlotFor(ICombatUnit target, int castSlot)
        {
            return ReferenceEquals(target, _currentHero) ? castSlot : -1;
        }

        /// <summary>Who a restore cast from <paramref name="castSlot"/> could actually help: the
        /// caster or the living allies, depending on its target type, with something spent.</summary>
        private List<ICombatUnit> ChargeTargets(MagicSO magic, int castSlot)
        {
            var candidates = magic.TargetType == MagicTargetType.Self
                ? new List<ICombatUnit> { _currentHero }
                : CombatManager.Instance.GetAliveHeroes(GameManager.Instance.Party);
            return candidates.FindAll(unit =>
                EquippedMagicState.RestorableSlots(SlotsOf(unit), ExcludedSlotFor(unit, castSlot)).Count > 0);
        }

        private void ShowChargeChoice(ICombatUnit target, bool fromAllyPicker)
        {
            _chargeFromAllyPicker = fromAllyPicker;
            var slots = SlotsOf(target);
            var restorable = EquippedMagicState.RestorableSlots(slots, ExcludedSlotFor(target, _selectedSlotIndex));
            if (restorable.Count == 1)
            {
                SubmitCast(new List<ICombatUnit> { target }, restorable[0]);
                return;
            }

            _chargeTarget = target;
            _mode = SelectionMode.ChargeChoice;
            _listTitle.text = ReferenceEquals(target, _currentHero)
                ? Loc.Get("abilities.menu.restore-which")
                : Loc.Format("abilities.menu.restore-whose", ("name", target.DisplayName));
            _listScroll.Clear();
            ClearNav();
            foreach (int index in restorable)
            {
                var slot = slots[index];
                int captured = index;
                _listScroll.Add(CreateRow(slot.Magic.Icon, slot.Magic.DisplayName, Loc.Format("abilities.menu.charges", ("charges", slot.Charges), ("max", slot.MaxCharges)),
                    true, () => SubmitCast(new List<ICombatUnit> { _chargeTarget }, captured), DescribeSlot(slot)));
            }
            ShowPanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            BeginNavigation();
        }

        // ============================================================
        //  ATTACK TARGETING
        // ============================================================

        private void ShowAttackTargets(ICombatUnit hero, List<ICombatUnit> enemies)
        {
            if (!EnsureRefs())
            {
                return;
            }

            _currentHero = hero;
            _mode = SelectionMode.AttackTarget;
            PopulateTargetRows(enemies, Loc.Get("abilities.menu.prompt-attack"));
        }

        // ============================================================
        //  SUMMONS
        // ============================================================

        /// <summary>
        /// The summon picker. The Summon command always opens it, even for a hero who knows one
        /// (owner's call, like FFX): every summon they know is listed with its charges, spent ones
        /// greyed, and the footer says what it does before a run's charge is spent.
        /// </summary>
        private void ShowSummonList(ICombatUnit hero, List<SummonSlot> summons)
        {
            if (!EnsureRefs())
            {
                return;
            }

            _currentHero = hero;
            _summonList = summons;
            _mode = SelectionMode.SummonChoice;
            _listTitle.text = Loc.Get("abilities.menu.title-summon");
            _listScroll.Clear();
            ClearNav();

            foreach (var slot in summons)
            {
                if (slot == null || slot.Summon == null)
                {
                    continue;
                }
                var captured = slot;
                string meta = Loc.Format("abilities.menu.charges", ("charges", slot.Charges), ("max", slot.MaxCharges));
                int bloodPrice = SummonOps.HealthCost(slot.Summon, hero);
                bool affordable = SummonOps.CanAfford(slot.Summon, hero);
                if (bloodPrice > 0)
                {
                    meta = Loc.Format("abilities.menu.meta-health-cost", ("meta", meta), ("cost", bloodPrice));
                }
                // A summon aimed at one ally needs one to aim at - a revive with nobody down is dimmed.
                bool hasTarget = !SummonOps.NeedsTarget(slot.Summon) || SummonCandidates(slot.Summon).Count > 0;
                if (!hasTarget)
                {
                    meta = Loc.Format("abilities.menu.meta-nobody-fallen", ("meta", meta));
                }
                _listScroll.Add(CreateRow(slot.Summon.Sprite, slot.Summon.Label, meta, slot.CanUse && affordable && hasTarget,
                    () => SubmitSummon(captured), SummonOps.Describe(slot.Summon, slot.Grant)));
            }

            ShowPanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            BeginNavigation();
        }

        /// <summary>
        /// The Ultra list. Opened only with a full gauge, so every row is usable; it is a list even
        /// for one Ultra so the player reads what it does - the footer - before the gauge is spent.
        /// </summary>
        private void ShowUltraList(ICombatUnit hero, List<UltraSO> ultras)
        {
            if (!EnsureRefs())
            {
                return;
            }

            _currentHero = hero;
            _ultraList = ultras;
            _mode = SelectionMode.UltraChoice;
            _listTitle.text = Loc.Get("abilities.menu.title-ultra");
            _listScroll.Clear();
            ClearNav();

            foreach (var ultra in ultras)
            {
                if (ultra == null)
                {
                    continue;
                }
                var captured = ultra;
                Sprite icon = ultra.FormFrames != null && ultra.FormFrames.Length > 0 ? ultra.FormFrames[0] : null;
                // With the hero as the caster, so a Strike's numbers include their stats.
                // What it does only - no flavour text in combat.
                string description = UltraOps.Describe(ultra, hero);
                // A Sacrifice with no one it may take (the last hero cannot be given), or a revive with
                // nobody down, is listed, dimmed.
                bool usable = CombatManager.Instance.CanUseUltra(hero, ultra);
                int focus = CombatManager.Instance.FocusOf(hero);
                string ready = UltraOps.IsMultiCast(ultra) ? Loc.Format("abilities.menu.ultra-casts", ("casts", Combat.FocusOps.Casts(focus))) : Loc.Get("abilities.menu.ultra-ready");
                _listScroll.Add(CreateRow(icon, ultra.Label, usable ? ready : BlockedReason(hero, ultra), usable,
                    () => OnUltraChosen(captured), description));
            }

            ShowPanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            BeginNavigation();
        }

        /// <summary>Why an Ultra in the list is dimmed: not ready yet, or nothing to use it on.</summary>
        private static string BlockedReason(ICombatUnit hero, UltraSO ultra)
        {
            int focus = CombatManager.Instance.FocusOf(hero);
            if (!UltraOps.IsReady(ultra, CombatManager.Instance.UltraGauge(hero), focus))
            {
                return UltraOps.IsMultiCast(ultra) ? Loc.Get("abilities.menu.ultra-no-focus") : Loc.Get("abilities.menu.ultra-not-ready");
            }
            if (UltraOps.IsMultiCast(ultra))
            {
                return Loc.Get("abilities.menu.ultra-nothing-to-cast");
            }
            return ultra.Kind == UltraKind.Sacrifice ? Loc.Get("abilities.menu.ultra-no-one-to-give") : Loc.Get("abilities.menu.ultra-nobody-fallen");
        }

        /// <summary>An Ultra that takes a target (a Sacrifice) asks for it; MultiCast opens the ability list;
        /// anything else is used at once.</summary>
        private void OnUltraChosen(UltraSO ultra)
        {
            if (UltraOps.IsMultiCast(ultra))
            {
                ShowMultiCastList();
                return;
            }
            if (!UltraOps.NeedsTarget(ultra))
            {
                SubmitUltra(ultra);
                return;
            }
            _selectedUltra = ultra;
            _mode = SelectionMode.UltraTarget;
            PopulateTargetRows(CombatManager.Instance.UltraTargets(ultra, _currentHero), TargetPrompt(ultra));
        }

        /// <summary>What the target picker asks for an Ultra or summon aimed at one of the party.</summary>
        private static string TargetPrompt(UltraSO ultra)
        {
            if (ultra != null && ultra.Kind == UltraKind.Sacrifice)
            {
                return Loc.Get("abilities.menu.prompt-sacrifice");
            }
            return ultra != null ? AllyPrompt(ultra.TargetType) : Loc.Get("abilities.menu.prompt-ally");
        }

        private static string AllyPrompt(MagicTargetType type)
        {
            return type == MagicTargetType.FallenAlly ? Loc.Get("abilities.menu.prompt-revive") : Loc.Get("abilities.menu.prompt-ally");
        }

        private void SubmitUltra(UltraSO ultra, ICombatUnit target = null)
        {
            _mode = SelectionMode.Idle;
            HidePanel(_listPanel);
            ReleaseFocus();
            HidePanel(_targetPanel);
            CombatManager.Instance.SubmitUltra(ultra, target);
        }

        private void SubmitSummon(SummonSlot slot)
        {
            // A summon aimed at one ally, one fallen ally or one enemy asks which first.
            if (SummonOps.NeedsTarget(slot.Summon))
            {
                var candidates = SummonCandidates(slot.Summon);
                bool atEnemy = slot.Summon.TargetType == MagicTargetType.SingleEnemy;
                // One enemy standing: no picker, as a cast at one target skips it.
                if (atEnemy && candidates.Count == 1)
                {
                    SubmitSummonTo(slot, candidates[0]);
                    return;
                }
                _selectedSummon = slot;
                _mode = SelectionMode.SummonTarget;
                PopulateTargetRows(candidates, atEnemy ? Loc.Get("abilities.menu.prompt-enemy") : AllyPrompt(slot.Summon.TargetType));
                return;
            }
            SubmitSummonTo(slot, null);
        }

        /// <summary>Whom a summon aimed at one unit may be aimed at: the enemies for a claw, the party otherwise.</summary>
        private static List<ICombatUnit> SummonCandidates(SummonSO summon)
        {
            return summon.TargetType == MagicTargetType.SingleEnemy
                ? CombatManager.Instance.GetTargetableEnemies()
                : CombatManager.Instance.PickableAllies(summon.TargetType);
        }

        private void SubmitSummonTo(SummonSlot slot, ICombatUnit target)
        {
            _mode = SelectionMode.Idle;
            HidePanel(_listPanel);
            HidePanel(_targetPanel);
            ReleaseFocus();
            CombatManager.Instance.SubmitSummonAction(slot, target);
        }

        /// <summary>A party-replacing summon's single-enemy ability, with more than one enemy up.</summary>
        private void ShowSummonAbilityTargets(ICombatUnit summon, MagicSO ability, List<ICombatUnit> enemies)
        {
            if (!EnsureRefs())
            {
                return;
            }

            _currentHero = summon;
            _selectedSummonAbility = ability;
            _mode = SelectionMode.SummonAbilityTarget;
            PopulateTargetRows(enemies, ability != null && ability.TargetType == MagicTargetType.FallenAlly
                ? Loc.Get("abilities.menu.prompt-revive")
                : Loc.Get("abilities.menu.prompt-enemy"));
        }

        // ============================================================
        //  ITEM (CONSUMABLE) FLOW
        // ============================================================

        private void ShowItemList(ICombatUnit hero, List<ItemSaveData> consumables)
        {
            if (!EnsureRefs())
            {
                return;
            }

            _currentHero = hero;
            _selectedItem = null;
            _mode = SelectionMode.ItemChoice;
            _listTitle.text = Loc.Get("abilities.menu.title-item");
            PopulateItemRows(consumables);
        }

        /// <summary>
        /// What the item does, then its flavour. The flavour alone ("Thicker, darker, and worth the
        /// turn it takes to drink") left a Healing Potion and a Greater one with the same icon and no
        /// number between them. The formula, not a hero's number: the drinker is picked next.
        /// </summary>
        private static string DescribeItem(ItemSO item)
        {
            string effect = ItemPresenter.ConsumableEffectLine(item, 0,
                PotionBeltState.HealBonusFor(item), PotionBeltState.ChargeBonusFor(item));
            if (string.IsNullOrEmpty(item.Description))
            {
                return effect;
            }
            return string.IsNullOrEmpty(effect) ? item.Description : Loc.Format("abilities.menu.item-description", ("effect", effect), ("description", item.Description));
        }

        private void PopulateItemRows(List<ItemSaveData> consumables)
        {
            _listScroll.Clear();
            ClearNav();

            foreach (var stack in consumables)
            {
                var so = InventoryManager.Instance.GetItemSO(stack.ItemKey);
                bool valid = so != null && stack.Quantity > 0;
                string name = valid ? so.DisplayName : Loc.Get("abilities.menu.item-none");
                string meta = valid ? Loc.Format("abilities.menu.item-quantity", ("count", stack.Quantity)) : string.Empty;
                Sprite icon = valid ? so.Icon : null;
                // A Revive Potion with nobody fallen in this fight has no one to pour it on.
                bool usable = valid;
                if (valid && PotionUse.Revives(so) && CombatManager.Instance.GetFallenHeroes().Count == 0)
                {
                    usable = false;
                    meta = Loc.Format("abilities.menu.meta-nobody-fallen", ("meta", meta));
                }

                var captured = so;
                _listScroll.Add(CreateRow(icon, name, meta, usable, () => OnItemSelected(captured),
                    valid ? DescribeItem(so) : null));
            }

            ShowPanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            BeginNavigation();
        }

        private void OnItemSelected(ItemSO item)
        {
            if (item == null)
            {
                ReturnToActions();
                return;
            }

            _selectedItem = item;

            // A Revive Potion is poured on the fallen of this fight, never a standing hero.
            if (PotionUse.Revives(item))
            {
                var fallen = CombatManager.Instance.GetFallenHeroes();
                if (fallen.Count == 0)
                {
                    return;
                }
                if (fallen.Count == 1)
                {
                    SubmitUseItem(fallen[0]);
                    return;
                }
                _mode = SelectionMode.ItemTarget;
                PopulateTargetRows(fallen, Loc.Get("abilities.menu.prompt-revive"));
                return;
            }

            // Consumables currently restore/aid allies — target a hero. Single ally auto-targets.
            var allies = CombatManager.Instance.GetAliveHeroes(GameManager.Instance.Party);
            if (allies.Count <= 1)
            {
                SubmitUseItem(allies.Count == 1 ? allies[0] : _currentHero);
                return;
            }

            _mode = SelectionMode.ItemTarget;
            PopulateTargetRows(allies, Loc.Format("abilities.menu.prompt-use-item", ("item", item.DisplayName)));
        }

        private void SubmitUseItem(ICombatUnit target)
        {
            _mode = SelectionMode.Idle;
            HidePanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            ReleaseFocus();
            CombatManager.Instance.SubmitUseItemAction(_selectedItem, target);
        }

        // ============================================================
        //  INSPECT ("Scan")
        // ============================================================

        /// <summary>
        /// Opens the Inspect target picker. Unlike every other command here this one submits
        /// nothing — the hero's turn is still theirs when the page closes, so it can be used to
        /// decide the turn rather than instead of it.
        /// </summary>
        private void ShowInspectTargets(ICombatUnit hero, List<ICombatUnit> enemies)
        {
            if (!EnsureRefs())
            {
                return;
            }

            _currentHero = hero;
            _mode = SelectionMode.InspectTarget;
            _inspectTargets = enemies;

            // Nothing to choose between — go straight to the page.
            if (enemies != null && enemies.Count == 1)
            {
                ShowInspectDetail(enemies[0]);
                return;
            }
            PopulateTargetRows(enemies, Loc.Get("abilities.menu.prompt-inspect"));
        }

        /// <summary>
        /// The knowledge page for one enemy. Live numbers (health, buffs, the telegraph) come from
        /// the unit standing there; everything the player had to *learn* — resistances, the element
        /// it attacks with, its loot — comes from the permanent bestiary record and reads "???"
        /// until it has been observed in the field.
        /// </summary>
        private void ShowInspectDetail(ICombatUnit target)
        {
            var enemy = target as Enemy;
            if (enemy == null || enemy.Definition == null)
            {
                ReturnToActions();
                return;
            }

            _mode = SelectionMode.InspectDetail;
            var definition = enemy.Definition;
            var known = MetaProgressManager.Instance.GetBestiaryEntry(definition.SaveKey);

            if (_inspectPortrait != null)
            {
                var icon = enemy.Icon;
                _inspectPortrait.style.backgroundImage =
                    icon != null ? new StyleBackground(icon) : new StyleBackground();
            }
            _inspectName.text = enemy.DisplayName;
            _inspectHealth.text =
                Loc.Format("abilities.inspect.health", ("health", enemy.Stats.Health), ("max", enemy.GetEffectiveStat(StatType.MaxHealth)));

            _inspectLeft.Clear();
            _inspectRight.Clear();
            _inspectBody.scrollOffset = Vector2.zero;
            ClearNav();

            // Left: how to hurt it and how it hurts you - the questions a turn is decided on.
            _inspectLeft.Add(BestiaryLineView.Row(BestiaryPresenter.AttackLine(definition, known)));
            _inspectLeft.Add(BestiaryLineView.Row(BestiaryPresenter.KillsLine(known)));
            BestiaryLineView.AddSection(
                _inspectLeft, Loc.Get("abilities.inspect.section-resistances"), BestiaryPresenter.ResistanceLines(definition, known));
            BestiaryLineView.AddSection(
                _inspectLeft, Loc.Get("abilities.inspect.section-immune-to"), BestiaryPresenter.ImmunityLines(definition, known));

            // Right: what it is doing in this fight, then what it drops. Drops sit here rather than
            // under "Attacks with" because the resistance list is the long one - with both on the
            // left the page needed a scrollbar at 720p.
            BestiaryLineView.AddSection(_inspectRight, Loc.Get("abilities.inspect.section-stats"), LiveStatLines(enemy));
            BestiaryLineView.AddSection(_inspectRight, Loc.Get("abilities.inspect.section-revisit"), RevisitLines(enemy));
            BestiaryLineView.AddSection(_inspectRight, Loc.Get("abilities.inspect.section-condition"), ConditionLines(enemy));
            BestiaryLineView.AddSection(
                _inspectRight, Loc.Get("abilities.inspect.section-abilities"), BestiaryPresenter.CompactSpellLines(definition, known));
            var drops = new VisualElement();
            drops.AddToClassList("cd-scan__group");
            drops.Add(BestiaryLineView.Row(BestiaryPresenter.LootSummary(definition, known)));
            _inspectRight.Add(drops);

            // How to fill in the "???" (playtest 4 finding 34): one line under the page, never scrolled away.
            if (_inspectLearn != null)
            {
                string learn = BestiaryPresenter.LearnMoreLine(definition, known);
                _inspectLearn.text = learn ?? string.Empty;
                _inspectLearn.EnableInClassList("cd-hidden", string.IsNullOrEmpty(learn));
            }

            HidePanel(_listPanel);
            HidePanel(_targetPanel);
            ShowPanel(_inspectPanel);

            // No rows to cursor through, but the panel still has to own the keyboard so Esc/Enter
            // dismiss the page instead of leaking to the command menu behind it.
            if (_root != null && _root.panel != null)
            {
                _root.focusable = true;
                _root.Focus();
            }
        }

        /// <summary>
        /// The enemy's stats as they stand in this fight — level tuning and buffs folded in — rather
        /// than the definition's base line the hub bestiary shows. The player is looking straight at
        /// the thing, so these are never gated.
        /// </summary>
        /// <summary>
        /// On a revisit, what the fear did to this enemy beside the floor's own number: the player
        /// could see "60" here and "20" in the Bestiary and had no way to tell the floor's scaling
        /// from the revisit's (revisit playtest finding 6). Empty, so no section, on anything else.
        /// </summary>
        private static List<BestiaryLine> RevisitLines(Enemy enemy)
        {
            var lines = new List<BestiaryLine>();
            var fear = RunFear.Current;
            if (!fear.IsRevisit || enemy == null || enemy.Definition == null)
            {
                return lines;
            }

            int floorHealth = LevelEnemyTuning.StatsFor(enemy.Definition, enemy.Tuning, includeFear: false)[StatType.MaxHealth];
            // Totals, each condition multiplied on top of the base (playtest 4 finding 25): a "+30%
            // health" condition on a +50% revisit is +95% health, which is what the bar shows.
            bool conditions = fear.EnemyHealthMultiplier > 1.001f || fear.EnemyDamageMultiplier > 1.001f || fear.EnemyAgilityMultiplier > 1.001f;
            lines.Add(new BestiaryLine(Loc.Get("abilities.inspect.floor-health"), floorHealth.ToString(), BestiaryTone.Neutral));
            lines.Add(new BestiaryLine(Loc.Get("abilities.inspect.total-health"), Percent(fear.TotalEnemyHealthMultiplier), BestiaryTone.Bad));
            if (conditions)
            {
                lines.Add(new BestiaryLine(Loc.Get("abilities.inspect.total-damage"), Percent(fear.TotalEnemyDamageMultiplier), BestiaryTone.Bad));
                lines.Add(new BestiaryLine(Loc.Get("abilities.inspect.total-speed"), Percent(fear.TotalEnemyAgilityMultiplier), BestiaryTone.Bad));
                lines.Add(new BestiaryLine(Loc.Get("abilities.inspect.other-stats"), Percent(fear.EnemyStatMultiplier), BestiaryTone.Bad));
            }
            else
            {
                lines.Add(new BestiaryLine(Loc.Get("abilities.inspect.every-stat"), Percent(fear.EnemyStatMultiplier), BestiaryTone.Bad));
            }
            return lines;
        }

        private static string Percent(float multiplier)
        {
            return Loc.Format("abilities.inspect.percent-more", ("percent", Mathf.RoundToInt((multiplier - 1f) * 100f)));
        }

        private List<BestiaryLine> LiveStatLines(Enemy enemy)
        {
            var lines = new List<BestiaryLine>();
            foreach (var stat in StatCatalog.Types)
            {
                if (stat == StatType.MaxHealth)
                {
                    continue;
                }

                int value = enemy.GetEffectiveStat(stat);
                if (!BestiaryPresenter.IsWorthShowing(stat, value))
                {
                    continue;
                }

                int buff = CombatManager.Instance.BuffTracker != null
                    ? CombatManager.Instance.BuffTracker.GetBuffAmount(enemy, stat)
                    : 0;
                string text = buff == 0 ? value.ToString() : Loc.Format("abilities.inspect.stat-buffed", ("value", value), ("buff", buff.ToString("+#;-#;0")));
                var tone = buff > 0 ? BestiaryTone.Bad : buff < 0 ? BestiaryTone.Good : BestiaryTone.Neutral;
                lines.Add(new BestiaryLine(StatCatalog.ShortName(stat), text, tone));
            }
            return lines;
        }

        /// <summary>Status effects riding on the enemy, and whether it is winding up a telegraphed hit.</summary>
        private List<BestiaryLine> ConditionLines(Enemy enemy)
        {
            var lines = new List<BestiaryLine>();

            if (enemy.IsCharging)
            {
                lines.Add(new BestiaryLine(Loc.Get("abilities.inspect.charging"), Loc.Get("abilities.inspect.charging-detail"), BestiaryTone.Bad));
            }

            var tracker = CombatManager.Instance.BuffTracker;
            if (tracker != null)
            {
                foreach (var statusEffect in tracker.GetActiveStatusEffects(enemy))
                {
                    // A status effect on an *enemy* is something the party put there, so it reads as
                    // in the player's favour. Named as the HP bar names it, with the turns it has left
                    // (playtest 4 finding 34: it printed the enum's name).
                    var status = tracker.GetStatus(enemy, statusEffect);
                    int turns = status != null ? status.TurnsRemaining : 0;
                    string value = turns > 0 && turns < 999
                        ? Loc.Format("abilities.inspect.status-turns", ("turns", turns))
                        : Loc.Get("abilities.inspect.status-active");
                    lines.Add(new BestiaryLine(BestiaryPresenter.StatusLabel(statusEffect), value, BestiaryTone.Good));
                }
            }

            return lines;
        }

        /// <summary>
        /// Closing a page steps back to the picker when there was a choice to make (comparing two
        /// enemies is the point of opening it twice) and out to the command menu otherwise.
        /// </summary>
        private void OnInspectBack()
        {
            HidePanel(_inspectPanel);

            if (_inspectTargets != null && _inspectTargets.Count > 1)
            {
                _mode = SelectionMode.InspectTarget;
                PopulateTargetRows(_inspectTargets, Loc.Get("abilities.menu.prompt-inspect"));
                return;
            }

            ReturnToActions();
        }

        // ============================================================
        //  TARGET ROWS (shared)
        // ============================================================

        /// <summary>
        /// What the Inspect page knows about an enemy, in two or three lines for the target picker's
        /// footer: what it attacks with, and the weaknesses and resistances the party has seen
        /// (playtest 2026-10-30: "why not show the information to begin with?"). Only what has been
        /// observed, by the same rules as the Inspect page; null for a hero or ally.
        /// </summary>
        private static string TargetSummary(ICombatUnit target)
        {
            var enemy = target as Enemies.Enemy;
            if (enemy == null || enemy.Definition == null || !MetaProgressManager.HasInstance)
            {
                return null;
            }
            var definition = enemy.Definition;
            var known = MetaProgressManager.Instance.GetBestiaryEntry(definition.SaveKey);

            var lines = new List<string>();
            var attack = BestiaryPresenter.AttackLine(definition, known);
            lines.Add(Loc.Format("abilities.target.summary-line", ("label", attack.Label), ("value", attack.Value)));

            var weak = new List<string>();
            var resists = new List<string>();
            foreach (var line in BestiaryPresenter.ResistanceLines(definition, known))
            {
                if (line.Tone == BestiaryTone.Good)
                {
                    weak.Add(line.Label);
                }
                else if (line.Tone == BestiaryTone.Bad)
                {
                    resists.Add(line.Label);
                }
            }
            if (weak.Count > 0)
            {
                lines.Add(Loc.Format("abilities.target.weak-to", ("types", string.Join(", ", weak))));
            }
            if (resists.Count > 0)
            {
                lines.Add(Loc.Format("abilities.target.resists", ("types", string.Join(", ", resists))));
            }
            if (weak.Count == 0 && resists.Count == 0)
            {
                lines.Add(Loc.Get("abilities.target.nothing-learned"));
            }
            return string.Join("\n", lines);
        }

        private void PopulateTargetRows(List<ICombatUnit> targets, string prompt)
        {
            _targetScroll.Clear();
            ClearNav();
            _targetPrompt.text = prompt;

            foreach (var target in targets)
            {
                var captured = target;
                string meta = Loc.Format("abilities.menu.target-health", ("health", target.Stats.Health));
                _targetScroll.Add(CreateRow(target.Icon, target.DisplayName, meta, true, () => OnTargetSelected(captured),
                    TargetSummary(target)));
            }

            HidePanel(_listPanel);
            HidePanel(_inspectPanel);
            ShowPanel(_targetPanel);
            BeginNavigation();
        }

        private void OnTargetSelected(ICombatUnit target)
        {
            switch (_mode)
            {
                case SelectionMode.AttackTarget:
                    _mode = SelectionMode.Idle;
                    HidePanel(_targetPanel);
                    ReleaseFocus();
                    CombatManager.Instance.SubmitAttackAction(target);
                    return;
                case SelectionMode.InspectTarget:
                    ShowInspectDetail(target);
                    return;
                case SelectionMode.ItemTarget:
                    SubmitUseItem(target);
                    return;
                case SelectionMode.UltraTarget:
                    SubmitUltra(_selectedUltra, target);
                    return;
                case SelectionMode.SummonTarget:
                    SubmitSummonTo(_selectedSummon, target);
                    return;
                case SelectionMode.SummonAbilityTarget:
                    _mode = SelectionMode.Idle;
                    HidePanel(_targetPanel);
                    ReleaseFocus();
                    CombatManager.Instance.SubmitSummonAbility(_selectedSummonAbility, new List<ICombatUnit> { target });
                    return;
                case SelectionMode.Cast when _selectedMagic != null
                                             && _selectedMagic.HasEffectType(SpellEffectType.RestoreCharge):
                    ShowChargeChoice(target, fromAllyPicker: true);
                    return;
                default:
                    SubmitCast(new List<ICombatUnit> { target });
                    return;
            }
        }

        // ============================================================
        //  BACK / RESET
        // ============================================================

        private void OnListBack()
        {
            // MultiCast's ability list steps back to the Ultra list it came from.
            if (_mode == SelectionMode.Cast && _multiCast && _ultraList != null)
            {
                _multiCast = false;
                ShowUltraList(_currentHero, _ultraList);
                return;
            }
            // The charge picker steps back to the ability list it came from.
            if (_mode == SelectionMode.ChargeChoice && _chargeFromAllyPicker)
            {
                _mode = SelectionMode.Cast;
                PopulateTargetRows(ChargeTargets(_selectedMagic, _selectedSlotIndex), Loc.Get("abilities.menu.prompt-ally"));
                return;
            }
            if (_mode == SelectionMode.ChargeChoice && _currentHero is Hero hero &&
                DungeonManager.HasInstance && DungeonManager.Instance.MagicState != null)
            {
                _mode = SelectionMode.Cast;
                _listTitle.text = Loc.Get("abilities.menu.title-ability");
                PopulateSlotRows(DungeonManager.Instance.MagicState.GetSlots(hero.HeroKey));
                return;
            }
            ReturnToActions();
        }

        private void OnTargetBack()
        {
            HidePanel(_targetPanel);

            // A Sacrifice's (or a revive's) target list steps back to the Ultra list.
            if (_mode == SelectionMode.UltraTarget && _ultraList != null)
            {
                ShowUltraList(_currentHero, _ultraList);
                return;
            }

            // A one-ally summon's target list steps back to the summon list.
            if (_mode == SelectionMode.SummonTarget && _summonList != null)
            {
                ShowSummonList(_currentHero, _summonList);
                return;
            }

            // Cast targeting steps back to the slot list; item targeting steps back to the item
            // list; everything else returns to actions.
            if (_mode == SelectionMode.Cast && _currentHero is Hero hero &&
                DungeonManager.HasInstance && DungeonManager.Instance.MagicState != null)
            {
                _listTitle.text = SlotListTitle();
                PopulateSlotRows(DungeonManager.Instance.MagicState.GetSlots(hero.HeroKey));
                return;
            }

            if (_mode == SelectionMode.ItemTarget)
            {
                ShowItemList(_currentHero, InventoryManager.Instance.GetConsumables());
                return;
            }

            ReturnToActions();
        }

        private void ReturnToActions()
        {
            _mode = SelectionMode.Idle;
            _multiCast = false;
            HidePanel(_listPanel);
            HidePanel(_targetPanel);
            HidePanel(_inspectPanel);
            ReleaseFocus();

            var roomActionUI = FindAnyObjectByType<RoomActionUI>();
            if (roomActionUI != null)
            {
                roomActionUI.ReturnToHeroActions();
            }
        }

        /// <summary>
        /// Safeguard: a new hero turn must never inherit a selection window left open by the
        /// previous turn (e.g. an abandoned Cast/Item pick). Force everything back to Idle so
        /// the RoomActionUI command bar is the only thing showing when a turn begins.
        /// </summary>
        private void OnHeroTurnStarted(ICombatUnit hero)
        {
            CloseAllPanels();
        }

        private void OnCombatEnded(CombatResult result)
        {
            CloseAllPanels();
        }

        private void CloseAllPanels()
        {
            _mode = SelectionMode.Idle;
            _multiCast = false;
            if (_refsReady)
            {
                HidePanel(_listPanel);
                HidePanel(_targetPanel);
                HidePanel(_inspectPanel);
            }
            ReleaseFocus();
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        /// <summary>
        /// The footer text for one ability slot: flavour plus what it does in this hero's hands
        /// (<see cref="AbilityDescriber"/>). Abilities carry no upgrade bonus since the Forge stopped
        /// selling ability upgrades, so it is described at bonus 0, level 0 - what the cast uses.
        /// </summary>
        private string DescribeSlot(MagicSlot slot)
        {
            if (slot == null || slot.IsEmpty)
            {
                return null;
            }

            // In combat the footer is what it does, nothing else: the flavour text lives on the hub
            // screens (the owner, 2026-10-07: "in combat, the text should be minimal").
            var tracker = CombatManager.HasInstance ? CombatManager.Instance.BuffTracker : null;
            return AbilityDescriber.Full(slot.Magic, _currentHero, tracker, 0, 0, withDescription: false);
        }

        // Rows mirror the command menu: a ▸ cursor on the selected row, icon, dark name, meta.
        // The description (if any) is shown in the list's footer while the row is selected.
        private Button CreateRow(Sprite icon, string name, string meta, bool enabled, Action onClick, string description = null)
        {
            var row = new Button(onClick);
            row.text = string.Empty;
            row.focusable = false; // focus stays on the panel root; our cursor nav drives selection
            row.AddToClassList("cd-sel-row");
            row.SetEnabled(enabled);

            var cursor = new Label(string.Empty);
            cursor.AddToClassList("cd-sel-row__cursor");
            cursor.pickingMode = PickingMode.Ignore;
            row.Add(cursor);

            var iconElement = new VisualElement();
            iconElement.AddToClassList("cd-sel-row__icon");
            iconElement.pickingMode = PickingMode.Ignore;
            if (icon != null)
            {
                iconElement.style.backgroundImage = new StyleBackground(icon);
            }
            else
            {
                // Nothing to draw: the name takes the room.
                iconElement.style.display = DisplayStyle.None;
            }
            row.Add(iconElement);

            var nameLabel = new Label(name);
            nameLabel.AddToClassList("cd-sel-row__name");
            nameLabel.pickingMode = PickingMode.Ignore;
            row.Add(nameLabel);

            var metaLabel = new Label(meta ?? string.Empty);
            metaLabel.AddToClassList("cd-sel-row__meta");
            metaLabel.pickingMode = PickingMode.Ignore;
            row.Add(metaLabel);

            // Register selectable rows for cursor navigation; hovering moves the cursor too.
            if (enabled)
            {
                int idx = _navRows.Count;
                _navRows.Add(row);
                _navCursors.Add(cursor);
                _navActions.Add(onClick);
                _navDescriptions.Add(description);
                row.RegisterCallback<MouseEnterEvent>(_ => SetNavSelected(idx));
            }

            return row;
        }

        // ============================================================
        //  CURSOR NAVIGATION (keyboard / controller)
        // ============================================================

        /// <summary>Reset the nav row set — call before (re)populating a list.</summary>
        private void ClearNav()
        {
            _navRows.Clear();
            _navCursors.Clear();
            _navActions.Clear();
            _navDescriptions.Clear();
            _navSelected = -1;
        }

        /// <summary>Select the first row, draw the cursor, and focus the panel for key input.</summary>
        private void BeginNavigation()
        {
            _navSelected = _navRows.Count > 0 ? 0 : (VisibleBack() != null ? 0 : -1);
            RenderNavCursor();
            if (_root != null && _root.panel != null)
            {
                _root.focusable = true;
                _root.Focus();
            }
        }

        /// <summary>Drop focusability when no picker is open so it stops being a nav target.</summary>
        private void ReleaseFocus()
        {
            if (_root != null)
            {
                _root.focusable = false;
            }
        }

        private void RenderNavCursor()
        {
            for (int i = 0; i < _navRows.Count; i++)
            {
                bool selected = i == _navSelected;
                _navCursors[i].text = selected ? "▸" : string.Empty;
                _navRows[i].EnableInClassList("cd-sel-row--selected", selected);
            }
            bool onBack = BackSelected;
            var back = VisibleBack();
            _listBack?.EnableInClassList("cd-nav--selected", onBack && back == _listBack);
            _targetBack?.EnableInClassList("cd-nav--selected", onBack && back == _targetBack);
            RenderDescription();
        }

        /// <summary>The Back button of the panel that is up, or null. It is the cursor's last stop,
        /// after the rows (playtest 2026-10-30: the arrows could not reach it).</summary>
        private Button VisibleBack()
        {
            if (IsShown(_targetPanel) && _targetBack != null && IsShown(_targetBack))
            {
                return _targetBack;
            }
            if (IsShown(_listPanel) && _listBack != null && IsShown(_listBack))
            {
                return _listBack;
            }
            return null;
        }

        private int NavStops => _navRows.Count + (VisibleBack() != null ? 1 : 0);

        private bool BackSelected => _navSelected == _navRows.Count && VisibleBack() != null;

        /// <summary>
        /// Shows the selected row's description under the list, or hides the footer when it has
        /// none - an empty box would read as missing text.
        /// </summary>
        private void RenderDescription()
        {
            string text = _navSelected >= 0 && _navSelected < _navDescriptions.Count
                ? _navDescriptions[_navSelected]
                : null;
            // The target picker has its own footer: what is known about the enemy under the cursor.
            bool targets = IsShown(_targetPanel);
            SetDescription(_listDesc, targets ? null : text);
            SetDescription(_targetDesc, targets ? text : null);
        }

        private static void SetDescription(Label label, string text)
        {
            if (label == null)
            {
                return;
            }
            label.text = text ?? string.Empty;
            label.EnableInClassList("cd-hidden", string.IsNullOrEmpty(text));
        }

        private void SetNavSelected(int index)
        {
            if (index < 0 || index >= _navRows.Count)
            {
                return;
            }
            _navSelected = index;
            RenderNavCursor();
        }

        private void MoveNav(int delta)
        {
            if (NavStops == 0)
            {
                return;
            }
            _navSelected = NavStep(_navSelected, delta, _navRows.Count, VisibleBack() != null);
            RenderNavCursor();
            // A long list (five enemies) scrolls to keep the cursor in view.
            if (_navSelected >= 0 && _navSelected < _navRows.Count)
            {
                var row = _navRows[_navSelected];
                row.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(row);
            }
        }

        /// <summary>
        /// Where one arrow press moves the cursor over <paramref name="rows"/> rows and, when
        /// <paramref name="hasBack"/>, a Back button at index <paramref name="rows"/>. Back is reached
        /// going <i>down</i> past the last row, and Up from the first row wraps straight to the last
        /// row rather than stopping on Back first (playtest 4 finding 26: the bottom enemy took two
        /// presses, through Back, from the top of the list). From Back, Up is the last row and Down
        /// the first.
        /// </summary>
        public static int NavStep(int selected, int delta, int rows, bool hasBack)
        {
            if (rows <= 0)
            {
                return hasBack ? 0 : -1;
            }
            if (hasBack && selected == rows)
            {
                return delta > 0 ? 0 : rows - 1;
            }
            int next = selected + delta;
            if (next >= rows)
            {
                return hasBack ? rows : 0;
            }
            if (next < 0)
            {
                return rows - 1;
            }
            return next;
        }

        private void ConfirmNav()
        {
            if (BackSelected)
            {
                BackNav();
                return;
            }
            if (_navSelected >= 0 && _navSelected < _navActions.Count)
            {
                _navActions[_navSelected]?.Invoke();
            }
        }

        private void BackNav()
        {
            if (IsShown(_inspectPanel))
            {
                OnInspectBack();
            }
            else if (IsShown(_targetPanel))
            {
                OnTargetBack();
            }
            else if (IsShown(_listPanel))
            {
                OnListBack();
            }
        }

        private void OnKeyDown(KeyDownEvent evt)
        {
            if (_mode == SelectionMode.Idle)
            {
                return;
            }
            // The inspect page has nothing to cursor through - it is read and dismissed, so every
            // confirm/cancel key closes it.
            if (_mode == SelectionMode.InspectDetail)
            {
                switch (evt.keyCode)
                {
                    // The page can run past its window: the arrows scroll it (playtest 4 finding 35).
                    case KeyCode.UpArrow:
                    case KeyCode.DownArrow:
                    case KeyCode.PageUp:
                    case KeyCode.PageDown:
                        ScrollInspect(evt.keyCode);
                        evt.StopPropagation();
                        break;
                    case KeyCode.Return:
                    case KeyCode.KeypadEnter:
                    case KeyCode.Z:
                    case KeyCode.Space:
                    case KeyCode.Escape:
                    case KeyCode.Backspace:
                    case KeyCode.X:
                        OnInspectBack();
                        evt.StopPropagation();
                        break;
                }
                return;
            }

            switch (evt.keyCode)
            {
                case KeyCode.UpArrow:
                    MoveNav(-1);
                    evt.StopPropagation();
                    break;
                case KeyCode.DownArrow:
                    MoveNav(1);
                    evt.StopPropagation();
                    break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                case KeyCode.Z:
                case KeyCode.Space:
                    ConfirmNav();
                    evt.StopPropagation();
                    break;
                case KeyCode.Escape:
                case KeyCode.Backspace:
                case KeyCode.X:
                    BackNav();
                    evt.StopPropagation();
                    break;
            }
        }

        private const float InspectScrollStep = 40f;

        /// <summary>Scrolls the Inspect page a line (arrows) or a window (Page Up/Down), clamped to its
        /// content, so pressing past either end does nothing.</summary>
        private void ScrollInspect(KeyCode key)
        {
            if (_inspectBody == null)
            {
                return;
            }
            float page = Mathf.Max(InspectScrollStep, _inspectBody.contentViewport.layout.height - InspectScrollStep);
            float step = key == KeyCode.UpArrow ? -InspectScrollStep
                : key == KeyCode.DownArrow ? InspectScrollStep
                : key == KeyCode.PageUp ? -page
                : page;
            float max = Mathf.Max(0f, _inspectBody.contentContainer.layout.height - _inspectBody.contentViewport.layout.height);
            float y = Mathf.Clamp(_inspectBody.scrollOffset.y + step, 0f, max);
            _inspectBody.scrollOffset = new Vector2(_inspectBody.scrollOffset.x, y);
        }

        // While a picker is open, swallow UI Toolkit's built-in navigation so it can't move
        // keyboard focus off the root (our OnKeyDown drives selection instead).
        private void OnNavMove(NavigationMoveEvent evt)
        {
            if (_mode != SelectionMode.Idle)
            {
                evt.StopPropagation();
            }
        }

        private void OnNavSubmit(NavigationSubmitEvent evt)
        {
            if (_mode != SelectionMode.Idle)
            {
                evt.StopPropagation();
            }
        }

        private void OnNavCancel(NavigationCancelEvent evt)
        {
            if (_mode != SelectionMode.Idle)
            {
                evt.StopPropagation();
            }
        }

        private static bool IsShown(VisualElement element)
        {
            return element != null && element.style.display.value == DisplayStyle.Flex;
        }

        /// <summary>
        /// Whether the Inspect page is up. <c>RoomActionUI</c> hides the unit nameplates under it:
        /// they live in that document, which draws over this one, and the page is docked on the
        /// heroes' side of the stage.
        /// </summary>
        public bool IsInspectOpen
        {
            get { return _inspectPanel != null && _inspectPanel.style.display == DisplayStyle.Flex; }
        }

        /// <summary>
        /// Whether a list or target picker is up. <c>RoomActionUI</c> takes the menu band away while it
        /// is: the band lives in that document, which draws over this one, and the picker stands in
        /// the band's left window.
        /// </summary>
        public bool IsPickerOpen
        {
            get { return IsShown(_listPanel) || IsShown(_targetPanel); }
        }

        private static void ShowPanel(VisualElement panel)
        {
            if (panel != null)
            {
                panel.style.display = DisplayStyle.Flex;
            }
        }

        private static void HidePanel(VisualElement panel)
        {
            if (panel != null)
            {
                panel.style.display = DisplayStyle.None;
            }
        }
    }
}
