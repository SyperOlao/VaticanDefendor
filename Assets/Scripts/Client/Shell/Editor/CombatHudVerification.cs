using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using VaticanDefendor;
using VaticanDefendor.Client.Shell;
using VaticanDefendor.Combat;
using VaticanDefendor.Maps;
using VaticanDefendor.Movement;
using VaticanDefendor.Session;

public static class CombatHudVerification
{
    public static void VerifyInactiveButton()
    {
        GameObject Parent = new GameObject("Inactive palette verification");
        Parent.SetActive(false);
        try
        {
            var Button = CombatUIFactory.Button(Parent.transform, "Build", "Build", Vector2.zero,
                Vector2.zero, new Vector2(140, 72), TMPro.TMP_Settings.defaultFontAsset);
            Require(Button.image != null && Button.targetGraphic == Button.GetComponent<UnityEngine.UI.Image>(),
                "Inactive palette button has no graphic before Awake.");
            Button.image.color = Color.white;
            Debug.Log("[CombatHudVerification] PASS inactive palette button initialization.");
        }
        finally { UnityEngine.Object.DestroyImmediate(Parent); }
    }

    private static string _state = "Not started";
    private static readonly List<string> _checks = new List<string>();
    private static ClientShellView _view;
    private static Touchscreen _touchscreen;
    private static World _server;
    private static Entity _hero;
    private static Vector2 _origin;
    private static Vector2 _walking;

    public static string Start()
    {
        _view = Array.Find(UnityEngine.Object.FindObjectsByType<ClientShellView>(), View =>
            View.GetComponentInChildren<ClientJoystickGraphic>() != null);
        Require(EditorApplication.isPlaying && _view != null, "A connected game view is required.");
        _server = (World)typeof(RiverNetworkPlayVerification).GetField("_server", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        using EntityQuery Heroes = _server.EntityManager.CreateEntityQuery(typeof(HeroActionState), typeof(HeroMoveInput));
        _hero = Heroes.GetSingletonEntity();
        _checks.Clear();
        _state = "Running";
        _view.StartCoroutine(Run());
        return _state;
    }

    public static object Status()
    {
        return new { State = _state, Checks = _checks.ToArray(), Frame = Time.frameCount };
    }

    private static IEnumerator Run()
    {
        _touchscreen = InputSystem.AddDevice<Touchscreen>("CombatHudVerificationTouchscreen");
        try
        {
            Canvas.ForceUpdateCanvases();
            ClientJoystickGraphic Joystick = _view.GetComponentInChildren<ClientJoystickGraphic>();
            ClientPointerSurface Surface = Joystick.GetComponent<ClientPointerSurface>();
            RectTransform Area = Joystick.rectTransform;
            Require(Joystick.DefaultCenter.x > Area.rect.center.x, "The resting joystick is not on the right.");
            Require(!_view.CanStartMapSwipe(RectTransformUtility.WorldToScreenPoint(null, Area.TransformPoint(Joystick.DefaultCenter))),
                "The map swipe zone overlaps the joystick center.");
            Check("Default joystick is on the right and its center belongs to combat input");
            _origin = RectTransformUtility.WorldToScreenPoint(null, Area.TransformPoint(Area.rect.min + new Vector2(190, 300)));
            float Scale = _view.GetComponent<Canvas>().scaleFactor;
            _walking = _origin + Vector2.left * 36 * Scale;
            var Hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = _origin }, Hits);
            Require(Hits.Count > 0 && Hits[0].gameObject == Joystick.gameObject, "The combat graphic does not receive pointer raycasts.");
            Check("Combat raycast reaches the joystick");
            RiverMapConfiguration Map = RiverMapAccess.Get(_server.EntityManager);
            _server.EntityManager.SetComponentData(_hero, LocalTransform.FromPosition(RiverMapAccess.Position(Map, new float2(-5, -7))));
            yield return new WaitForSecondsRealtime(0.3f);
            float3 StartPosition = _server.EntityManager.GetComponentData<LocalTransform>(_hero).Position;
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
            yield return new WaitForSecondsRealtime(0.1f);
            Require(Surface.IsGestureActive, "The Input System touch did not start a joystick gesture.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, _walking);
            yield return new WaitForSecondsRealtime(0.5f);
            HeroMoveInput WalkingInput = _server.EntityManager.GetComponentData<HeroMoveInput>(_hero);
            Require(WalkingInput.Direction.x < -0.2f && WalkingInput.Run == 0, "Walking input was not received by the server.");
            Require(math.distance(StartPosition, _server.EntityManager.GetComponentData<LocalTransform>(_hero).Position) > 0.2f,
                "The server hero did not move from the real joystick touch.");
            Check("Real touch drives server walking");
            Capture("Walking");
            Vector2 OriginalCenter = Surface.GestureOrigin;
            Touch(2, UnityEngine.InputSystem.TouchPhase.Began, _origin + Vector2.right * 180 * Scale);
            yield return new WaitForSecondsRealtime(0.1f);
            Require(Surface.GestureOrigin == OriginalCenter, "A second combat finger stole the first gesture.");
            Touch(2, UnityEngine.InputSystem.TouchPhase.Ended, _origin + Vector2.right * 180 * Scale);
            Check("Second combat finger preserves the active gesture");
            float BeforeSprint = _server.EntityManager.GetComponentData<HeroCombatStamina>(_hero).Current;
            Vector2 SprintPosition = _origin + Vector2.left * 95 * Scale;
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, SprintPosition);
            yield return new WaitForSecondsRealtime(0.25f);
            Require(_server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Run != 0, "The outer ring did not request running.");
            Require(_server.EntityManager.GetComponentData<HeroCombatStamina>(_hero).Current < BeforeSprint, "Running did not consume stamina.");
            Check("Outer ring drives running and stamina consumption");
            Capture("Running");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, SprintPosition);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(!Surface.IsGestureActive && math.lengthsq(_server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Direction) < 0.01f,
                "Releasing the joystick did not stop movement.");
            Check("Pointer release stops movement");
            RectTransform Split = (RectTransform)_view.transform.Find("PhoneSafeArea/SplitContainer");
            RectTransform Divider = (RectTransform)Split.Find("CurtainHandle");
            Vector2 DividerPoint = RectTransformUtility.WorldToScreenPoint(null, Divider.TransformPoint(Divider.rect.center));
            float SplitBottom = RectTransformUtility.WorldToScreenPoint(null, Split.TransformPoint(Split.rect.min)).y;
            float SplitTop = RectTransformUtility.WorldToScreenPoint(null, Split.TransformPoint(Split.rect.max)).y;
            float OriginalFraction = 1 - Divider.anchorMin.y;
            using var ServerClock = _server.EntityManager.CreateEntityQuery(typeof(RunSimulationTime), typeof(RunActivityState));
            var Client = (World)typeof(RiverNetworkPlayVerification).GetField("_client", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            using var ClientClock = Client.EntityManager.CreateEntityQuery(typeof(RunActivityState));
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, DividerPoint);
            yield return new WaitForSecondsRealtime(0.1f);
            foreach (float Fraction in new[] { 0.4f, 0.35f, 0.7f, 0.1f, OriginalFraction })
            {
                DividerPoint.y = Mathf.Lerp(SplitBottom, SplitTop, 1 - Fraction);
                Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, DividerPoint);
                yield return new WaitForSecondsRealtime(0.15f);
                Require(Mathf.Abs(1 - Divider.anchorMin.y - Mathf.Clamp(Fraction, 0.2f, 0.5f)) < 0.005f,
                    "The divider lost continuous touch capture or ignored its bounds.");
                Require(!ServerClock.GetSingleton<RunActivityState>().bMapSlowMotion &&
                    !ClientClock.GetSingleton<RunActivityState>().bMapSlowMotion,
                    "Dragging the divider started slow motion without a swipe.");
            }
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, DividerPoint);
            yield return new WaitForSecondsRealtime(0.1f);
            Check("Divider follows one continuous touch in both directions and clamps to 20-50 percent");
            Check("The divider alone never starts slow motion");
            Transform TacticalMap = Split.Find("TacticalMap");
            Transform Palette = TacticalMap.Find("BuildingPalette");
            Transform Hammer = TacticalMap.Find("OpenConstruction");
            Transform Selection = TacticalMap.Find("CancelSelection");
            Require(Hammer.gameObject.activeInHierarchy && !Palette.gameObject.activeSelf, "The map did not start with the catalog closed.");
            yield return Tap(Hammer);
            Require(Palette.gameObject.activeInHierarchy && !Hammer.gameObject.activeSelf, "The hammer did not open the catalog.");
            Capture("ConstructionGrid");
            yield return Tap(Palette.Find("CloseConstruction"));
            Require(!Palette.gameObject.activeSelf && !Selection.gameObject.activeSelf, "Closing the catalog selected a building.");
            Check("Hammer opens the construction grid and close returns to the map without selecting");
            const float CustomFraction = 0.35f;
            _view.DragDivider(new Vector2(DividerPoint.x, Mathf.Lerp(SplitBottom, SplitTop, 1 - CustomFraction)));
            yield return new WaitForSecondsRealtime(0.2f);
            using var NetworkRate = _server.EntityManager.CreateEntityQuery(typeof(Unity.NetCode.ClientServerTickRate));
            int TickRate = NetworkRate.GetSingleton<Unity.NetCode.ClientServerTickRate>().SimulationTickRate;
            foreach (bool bExpanded in new[] { true, false })
            {
                Vector2 SwipeLocal = Joystick.DefaultCenter + Vector2.right * 90;
                float SwipeDirection = 1;
                float ExpectedFraction = 0.2f;
                if (bExpanded)
                {
                    SwipeLocal = Joystick.DefaultCenter + Vector2.up * 130;
                    SwipeDirection = -1;
                    ExpectedFraction = 0.5f;
                }
                Vector2 SwipeStart = RectTransformUtility.WorldToScreenPoint(null, Area.TransformPoint(SwipeLocal));
                Require(_view.CanStartMapSwipe(SwipeStart), "The point beside or above the joystick is outside the map swipe zone.");
                Touch(1, UnityEngine.InputSystem.TouchPhase.Began, SwipeStart);
                yield return new WaitForSecondsRealtime(0.1f);
                Require(!Surface.IsGestureActive, "The map swipe started the combat joystick.");
                Vector2 SwipeEnd = SwipeStart + Vector2.up * (_view.MapSwipeDistance * 1.25f * SwipeDirection);
                Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, SwipeEnd);
                yield return new WaitForSecondsRealtime(0.2f);
                Require(Mathf.Abs(1 - Divider.anchorMin.y - ExpectedFraction) < 0.005f &&
                    math.lengthsq(_server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Direction) < 0.01f &&
                    _view.Gameplay.Action.ChargeProgress < 0.01f, "The map swipe missed its target size or leaked combat input.");
                Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, SwipeEnd);
                yield return new WaitForSecondsRealtime(0.1f);
                if (bExpanded)
                {
                    Require(ServerClock.GetSingleton<RunActivityState>().Speed == 0.2f &&
                        ClientClock.GetSingleton<RunActivityState>().Speed == 0.2f,
                        "Map slow motion did not reach both peers.");
                    RunSimulationTime BeforeWait = ServerClock.GetSingleton<RunSimulationTime>();
                    yield return new WaitForSecondsRealtime(2.5f);
                    RunSimulationTime AfterWait = ServerClock.GetSingleton<RunSimulationTime>();
                    double Unscaled = (AfterWait.Tick - BeforeWait.Tick) / (double)TickRate;
                    Require(Unscaled > 2 && Math.Abs(AfterWait.ElapsedSeconds - BeforeWait.ElapsedSeconds - Unscaled * 0.2) < 0.001 &&
                        ClientClock.GetSingleton<RunActivityState>().Speed == 0.2f,
                        "The map slowdown expired before movement.");
                    Check("Swipe holds both peers at 20 percent beyond the previous timeout");
                }
                yield return Tap(Hammer);
                var Grid = Palette.GetComponent<UnityEngine.UI.GridLayoutGroup>();
                Require(Grid.constraintCount == 4 && Palette.GetComponentsInChildren<UnityEngine.UI.Button>().Length == 8,
                    "The catalog must show all seven offers and close in four columns.");
                foreach (UnityEngine.UI.Button Card in Palette.GetComponentsInChildren<UnityEngine.UI.Button>())
                {
                    var Corners = new Vector3[4];
                    ((RectTransform)Card.transform).GetWorldCorners(Corners);
                    foreach (Vector3 Corner in Corners)
                    {
                        Require(RectTransformUtility.RectangleContainsScreenPoint((RectTransform)Palette,
                            RectTransformUtility.WorldToScreenPoint(null, Corner)), "A building card is outside the visible grid.");
                    }
                }
                yield return Tap(Palette.Find("HealingShrine"));
                Require(!Palette.gameObject.activeSelf && Selection.gameObject.activeInHierarchy,
                    "Choosing the last building did not return to placement on the map.");
                yield return Tap(Selection);
                Require(!Selection.gameObject.activeSelf && Hammer.gameObject.activeInHierarchy, "Cancel did not clear the selection.");
            }
            Check("All offers fit at both map limits and the last offer can be selected and canceled");
            Check("Swipe down above the joystick expands the map; swipe up beside it collapses without movement or charging");
            _view.DragDivider(new Vector2(DividerPoint.x, Mathf.Lerp(SplitBottom, SplitTop, 0.6f)));
            yield return new WaitForSecondsRealtime(0.2f);
            Require(ServerClock.GetSingleton<RunActivityState>().bMapSlowMotion &&
                ClientClock.GetSingleton<RunActivityState>().bMapSlowMotion,
                "The building catalog, upward swipe or divider canceled slow motion.");
            _view.SwipeMap(true);
            Vector2 StickCenter = RectTransformUtility.WorldToScreenPoint(null, Area.TransformPoint(Joystick.DefaultCenter));
            Vector2 StickWalk = StickCenter + Vector2.left * 36 * Scale;
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, StickCenter);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(ServerClock.GetSingleton<RunActivityState>().bMapSlowMotion && Mathf.Abs(Divider.anchorMin.y - 0.5f) < 0.005f,
                "Touching the stick without movement canceled slow motion.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, StickWalk);
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!ServerClock.GetSingleton<RunActivityState>().bMapSlowMotion &&
                !ClientClock.GetSingleton<RunActivityState>().bMapSlowMotion &&
                Mathf.Abs(1 - Divider.anchorMin.y - CustomFraction) < 0.005f &&
                _server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Direction.x < -0.2f,
                "First movement did not restore the previous map size and normal speed while walking.");
            Check("Only stick movement ends slow motion and restores the original split without losing input");
            _view.SwipeMap(true);
            yield return new WaitForSecondsRealtime(0.2f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, StickWalk);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(ServerClock.GetSingleton<RunActivityState>().bMapSlowMotion,
                "Movement held before activation or its release ended slow motion.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, StickCenter);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, StickWalk);
            yield return new WaitForSecondsRealtime(0.2f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, StickWalk);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(!ServerClock.GetSingleton<RunActivityState>().bMapSlowMotion, "A new movement failed to resume gameplay.");
            Check("The swipe waits for new movement after activation");
            _view.DragDivider(new Vector2(DividerPoint.x, Mathf.Lerp(SplitBottom, SplitTop, 1 - OriginalFraction)));
            HeroActionState Action = _server.EntityManager.GetComponentData<HeroActionState>(_hero);
            Action.Combo = Action.ComboRequired;
            Action.ComboIdle = 0;
            Action.SpecialRemaining = 0;
            _server.EntityManager.SetComponentData(_hero, Action);
            yield return new WaitForSecondsRealtime(0.25f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
            yield return new WaitForSecondsRealtime(_view.ChargeSeconds + 0.35f);
            Require(_view.IsSpecialCharged, "Center hold did not charge the special ability.");
            Check("Center hold charges the special ability from server state");
            Capture("SpecialCharged");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, _origin + Vector2.right * 36 * Scale);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(_view.IsSpecialCharged && math.lengthsq(_server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Direction) < 0.01f,
                "Moving between the center and the outer zone discarded the ready charge or moved the hero.");
            Check("Ready special survives between gesture zones");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, _origin + Vector2.right * 65 * Scale);
            yield return new WaitForSecondsRealtime(0.25f);
            Require(_server.EntityManager.GetComponentData<HeroActionState>(_hero).SpecialUses > Action.SpecialUses,
                "Dragging the charged center did not execute the special ability.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _origin + Vector2.right * 65 * Scale);
            Check("Charged drag executes the server special ability");
            yield return new WaitForSecondsRealtime(1.1f);

            ClientWeaponWheel Wheel = _view.GetComponentInChildren<ClientWeaponWheel>(true);
            RectTransform Dock = (RectTransform)_view.GetComponentInChildren<ClientWeaponDockGraphic>().transform.Find("EquippedWeapon");
            Vector2 DockPoint = RectTransformUtility.WorldToScreenPoint(null, Dock.TransformPoint(Dock.rect.center));
            Rect Bounds = Wheel.rectTransform.rect;
            Vector2 WheelCenter = new Vector2(Bounds.center.x, Mathf.Lerp(Bounds.yMin, Bounds.yMax, 0.30f));
            Vector2 AxeSector = RectTransformUtility.WorldToScreenPoint(null,
                Wheel.rectTransform.TransformPoint(WheelCenter + new Vector2(-54, 35)));
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, DockPoint);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, AxeSector);
            yield return new WaitForSecondsRealtime(0.15f);
            Require(Wheel.gameObject.activeInHierarchy &&
                _server.EntityManager.GetComponentData<HeroActionState>(_hero).ActiveSlot == 0,
                "The weapon wheel did not open, or applied selection before release.");
            Capture("WeaponWheel");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, AxeSector);
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!Wheel.gameObject.activeSelf &&
                _server.EntityManager.GetComponentData<HeroActionState>(_hero).ActiveSlot == 2 &&
                _view.Gameplay.Action.ActiveSlot == 2, "Releasing the weapon sector did not equip its slot on both peers.");
            Check("Weapon wheel release equips the selected slot on both peers");

            Vector2 SwordSector = RectTransformUtility.WorldToScreenPoint(null,
                Wheel.rectTransform.TransformPoint(WheelCenter + new Vector2(54, 35)));
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, DockPoint);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, SwordSector);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Canceled, SwordSector);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(!Wheel.gameObject.activeSelf && _server.EntityManager.GetComponentData<HeroActionState>(_hero).ActiveSlot == 2,
                "A canceled weapon gesture equipped its highlighted sector.");
            Check("Canceled weapon gesture preserves the equipped slot");

            Action = _server.EntityManager.GetComponentData<HeroActionState>(_hero);
            Action.Combo = Action.ComboRequired;
            Action.ComboIdle = 0;
            _server.EntityManager.SetComponentData(_hero, Action);
            yield return new WaitForSecondsRealtime(0.2f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
            yield return new WaitForSecondsRealtime(_view.ChargeSeconds + 0.3f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _origin);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(_server.EntityManager.GetComponentData<HeroActionState>(_hero).DamageBonusRemaining > 0 &&
                _server.EntityManager.GetComponentData<HeroCombatStamina>(_hero).Current > 100,
                "Releasing a charged center did not execute the equipped axe defense.");
            Check("Charged center release activates the equipped defense");

            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, _walking);
            yield return new WaitForSecondsRealtime(0.1f);
            UnityEngine.UI.Button Menu = Array.Find(_view.GetComponentsInChildren<UnityEngine.UI.Button>(), Button => Button.name == "Menu");
            Menu.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.2f);
            Require(!Surface.IsGestureActive && !Surface.enabled, "Opening the menu did not cancel the joystick.");
            Check("Menu cancels movement and charge ownership");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _walking);
            var Previews = (List<GameObject>)typeof(ClientShellView)
                .GetField("_previews", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);
            GameObject DestroyedPreview = new GameObject("Destroyed construction preview verification");
            Previews.Add(DestroyedPreview);
            try
            {
                UnityEngine.Object.DestroyImmediate(DestroyedPreview);
                _view.CancelBuildGesture();
                Check("Construction cancellation tolerates an already destroyed preview");
            }
            finally
            {
                Previews.Remove(DestroyedPreview);
            }
            _state = "Passed";
            System.IO.File.WriteAllText("M:/Prototypes/VaticanDefendor/Builds/CombatHud/Checks.json", "[\"" + string.Join("\",\"", _checks) + "\"]");
            Debug.Log("[CombatHudVerification] PASS: real touch, walking, running, stamina, multi-touch, charge, special and cancellation.");
        }
        finally
        {
            _view.GetComponentInChildren<ClientJoystickGraphic>(true).GetComponent<ClientPointerSurface>().CancelInput();
            InputSystem.RemoveDevice(_touchscreen);
        }
    }

    private static IEnumerator Tap(Transform Target)
    {
        RectTransform Bounds = (RectTransform)Target;
        Vector2 Position = RectTransformUtility.WorldToScreenPoint(null, Bounds.TransformPoint(Bounds.rect.center));
        Touch(1, UnityEngine.InputSystem.TouchPhase.Began, Position);
        yield return new WaitForSecondsRealtime(0.1f);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, Position);
        yield return new WaitForSecondsRealtime(0.15f);
    }

    private static void Touch(int Identifier, UnityEngine.InputSystem.TouchPhase Phase, Vector2 Position)
    {
        InputSystem.QueueStateEvent(_touchscreen, new TouchState { touchId = Identifier, phase = Phase, position = Position, pressure = 1 });
    }

    private static void Capture(string Name)
    {
        System.IO.Directory.CreateDirectory("M:/Prototypes/VaticanDefendor/Builds/CombatHud");
        Texture2D Picture = ScreenCapture.CaptureScreenshotAsTexture();
        System.IO.File.WriteAllBytes("M:/Prototypes/VaticanDefendor/Builds/CombatHud/" + Name + ".png", Picture.EncodeToPNG());
        UnityEngine.Object.Destroy(Picture);
    }

    private static void Require(bool Condition, string Message)
    {
        if (!Condition)
        {
            _state = "Failed: " + Message;
            throw new InvalidOperationException(Message);
        }
    }

    private static void Check(string Name)
    {
        _checks.Add(Name);
    }
}
