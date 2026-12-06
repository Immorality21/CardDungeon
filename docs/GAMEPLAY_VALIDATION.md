# Gameplay Validation via the Unity MCP

How to drive the running game from Claude Code — load a scene, enter play mode, navigate
the dungeon, start combat, apply effects, and **capture what's on screen** — so runtime
behaviour (not just compilation) can be verified without a human at the keyboard.

This complements the unit tests (`Assets/Tests/EditMode/`, pure C#) and the `dotnet build`
compile-check. Use those for logic; use this for *runtime/visual* validation (fan-out,
HP bars, floating text, camera shake, UI Toolkit panels, navigation, combat flow).

> **Requires Unity 6** (project migrated to `6000.5.8f1`). The MCP package
> `com.unity.ai.assistant` ("Unity MCP") must be installed and its MCP tools toggled on in
> the editor. It ships a relay binary (`~/.unity/relay/relay_win.exe --mcp`) that it adds to
> PATH. When it's connected, the `mcp__unity__*` tools below are available.

---

## The MCP tools (what each is for)

| Tool | Use it for |
|------|-----------|
| `Unity_GetConsoleLogs` | Read the editor console (errors/warnings/logs). First stop when something misbehaves. |
| `Unity_RunCommand` | **The workhorse.** Compiles + executes a C# snippet inside the editor. Drives everything: load scenes, query/mutate game state, invoke methods, enter play mode. |
| `Unity_SceneView_Capture2DScene` | **The reliable screenshot for this 2D game.** Renders its own orthographic view of a world-coordinate rectangle. Independent of the editor's scene-view framing. |
| `Unity_Camera_Capture` | Render from a specific `Camera`. **Avoid** — needs a 32-bit instance ID we can't get in Unity 6 (see gotchas). |
| `Unity_SceneView_CaptureMultiAngleSceneView` | 3D-only (iso/front/top/right). Not useful for this 2D project. |
| `Unity_AssetGeneration_*` | AI asset generation. Not part of validation. |

---

## `Unity_RunCommand` — the rules that bite

Every snippet must be shaped exactly like this (the harness wraps it in a namespace itself):

```csharp
using UnityEngine;
// ...other allowed usings

internal class CommandScript : IRunCommand
{
    public void Execute(ExecutionResult result)
    {
        // ... your code ...
        result.Log("message with {0} args", value);       // console + returned executionLogs
        result.LogWarning("something was off: {0}", info); // for the not-found / bail paths
    }
}
```

Hard-won gotchas (each cost a failed compile until learned):

1. **No `System.Reflection`.** The sandbox rejects it outright ("unauthorized namespaces").
   Allowed: `System.Linq`, `System.Collections.Generic`, `UnityEngine`, `UnityEditor`
   (edit-mode work), and the game's own namespaces.
2. **`GetInstanceID()` is obsolete-*as-error*** in Unity 6 → won't compile. Its replacement
   `GetEntityId()` returns a 64-bit `EntityId` whose value **exceeds JSON integer precision**
   (`> 2^53`), so it can't be round-tripped to `Unity_Camera_Capture`'s `cameraInstanceID`.
   Net effect: **`Unity_Camera_Capture` is effectively unusable — use `Capture2DScene`.**
3. **`HashSet<T>` triggers a phantom `ISet<>` reference error** (`CS0012: 'ISet<>' is defined
   in an assembly that is not referenced`). Use `List<T>` + `.Contains()` for visited-set
   logic instead. (Rooms/enemies counts are small; O(n) is fine.)
4. **Match namespaces exactly.** Runtime types live under e.g. `Assets.Scripts.Rooms`,
   `Assets.Scripts.Combat`, `Assets.Scripts.Heroes`. `UnitHealthBar` is in
   `Assets.Scripts.Combat` (not `.Combat.UI`, despite the folder).
5. The tool returns `localFixedCode` — a reformatted copy of what actually compiled. Handy to
   confirm what ran.
6. **`result.Log` has a dumb `{N}` formatter — NO format specifiers.** `result.Log("{0:0.0}", x)`
   prints `{0:0.0}` literally (and worse, a `{1:0}` can suppress *all* later args). Format
   numbers in C# **string interpolation first** (`$"{x:0.0}"`), then pass the finished string as
   a plain `{0}` arg. Same rule for trailing `{5}`/`{6}` past the arg count — they print literally.
7. **Don't nest a ternary with escaped quotes inside a `$"..."` interpolation** — the tool's
   pre-parser mangles it (`CS1056: Unexpected character '\'`). Build such strings with a
   `StringBuilder` or plain `+` concatenation instead.
8. **`EditorApplication.isPlaying = false` does not take effect until the frame ends.** Setting
   it and then calling `EditorSceneManager.OpenScene` in the *same* command throws
   "cannot be used during play mode". Exit play in one command, re-open + `EnterPlaymode` in the
   **next** one.
9. **Editing project scripts while in play mode** triggers a recompile + domain reload that often
   leaves the running game in a half-initialised / stuck state (combat mid-turn, empty menus).
   After any code edit, **fully restart play** (exit → enter) before verifying.
10. **Deleting a MonoBehaviour `.cs` orphans GUID references** on scene/prefab objects that used
    it — a grep for the type *name* misses these (scenes reference by GUID). Symptom: a
    "The referenced script (Unknown) is missing!" warning. Recover the GUID from git
    (`git show HEAD:path.cs.meta`), grep `*.unity`/`*.prefab` for it, then clean with
    `GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go)` and save the scene.
11. **No nested classes.** The tool's pre-parser lifts a nested `private class` out to namespace
    scope and then fails on it (`CS1527: Elements defined in a namespace cannot be explicitly
    declared as private`). Declare helper types as *separate top-level* `internal` classes
    alongside `CommandScript` — several top-level classes in one command is fine.
12. **You CAN run the EditMode suite from inside a command — set `runSynchronously`.** This entry
    used to say it was impossible: `TestRunnerApi.Execute` triggers a domain reload that destroys
    the sandbox assembly, so the `ICallbacks` object dies before `RunFinished` and the console comes
    back empty. That is only true for the default async run. `ExecutionSettings.runSynchronously =
    true` runs EditMode tests in-process with **no** reload, so a callback declared as a top-level
    class in the same command survives and `Execute` returns with results in hand. (Verified on Unity
    Test Framework **1.7.0**; the whole 369-case suite finishes in about a second.)

    ```csharp
    using UnityEditor.TestTools.TestRunner.Api;

    internal class Collector : ICallbacks
    {
        public static readonly List<string> Failures = new List<string>();
        public static string Summary;
        public void RunStarted(ITestAdaptor t) { }
        public void RunFinished(ITestResultAdaptor r)
        {
            Summary = "passed=" + r.PassCount + " failed=" + r.FailCount;
        }
        public void TestStarted(ITestAdaptor t) { }
        public void TestFinished(ITestResultAdaptor r)
        {
            // Leaf results only — HasChildren nodes are suites and would double-count.
            if (r.TestStatus == TestStatus.Failed && !r.HasChildren)
            {
                Failures.Add(r.FullName + " :: " + r.Message);
            }
        }
    }

    internal class CommandScript : IRunCommand
    {
        public void Execute(ExecutionResult result)
        {
            Collector.Failures.Clear();
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            var collector = new Collector();
            api.RegisterCallbacks(collector);

            var settings = new ExecutionSettings(new Filter { testMode = TestMode.EditMode });
            settings.runSynchronously = true;          // <-- the whole trick
            api.Execute(settings);
            api.UnregisterCallbacks(collector);

            result.Log(Collector.Summary + "
" + string.Join("
", Collector.Failures));
        }
    }
    ```

    **Tests cannot run while the editor is in play mode** - `TestRunnerApi` throws
    "This cannot be used during play mode" and the run comes back with 0 cases. Guard on
    `EditorApplication.isPlaying` (and remember that leaving play mode only takes effect at the end
    of the frame, so exit in one command and run in the next).

    Narrow it with `Filter.groupNames` (regex on the full class name, e.g.
    `"Tests\.EditMode\.TurnManagerTests"`) or `Filter.testNames`, and
    `Filter.categoryNames = new[] { "Balance" }` to include/exclude the balance suite. Keep the
    callback's static state cleared at the top of each run — statics survive between commands.

    **Use this to establish a baseline before you change anything.** `git stash push -u`, run the
    suite, `git stash pop`, run again, and diff the failure *names*: that is how "did I break this?"
    becomes a measurement instead of an argument. Unity needs an `AssetDatabase.Refresh` and a beat
    to recompile after the stash, and the discovered *case count* moving is your proof the recompile
    actually happened.

    The old workaround still has a use: to check only the balance findings without a test run, call
    `BalanceAnalyzer.Analyze` directly and evaluate `BalanceRegressionTests`' predicates against the
    returned `report.Issues`. (See `Assets/Scripts/Balance/CLAUDE.md`.)

    **A long command blocks the editor, and the owner with it.** A `RunCommand` runs on Unity's main
    thread; the MCP stops waiting after 30 minutes but Unity carries on, so every later call queues behind
    it and the owner can't use the editor. **The full simulated Balance Analyzer is one such command: never
    run it unless the owner asks for it** (owner, 2026-12-06; `Assets/Scripts/Balance/CLAUDE.md`, top). Keep a
    command to a few minutes; split or shrink anything bigger and say how long it will take before you start it.
13. **To A/B a ScriptableObject value without touching the asset**, `Object.Instantiate` it, mutate
    the clone, swap it into the input (e.g. `BalanceInput.Heroes`), analyse, then
    `Object.DestroyImmediate` the clone. Mutating the asset instance returned by
    `AssetDatabase.LoadAssetAtPath` risks writing the change to disk.
14. **You CAN press a UI Toolkit button from a `RunCommand` - send it a `NavigationSubmitEvent`.**
    This entry used to say it was impossible. What is inert is the *pointer* route:
    `ClickEvent.GetPooled()` + `SendEvent` does nothing (`Clickable` listens for pointer down/up, not
    for `ClickEvent`), a synthetic `PointerDownEvent`/`PointerUpEvent` pair needs real pointer
    capture, and `Clickable.SimulateSingleClick` is not in this Unity's public API. But
    `NavigationSubmitEvent` is exactly what UI Toolkit sends when Enter is pressed on a focused
    button, and `Button` handles it itself:

    ```csharp
    using (var submit = NavigationSubmitEvent.GetPooled())
    {
        submit.target = button;
        button.SendEvent(submit);      // runs the button's clicked handler
    }
    ```

    Verified against `MainMenuManager`'s `merchant-btn` (the merchant view opened). It works even
    though these buttons are `focusable = false` - dispatching straight to the target does not go
    through the focus controller. The game itself uses this: `KeyboardNavigator.Press`.

    Keys work the same way - `KeyDownEvent.GetPooled('\0', KeyCode.DownArrow, EventModifiers.None)`
    sent to the panel root drives every arrow-key cursor in the game, so a whole keyboard-only run
    (walk the dungeon by door, Enter on the chest, Enter through a dialog) can be scripted from a
    command.

    > **A synthetic `KeyDownEvent` proves the handler, NOT the keyboard.** Sending one straight to
    > the panel root skips the entire real input path, so it passes even when a real key press could
    > never arrive. This is not hypothetical - it hid a bug where every arrow key in the dungeon was
    > dead while all the scripted checks were green. See gotcha 15; when you have "verified" a
    > keyboard feature this way, say so in those words and have a human press the key.

    Still worth doing alongside it: **check that the right button is showing**. Query the
    `UIDocument`'s root and read `element.style.display.value` (`Flex` vs `None`) after driving the
    game into a state - that catches the whole class of "the affordance never appears / appears in
    the wrong room" bugs. Note `resolvedStyle` does **not** update within the same command that
    changed it (no frame has passed); read `style.display.value` for a same-command check, or look
    at `resolvedStyle` in a *later* command.

15. **A runtime UI Toolkit panel gets no keyboard until its `PanelEventHandler` is the EventSystem's
    *selected* GameObject.** `root.Focus()` is only half the story and looks like the whole of it.
    The bridge that turns OS key presses into UITK `KeyDownEvent`s is a `PanelEventHandler` (Unity
    creates one at runtime beside the `PanelSettings` asset - here on a GameObject named
    `CardDungeonPanelSettings`), and `StandaloneInputModule` pumps keys into it only through
    `IUpdateSelectedHandler`, i.e. only while it is selected. **Pointer** events take a different
    route, through the panel raycaster, which needs no selection at all.

    The failure mode is therefore silent and genuinely confusing: **the UI clicks perfectly and
    ignores every key.** It also explains why menus can seem fine - clicking a UITK element selects
    the handler as a side effect, so any screen you *enter by clicking a button* works, while a
    screen reached without touching UI (a dungeon room, where the doors are world-space colliders)
    never does. Clicking outside the UI clears the selection again, so a screen that worked a moment
    ago stops.

    Diagnose it in one command:

    ```csharp
    var es = EventSystem.current;
    result.Log("selected={0}", es.currentSelectedGameObject != null
        ? es.currentSelectedGameObject.name : "NULL");   // NULL => the keyboard is dead
    ```

    The fix in this project is `ImmoralityGaming.Menu.PanelKeyboard.Claim()`, called from
    `RoomActionUI.FocusRoot`/`Update` and `MainMenuManager.Update`; it selects the handler whenever
    nothing else is selected. Anything new that wants the keyboard must call it too.

    **The second half: UI Toolkit *focus* wanders too** (playtest 4, 2026-11-10). Keys go to the
    focused element and bubble up, so a screen listening on its own root hears nothing once focus is
    elsewhere. In Unity 6000.5 two things move it unasked: every arrow's `NavigationMoveEvent` (its
    focus move runs in `PostDispatch` and only `focusController.IgnoreEvent(evt)` stops it -
    **`StopPropagation` does not**; the 2D search stops at the first focusable element under the
    panel, the document root, so focus jumps up to it and the screen hears only the first press), and a
    click on a `focusable = false` button, which **blurs** focus instead of leaving it. The hub and the
    title call `PanelKeyboard.HoldFocus(root)` once (ignores both) and `PanelKeyboard.KeepFocusIn(owner)`
    every frame. Synthetic `KeyDownEvent`s sent to a root via the MCP skip all of this, which is how it
    shipped green. Diagnose with `root.focusController.focusedElement`.

---

17. **A keyboard-reachability probe for the shared cursor, and three traps met building it**
    (2026-09-30). Collect every `Button` the `KeyboardNavigator` would consider (not `cd-nav-skip`,
    `enabledInHierarchy`, no ancestor with resolved `display: none` / `visibility: hidden`), then send
    ~300 seeded random arrow `KeyDownEvent`s to the document's `root` and record which element carries
    `cd-nav--selected` after each; report the ones never reached. A miss is a *lead*, not a verdict —
    confirm it with a deterministic walk (Down, Down, …) before calling it a bug: the Merchant's lower
    Sell rows were "missed" by the random walk and reached fine by Down.
    - **`Unity_GetConsoleLogs` can come back empty** even after `Debug.Log` from an
      `EditorApplication.update` hook. Write a multi-frame run's results to a file in the scratchpad
      with `System.IO.File.AppendAllText` and read it with the shell instead.
    - **Opening a view and measuring it in the same frame reads stale layout** (gotcha above), so a
      multi-screen pass is a list of steps run from `EditorApplication.update`, a few frames apart.
    - **Editing a USS or UXML while in play mode hot-reloads the document and orphans its
      controllers** — the next screenshot is an empty or dead UI. Reload the scene (or re-enter play
      mode) after every stylesheet edit before judging anything.

**With the editor in the background, the game view stops repainting** (met 2026-11-27): frames still
advance, but UI Toolkit layout is not recomputed and `CaptureScreenshot` never writes its file, so a
measured `layout` is stale and looks like a style that "does not apply". Call
`UnityEditorInternal.InternalEditorUtility.RepaintAllViews()` (and `EditorApplication.ExecuteMenuItem("Window/General/Game")`
once) in the command before measuring or capturing, and check the PNG exists before reading it. Re-importing
a `.uss` mid-play blanks the hub (a dead UI): stop play, import, start again.

## Screenshotting a **UI Toolkit** screen — `ScreenCapture.CaptureScreenshot` + the Read tool

`Capture2DScene` renders its own orthographic view of a **world-space** rectangle, so it cannot see
a UITK panel at all — the hub, the Fight/Flee bar and the command menu are screen-overlay UI and come back
absent from every frame it takes. For those, capture the **game view** from inside a `RunCommand` and
then read the file:

```csharp
ScreenCapture.CaptureScreenshot("<scratchpad>/options.png");   // play mode
```

The write completes at end of frame, so **request it in one command and read the file in the next**
(the read is just the ordinary `Read` tool on the PNG path — it comes back as an image). Verified
2026-09-01 on the hub's home and Options screens; this is how the ten-button home layout was
confirmed to still fit. Pair it with a geometry dump (`element.worldBound`) for the numbers, because
a screenshot will not tell you how much headroom is left.

**A `display: none` subtree reports stale/zero `worldBound`s**, and a `SetShown` in the *same* command
has not been laid out yet — so switch the view in one command and measure in the next, or you will
"discover" a layout overflow that is really an unresolved layout.

## `Unity_SceneView_Capture2DScene` — the screenshot that works

Earlier attempts to capture the scene view came back **blank white**. The fix: this tool
does its **own** orthographic render of a world-space rectangle, so it doesn't depend on where
the editor scene view happens to be pointing. Give it coordinates and it renders the content.

```
worldX, worldY   = BOTTOM-LEFT corner of the region (NOT the center)
worldWidth, worldHeight = size in world units
pixelsPerUnit    = resolution, must be 1..256 (256 = sharpest)
```

To frame N units, compute their bounding box in a `RunCommand` first, then:
`origin = (centerX - width/2, centerY - height/2)`.

**Reference framing (from a real session):** the game camera sits at the party with
orthographic `size = 5` (≈18×10 world units visible). A single combat encounter's units
cluster within ~1.5 units of each other. Good frames:
- Whole encounter: `width 6, height 5, ppu 160`.
- One unit close-up (to read its HP bar / status row / intent icon):
  `width ~2.4, height ~2.2, ppu 256`.

---

## End-to-end recipe: reach an enemy and validate combat

> **To test a specific party or enemy, use the sandbox instead** (`docs/SANDBOX.md`):
> `SandboxLauncher.Launch(configPath)` builds the party (XP, grid unlocks, abilities), puts the
> encounter one door from the start, walks the party in and logs a setup report — against a
> throwaway save folder. The recipe below is still how to reach a *randomly generated* fight.

This is the exact flow that was validated. Each step is one `RunCommand` unless noted.

### 1. Load the scene and enter play mode
From **edit mode** (user has stopped play), open the scene and start play. `SceneManager.LoadScene`
fails here ("only during play mode") — use the editor API:

```csharp
using UnityEditor;
using UnityEditor.SceneManagement;
// ...
EditorSceneManager.OpenScene("Assets/Scenes/MainGameScene.unity", OpenSceneMode.Single);
EditorApplication.EnterPlaymode();
```

`MainGameScene` bypasses the menu and generates a random dungeon (party in room 0, ~22 enemies
spread across rooms). **Entering play mode causes a domain reload → the MCP bridge drops for a
few seconds** ("Unity not detected"). Just retry the next command; it reconnects.

> ### ⚠️ Play mode FREEZES while the editor is unfocused — set `runInBackground`
> This is the single biggest gotcha for MCP-driven testing. When you drive Unity from Claude,
> the editor is in the background, and by default **play mode does not tick** — `Time.frameCount`
> stays frozen (observed stuck at **1**), so coroutines never advance: fan-out never finishes,
> health bars never spawn, submitted turns never resolve. It *looks* like the game hung. It
> didn't — it's just not being stepped. **Fix: right after entering play, set**
> ```csharp
> Application.runInBackground = true;   // frameCount starts advancing immediately
> ```
> Do this before waiting on any coroutine-driven state (combat, fan-out, animations). (Earlier
> "stuck turn" symptoms in this project traced back to this, not to game logic.)

### 2. Find the route FIRST (BFS over the door graph)
Don't teleport the party. Discover the path, then walk it. The room graph: `Party.CurrentRoom`,
`Room.Doors` (each `Door.GetOtherRoom(currentRoom)` gives the neighbour), `Room.RoomIndex`,
`Room.Enemies` (filter `e != null && e.IsAlive`). BFS from the party's room to the nearest room
with a live enemy, using a `List<Room>` as the visited set (see gotcha #3):

```csharp
var start = GameManager.Instance.Party.CurrentRoom;
var prev = new Dictionary<Room, Room>();
var seen = new List<Room> { start };
var q = new Queue<Room>(); q.Enqueue(start);
Room target = null;
while (q.Count > 0) {
    var r = q.Dequeue();
    if (r != start && r.Enemies.Any(e => e != null && e.IsAlive)) { target = r; break; }
    foreach (var d in r.Doors) {
        var o = d.GetOtherRoom(r);
        if (o != null && !seen.Contains(o)) { seen.Add(o); prev[o] = r; q.Enqueue(o); }
    }
}
// reconstruct path from target back through prev → e.g. "0 -> 1 -> 3"
```

### 3. Walk the route by clicking doors
**Since 2026-10-30 a door click is a walk, not a jump: it walks the party to the door and through it over several frames, so wait before reading the result. `RoomActionUI.TryWalkTo(roomIndex, point)` is the floor click; `WalkStep(direction)` is one key step.** A door click is `Door.OnMouseDown()` → fires `OnDoorClicked` → `RoomActionUI.OnDoorSelected`
→ `Party.PlaceAtDoor(door, fromRoom)` + `GameManager.EnterRoom(destRoom, door)`. Simulate the
click with **`door.SendMessage("OnMouseDown")`**. Do it one hop at a time and re-read
`party.CurrentRoom` after each to confirm the move. Find the right door per hop:

```csharp
var current = GameManager.Instance.Party.CurrentRoom;
var door = current.Doors.First(d => d.GetOtherRoom(current)?.RoomIndex == nextIndex);
door.SendMessage("OnMouseDown");
```

Room movement is synchronous (unlike the fan-out); `CurrentRoom` updates immediately.

### 4. Start combat
Entering an enemy room shows the Fight bar. To start the fight programmatically:

```csharp
var cm = Object.FindAnyObjectByType<CombatManager>(FindObjectsInactive.Include);
cm.StartCombat(GameManager.Instance.Party, GameManager.Instance.Party.CurrentRoom);
```

`StartCombat` kicks off a coroutine: **fan out heroes (animated, runs over real frames)** →
build the unit list → `EnsureHealthBars(units)` (adds a `UnitHealthBar` to each hero + enemy) →
turn loop. Because the fan-out is animated, **split across two commands**: call `StartCombat`,
then in a *later* command check that heroes have fanned out and the health bars exist:

```csharp
var bars = Object.FindObjectsByType<UnitHealthBar>(FindObjectsSortMode.None); // expect heroes+enemies
// also read each hero/enemy transform.position to compute a capture frame
```

Then `Capture2DScene` on the units' bounding box (step in the framing section).

### 5. Apply an effect to validate feedback
To confirm the HP bar reacts and the impact juice fires, drive the real feedback path. Units
expose `ICombatUnit` (`DisplayName`, `Stats`, `IsAlive`, `IsHero`, `Transform`, …). `Stats`
(`Assets.Scripts.Rooms.Stats`) has public `Health`/`MaxHealth`. `CombatFeedback` is a singleton:

```csharp
var enemy = room.Enemies.First(e => e != null && e.IsAlive);
enemy.Stats.Health = Mathf.Max(1, enemy.Stats.Health - dmg);
CombatFeedback.Instance.PlayImpact(enemy, dmg, 1f);   // (ICombatUnit target, int damage, float punch)
```

`UnitHealthBar` refreshes on a ~0.2s throttle, so the next capture shows the bar recoloured
(green→red as HP drops). `PlayImpact` flashes the struck unit white and shakes the camera.

> This mutates state directly for a **visual smoke-test**. To exercise the *turn system*
> (damage math, CTB order, floating numbers, hit-stop), instead route through the real hero
> turn — the flow is `RoomActionUI` → `CombatManager.RequestAttackTargets` /
> `SubmitAttackAction` → `ExecuteHeroTurn`/`ExecuteAttack` (see the Rooms + Combat guides).

### 6. Drive the *real* combat UI (Fight → command menu → pickers)

To exercise the genuine turn flow (not `StartCombat` directly), drive the combat UI the way a
player does. *Rewritten 2026-09-28:* the letter hotkeys this section used to document (F/R on the
start bar, A/M/D/S on the hero bar) were removed from `RoomActionUI`, and Draw no longer exists
(scrapped 2026-09-04, `docs/plans/SPECIALIZATION.md` §9b). The only letter key left in a dungeon
is **M** (the floor map); everything else is a cursor.

**The Fight / Flee bar → press the button.** Send a `NavigationSubmitEvent` to `fight-btn` (or
`flee-btn`) - gotcha 14. That is the same path Enter takes through the bar's `KeyboardNavigator`.

```csharp
foreach (var doc in Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Exclude))
{
    var b = doc.rootVisualElement?.Q<Button>("fight-btn");
    if (b != null)
    {
        using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
    }
}
```

**The hero command menu → ↑/↓ + Enter.** The menu is a cursor over rows built per hero
(Attack / Ability / Summon / Item / Inspect / Skip; unavailable ones greyed). `OnCombatHotkey`
handles **↑/↓** (`MoveCommandCursor`) and **Enter / Keypad Enter / Space** (`ConfirmCommand`) while
`hero-bar` is shown. Send a `KeyDownEvent` to the `RoomActionUI` root; two things are required:

1. **Focus.** UI Toolkit routes `KeyDownEvent` to the panel's **focused** element. The root is
   `focusable` and focuses itself when a bar appears; from the MCP, `root.Focus()` first.
2. **A later frame than the one that showed the bar.** The guards read `resolvedStyle.display`,
   which only updates after a layout pass, so split "advance" and "press" into separate commands.

The pickers that follow (attack target, ability slot, item, inspect target - `MagicSelectionUI`)
are dynamic lists. Finish them by calling the method the row calls, below.

**Or skip the menu and submit directly** - the right call for anything that is not *about* the
menu. These are what the pickers call, so the resolution is the real one:

| action | call |
|---|---|
| Attack | `CombatManager.SubmitAttackAction(target)` |
| Ability | `CombatManager.SubmitCastAction(magic, slotIndex, caster, targets)` - resolves through `EffectResolver` (combos, buffs, elements) and spends a charge |
| Item | `CombatManager.SubmitUseItemAction(item, target)` |
| Summon | `CombatManager.SubmitSummonAction(slot)` |
| Skip | `CombatManager.SubmitHeroAction(HeroAction.Skip)` |
| Inspect | `CombatManager.RequestInspectTargets(hero, enemies)` - free, opens the page; hide `hero-bar` yourself first or the menu draws over it (the real command does) |

**An auto-player for a whole fight.** Subscribe to `CombatManager.OnHeroTurnStarted` and submit
from the handler. To *watch* the fight, subscribe to the fight's event stream once it has started -
`CombatManager.Instance.Events.Subscribe<UnitDefeated>(...)`, `<TurnEnded>`, `<AbilityUsed>`,
`<HealthChange>` - and to `Assets.Scripts.Events.GameEvents` for kills, rewards and the fight's end
(`EnemyDefeated`, `CurrencyChanged`, `XpAwarded`, `ItemAcquired`, `CombatFinished`); see
`docs/plans/EVENTS.md`. Static handlers in the command survive until play mode ends.
`HealthOps.Damage(unit, n, new HealthSource(null, HealthCause.Attack), cm.Events)` is the honest way
to wound a unit from a command (it fills an Ultra gauge like a real hit - how the Sacrifice was
checked on 2026-10-07). `Time.timeScale` speeds the fight up (hit-flashes run on unscaled time,
so a very high scale can outrun them). This is how the threat system was checked - one hero attacking,
one skipping, logging `CombatManager.ThreatOf(hero)` and who each enemy hit:

```csharp
internal static class Driver
{
    public static void OnHero(ICombatUnit unit)
    {
        var cm = CombatManager.Instance;
        if (unit.DisplayName == "Warrior") { cm.SubmitAttackAction(cm.GetAliveEnemies().First()); }
        else { cm.SubmitHeroAction(HeroAction.Skip); }
    }
    public static void OnTurn(TurnEnded e) { Debug.Log("[Drive] " + e.Unit.DisplayName + " done"); }
}
// Execute: press Fight, then cm.OnHeroTurnStarted += Driver.OnHero; cm.Events.Subscribe<TurnEnded>(Driver.OnTurn);
```

> ### ⚠️ `worldBound` is NOT `panel.Pick`'s coordinate space
> Clicking `element.worldBound.center` works *sometimes*, which is worse than never. Measured on the
> room action bar: a button with visual bounds `x 1153..1272` was only pickable at `x 1143..1208` -
> about 55% of the width, shifted left. The panel's scale mode maps layout space to screen space, and
> `Pick` wants the latter. A pick at the visual centre returns the **parent**, the dispatch goes to
> the parent, and the click silently does nothing.
>
> Don't compute the point - **search for it**, and assert you found one:
> ```csharp
> var b = btn.worldBound;
> Vector2 hit = Vector2.zero; bool found = false;
> for (float x = b.xMin - 40f; x <= b.xMax + 40f && !found; x += 2f)
> for (float y = b.yMin - 40f; y <= b.yMax + 40f && !found; y += 2f)
>     if (panel.Pick(new Vector2(x, y)) == btn) { hit = new Vector2(x, y); found = true; }
> ```
> then dispatch to `panel.Pick(hit)`. If `found` is false, the button is genuinely unreachable -
> that is the real dead-click bug, and it looks identical to this coordinate mismatch, so always
> report which one you measured.

> **Gotcha — don't leave the picker open.** `MagicSelectionUI` closes its list/target panels when
> *its own* rows are clicked. Opening a picker through the menu and then finishing with a `Submit*`
> call leaves it open; it force-closes on `OnHeroTurnStarted` and `OnCombatEnded` as a safeguard,
> but the clean way is to call `Submit*` **without** opening the picker at all.

> **An empty loadout greys Ability out.** Abilities come from the sphere grid and the hub loadout,
> so a hero with no charged slot shows **Ability** disabled. The sandbox (`docs/SANDBOX.md`) is the
> quick way to a hero with abilities in their slots.

---

## UI Toolkit keyboard focus & navigation (the deepest rabbit hole)

Combat uses cursor-driven selection lists (command menu in `RoomActionUI`, pickers in
`MagicSelectionUI`) navigable by keyboard/controller. UITK's focus model has sharp edges — these
cost the most time to work out, and the MCP tools *hide* the bug, so read this before touching it.

**How it actually works in this game:**
- Keyboard events route to the panel's **focused element**. Each combat UITK list makes its panel
  root `focusable` and `Focus()`es it, registers `KeyDownEvent` for the actual nav (Up/Down move a
  `▸` cursor over code-built rows; Enter confirms; Esc/Backspace = back), and renders selection via
  a `--selected` USS class — *not* via UITK's built-in focus ring.
- **Two things steal focus and kill arrows after one press** — both must be handled:
  1. **`ScrollView` is `focusable` by default.** The first arrow's `NavigationMoveEvent` moves
     focus onto the ScrollView. Fix: set the picker scrolls (and row Buttons, Back buttons)
     `focusable = false`.
  2. **Every `UIDocument` root is focusable, and arrow-nav hops focus between panels.** The
     command menu lost focus to the *idle MagicSelection panel's root* (a different UIDocument).
     Fix: **only ONE panel root may be `focusable` at a time** — each panel sets its root
     `focusable = true` only while it is actively driving nav, and `false` when idle
     (`MagicSelectionUI` toggles it in `BeginNavigation` / `ReleaseFocus`).
- **`evt.StopPropagation()` on `NavigationMoveEvent` does NOT stop the focus move** (the focus
  controller acts before/around the bubble handler). Removing the focus *targets* (the two fixes
  above) is what actually works; the StopPropagation callbacks are belt-and-suspenders.

**Why MCP testing is deceptive here:** `element.SendEvent(keyDownEvent)` **routes keyboard events
to the panel's focused element, not to the element you call `SendEvent` on.** So dispatching arrow
`KeyDownEvent`s to a root "works" in MCP as long as that root happens to be focused — which
completely masks the real-keyboard focus-blur bug. To actually reproduce/verify it:

```csharp
root.Focus();
var fc = root.panel.focusController;
bool before = fc.focusedElement == root;
using (var e = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Down)) { root.SendEvent(e); }
bool after = fc.focusedElement == root;   // BUG if this flipped to false (focus escaped)
// Log fc.focusedElement's (VisualElement).name to see WHERE it went — e.g. another
// UIDocument's "...-container" root reveals the cross-panel focus theft.
```

Dispatch a real `NavigationMoveEvent` (what a physical arrow generates) and assert
`focusController.focusedElement` stays put — that's the only MCP check that catches the bug.

---

## What "verified" looked like (baseline)

A healthy `MainGameScene` combat capture shows: heroes fanned out into the room; a **green
HP bar** floating above every hero and enemy; a **status/intent icon row** under units
(enemy shows a next-action intent glyph from `CombatManager.PredictIntent`); and, after a hit,
the struck unit's bar shrinking and shifting **green→orange→red**. If a capture is blank white,
the region coordinates are wrong (or you used `Camera_Capture`) — not a rendering failure.

## Quick reference — APIs used

- `GameManager.Instance.Party` → `.CurrentRoom`, `.Heroes`, `.transform.position`
- `Party.PlaceAtDoor(Door, Room fromRoom)`, `Party.PlaceInRoom(Room)`
- `Room.Doors`, `Room.Enemies`, `Room.RoomIndex`, `Room.GetCenter()`
- `Door.GetOtherRoom(Room current)`, `Door.OnMouseDown()` (via `SendMessage`)
- `CombatManager.StartCombat(Party, Room)`, `.InCombat`, `.PredictIntent(Enemy)`
- `CombatManager.SubmitAttackAction(target)`, `.SubmitCastAction(magic, slot, caster, targets)`,
  `.SubmitUseItemAction(item, target)`, `.SubmitSummonAction(slot)`,
  `.SubmitHeroAction(HeroAction.Skip)`, `.RequestInspectTargets(hero, enemies)`, `.GetAliveEnemies()`,
  `.ThreatOf(unit)`, `.Events` (the fight's `CombatEvents`, null outside one); event `OnHeroTurnStarted`
- Combat keys (`RoomActionUI.OnCombatHotkey`): Fight/Flee bar and hero command menu are cursors -
  ↑/↓ + Enter/Space, sent as `KeyDownEvent` to the focused root; **M** opens the floor map. No letter
  hotkeys for commands any more (removed); press `fight-btn` with a `NavigationSubmitEvent`
- `DungeonManager.Instance.MagicState` — equipped slots; `FirstEmptySlot`, `GetSlots(heroKey)`
- `CombatFeedback.Instance.PlayImpact(ICombatUnit, int, float)`, `.KillWithEffect(GameObject)`
- `UnitHealthBar` (namespace `Assets.Scripts.Combat`) — auto-added by `EnsureHealthBars`
- `Stats` (namespace `Assets.Scripts.Rooms`) — public `Health`, `MaxHealth`, `Attack`, `Defense`, `Agility`
- Finding objects (Unity 6): `Object.FindAnyObjectByType<T>(FindObjectsInactive.Include)`,
  `Object.FindObjectsByType<T>(FindObjectsSortMode.None)` (the old `FindObjectOfType` is deprecated)
- `Application.runInBackground = true` — **required** after entering play so frames tick while
  the editor is unfocused; check `Time.frameCount` is advancing before waiting on coroutines
