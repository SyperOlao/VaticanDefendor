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
using VaticanDefendor.Client.Presentation;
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
        ClientControlMode OriginalControlMode = ClientControlSettings.Mode;
        try
        {
            ClientControlSettings.Mode = ClientControlMode.MapSwipe;
            yield return new WaitForSecondsRealtime(0.2f);
            Canvas.ForceUpdateCanvases();
            ClientJoystickGraphic Joystick = _view.GetComponentInChildren<ClientJoystickGraphic>();
            ClientPointerSurface Surface = Joystick.GetComponent<ClientPointerSurface>();
            RectTransform Area = Joystick.rectTransform;
            Require(Joystick.DefaultCenter.x > Area.rect.center.x, "The resting joystick is not on the right.");
            Check("Default joystick is on the right");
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
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _walking);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(!Surface.IsGestureActive && !_view.MapExpanded &&
                math.lengthsq(_server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Direction) < 0.01f,
                "A stationary two-finger gesture opened the map or retained movement.");
            Check("A second combat finger cancels movement without opening the map on touch alone");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
            yield return new WaitForSecondsRealtime(0.1f);
            float BeforeSprint = _server.EntityManager.GetComponentData<HeroCombatStamina>(_hero).Current;
            // Dash back inland. A dash blocked by the riverbank costs no stamina.
            Vector2 SprintPosition = _origin + Vector2.right * 95 * Scale;
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, SprintPosition);
            float deadline = Time.realtimeSinceStartup + 1;
            while (Time.realtimeSinceStartup < deadline &&
                _server.EntityManager.GetComponentData<HeroCombatStamina>(_hero).Current >= BeforeSprint)
            {
                yield return null;
            }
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
            var map = (RectTransform)Split.Find("TacticalMap");
            var battle = (RectTransform)Split.Find("BattleViewport/BattleRenderSurface");
            var corners = new Vector3[4];
            battle.GetWorldCorners(corners);
            Require(Vector2.Distance(corners[0], Vector2.zero) < 2 &&
                Vector2.Distance(corners[2], new Vector2(UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height)) < 2,
                "The battle camera does not fill the display.");
            Require(!Split.Find("CurtainHandle").gameObject.activeSelf && map.anchorMin == Vector2.one &&
                map.rect.width == map.rect.height, "The minimap is not pinned in the upper right.");
            var stock = (RectTransform)Split.Find("Resource stock");
            var vitals = (RectTransform)Split.Find("BattleViewport/BattleVitals");
            Require(stock.GetComponent<UnityEngine.UI.Graphic>() == null && stock.anchoredPosition.y <=
                map.anchoredPosition.y - map.rect.height, "Resources should sit below the map without a plate.");
            Require(stock.anchoredPosition.x == map.anchoredPosition.x && stock.rect.width == map.rect.width,
                "The resource row should align with both edges of the minimap.");
            Require(vitals.anchorMax == Vector2.one && vitals.anchoredPosition.x == stock.anchoredPosition.x &&
                vitals.anchoredPosition.y <= stock.anchoredPosition.y - stock.rect.height &&
                vitals.rect.width == stock.rect.width, "Wave and church should align below the resources.");
            Require(vitals.Find("Wave") != null &&
                vitals.Find("Health") == null && vitals.Find("Stamina") == null, "Old top meters are still present.");
            foreach (var icon in stock.GetComponentsInChildren<ResourceIconGraphic>())
            {
                Require(icon.texture != null, "Missing resource artwork.");
                icon.rectTransform.GetWorldCorners(corners);
                Require(map.InverseTransformPoint(corners[0]).x >= map.rect.xMin - 0.1f &&
                    map.InverseTransformPoint(corners[2]).x <= map.rect.xMax + 0.1f,
                    "A resource icon extends outside the minimap width.");
            }
            Check("Minimap, unframed resources and wave stacked at the upper right");
            Require(vitals.Find("Next wave") == null && vitals.Find("Church integrity/Fill") != null,
                "Only church integrity should have a bar in the wave display.");
            if (_view.Gameplay.WavePhase == 0)
            {
                var countdown = vitals.Find("Countdown").GetComponent<TMPro.TMP_Text>();
                Require(countdown.isActiveAndEnabled && !string.IsNullOrEmpty(countdown.text),
                    "The initial wave countdown should remain visible.");
            }
            Capture("Battle");
            var image = battle.GetComponent<CombatRenderSurface>().Image;
            CombatHealth health = _server.EntityManager.GetComponentData<CombatHealth>(_hero);
            float originalHealth = health.Current;
            var stamina = _server.EntityManager.GetComponentData<HeroCombatStamina>(_hero);
            float originalStamina = stamina.Current;
            stamina.Current = 0;
            _server.EntityManager.SetComponentData(_hero, stamina);
            health.Current = health.Maximum * 0.12f;
            _server.EntityManager.SetComponentData(_hero, health);
            deadline = Time.realtimeSinceStartup + 2;
            do
            {
                _server.EntityManager.SetComponentData(_hero, stamina);
                yield return null;
            }
            while (Time.realtimeSinceStartup < deadline && (!image.material.HasProperty("_Severity") ||
                image.material.GetFloat("_Severity") < 0.5f || _view.Gameplay.Stamina >= _view.Gameplay.MaximumStamina * 0.25f));
            yield return new WaitForEndOfFrame();
            Require(image.material.HasProperty("_Severity") && image.material.GetFloat("_Severity") > 0.5f,
                "Low health did not grade the battle view.");
            Require(_view.Gameplay.Stamina < _view.Gameplay.MaximumStamina * 0.45f,
                "The exhaustion cue did not receive low server stamina.");
            using (var wounds = World.DefaultGameObjectInjectionWorld.EntityManager.CreateEntityQuery(typeof(CharacterWounds)))
            using (var parts = wounds.ToComponentDataArray<CharacterWounds>(Unity.Collections.Allocator.Temp))
            {
                bool injured = false;
                foreach (var part in parts)
                {
                    injured |= part.Value > 0.5f;
                }
                Require(injured, "No character mesh received the injury level.");
            }
            Check("Low stamina reaches the controls and wounds reach the skinned mesh");
            Capture("Wounded");
            stamina = _server.EntityManager.GetComponentData<HeroCombatStamina>(_hero);
            stamina.Current = originalStamina;
            _server.EntityManager.SetComponentData(_hero, stamina);
            health = _server.EntityManager.GetComponentData<CombatHealth>(_hero);
            health.Current = originalHealth;
            _server.EntityManager.SetComponentData(_hero, health);
            yield return new WaitForSecondsRealtime(0.5f);
            Require(!image.material.HasProperty("_Severity") || image.material.GetFloat("_Severity") == 0,
                "Healing did not restore the battle colors.");
            Check("Injury grading follows server health and clears on recovery");

            Vector2 mapSize = map.rect.size;
            var palette = Split.Find("BuildingPalette").GetComponent<UnityEngine.UI.ScrollRect>();
            Transform hammer = Split.Find("OpenConstruction");
            Transform selection = Split.Find("CancelSelection");
            Transform weapons = Split.Find("WeaponSelection");
            Transform sword = Split.Find("OpenWeapons");
            Require(hammer.gameObject.activeInHierarchy && sword.gameObject.activeInHierarchy && !_view.ChoicesOpen,
                "The catalog must start closed with both shortcuts.");
            yield return Tap(hammer);
            Require(palette.isActiveAndEnabled && palette.content.childCount == 7 &&
                !hammer.gameObject.activeSelf && sword.gameObject.activeInHierarchy, "Expected only the weapon switch.");
            var catalog = (RectTransform)palette.transform;
            Require(catalog.anchoredPosition.y + catalog.rect.height <= Split.rect.height +
                vitals.anchoredPosition.y - vitals.rect.height, "The construction slider covers the wave.");
            yield return new WaitForSecondsRealtime(0.1f);
            Capture("ConstructionSlider");
            Vector3 switchPosition = sword.position;
            yield return Tap(sword);
            Require(!palette.isActiveAndEnabled && weapons.gameObject.activeInHierarchy &&
                !sword.gameObject.activeSelf && hammer.gameObject.activeInHierarchy && hammer.position == switchPosition,
                "Expected only the construction switch at the same position.");
            yield return Tap(hammer);
            Require(palette.isActiveAndEnabled && !weapons.gameObject.activeSelf && !selection.gameObject.activeSelf,
                "Switching back selected an item or left the weapon list open.");
            Check("A single fixed button switches between choices in both directions");
            yield return ScrollToEnd(palette);
            using var serverClock = _server.EntityManager.CreateEntityQuery(typeof(RunActivityState));
            Require(!serverClock.GetSingleton<RunActivityState>().bMapSlowMotion && !Surface.IsGestureActive &&
                palette.isActiveAndEnabled && !selection.gameObject.activeSelf && map.rect.size == mapSize,
                "Scrolling leaked input into the battle or minimap.");
            yield return Tap(palette.content.GetChild(palette.content.childCount - 1));
            Require(!_view.ChoicesOpen && selection.gameObject.activeInHierarchy && hammer.gameObject.activeInHierarchy &&
                sword.gameObject.activeInHierarchy, "Building selection did not close the list and restore both shortcuts.");
            var selectedIcon = Array.Find(selection.GetComponentsInChildren<UnityEngine.UI.RawImage>(),
                icon => icon.transform.parent == selection);
            Require(selectedIcon != null && selectedIcon.rectTransform.rect.width == selectedIcon.rectTransform.rect.height,
                "Selected building artwork is missing or stretched.");
            Capture("SelectedBuilding");
            yield return Tap(selection);
            Require(!selection.gameObject.activeSelf, "Cancel did not clear the selection.");
            Check("Fullscreen battle, static minimap, category switch, scroll and cancel");

            yield return Tap(map);
            Require(_view.MapExpanded && _view.transform.Find("CloseMap").gameObject.activeInHierarchy,
                "Tapping the minimap should open the full-screen map.");
            map.GetWorldCorners(corners);
            Require(Vector2.Distance(corners[0], Vector2.zero) < 2 &&
                Vector2.Distance(corners[2], new Vector2(UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height)) < 2,
                "Expanded map does not cover the display.");
            Capture("ExpandedMap");
            Vector2 center = RectTransformUtility.WorldToScreenPoint(null, map.TransformPoint(map.rect.center));
            Camera mapCamera = map.Find("TacticalMapCanvas").GetComponent<CombatRenderSurface>().OutputCamera;
            yield return Tap(hammer);
            yield return new WaitForSecondsRealtime(0.1f);
            Require(_view.MapExpanded && palette.isActiveAndEnabled && !sword.gameObject.activeInHierarchy,
                "Expanded map should expose only the construction palette.");
            Capture("MapPalette");
            yield return Tap(palette.content.Find("Tower"));
            Require(_view.MapBuilding && selection.gameObject.activeInHierarchy && !_view.ChoicesOpen,
                "Choosing a tower should keep the map open for placement.");
            var modelField = typeof(ClientShellView).GetField("_model", BindingFlags.Instance | BindingFlags.NonPublic);
            ClientConstructionSnapshot Construction() => ((ClientShellViewModel)modelField.GetValue(_view)).Construction;
            uint previousOperation = Construction().LastOperationId;
            Vector3 beforePan = mapCamera.transform.position;
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, center);
            yield return new WaitForSecondsRealtime(0.08f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, center + Vector2.right * 100 * Scale);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, center + Vector2.right * 100 * Scale);
            yield return new WaitForSecondsRealtime(0.1f);
            Require(_view.MapExpanded && mapCamera.transform.position != beforePan &&
                !Surface.IsGestureActive && !serverClock.GetSingleton<RunActivityState>().bMapSlowMotion,
                "Panning should move only the expanded map.");
            Require(Construction().LastOperationId == previousOperation, "Panning placed the selected tower.");
            Vector2 MapPoint(float x, float z)
            {
                Vector3 point = mapCamera.WorldToViewportPoint(new Vector3(x, 0, z));
                return RectTransformUtility.WorldToScreenPoint(null, map.TransformPoint(
                    map.rect.min + Vector2.Scale(point, map.rect.size)));
            }
            float originalSize = mapCamera.orthographicSize;
            Vector2 focus = center + new Vector2(0.18f * center.x, -0.15f * center.y);
            Vector3 anchor = mapCamera.ViewportToWorldPoint(new Vector3(focus.x / corners[2].x, focus.y / corners[2].y, 0));
            yield return PinchMap(focus, center.x * 0.24f, center.x * 0.48f);
            Require(Mathf.Abs(mapCamera.orthographicSize * 2 - originalSize) < 0.1f &&
                Vector2.Distance(MapPoint(anchor.x, anchor.z), focus) < 2,
                "Spreading two fingers should zoom into the point between them.");
            Require(_view.MapBuilding && Construction().LastOperationId == previousOperation,
                "Zooming placed or deselected the tower.");
            Capture("MapZoom");
            Vector2 towerPoint = MapPoint(1, -6);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, towerPoint);
            yield return new WaitForSecondsRealtime(0.12f);
            Capture("MapPlacement");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, towerPoint);
            yield return new WaitForSecondsRealtime(0.5f);
            Debug.Log($"[CombatHudVerification] Tower operation {Construction().LastOperationId} {Construction().LastOutcome}");
            Require(Construction().LastOperationId != previousOperation && _view.MapExpanded,
                "A tower tap should reach the server without closing the map.");
            previousOperation = Construction().LastOperationId;
            yield return Tap(hammer);
            yield return Tap(palette.content.Find("Wall"));
            Require(_view.DrawingMapWall, "Wall selection is missing on the map.");
            yield return PinchMap(center, center.x * 0.48f, center.x * 0.36f, true);
            Require(_view.DrawingMapWall && Construction().LastOperationId == previousOperation &&
                Mathf.Abs(mapCamera.orthographicSize * 1.5f - originalSize) < 0.1f,
                "Pinching in should zoom out without submitting a wall.");
            Check("Map pinch preserves focus, selection and resources in both release orders");
            Vector2 wallStart = MapPoint(-5, -4);
            Vector2 wallEnd = MapPoint(-5, -9);
            Vector3 beforeWall = mapCamera.transform.position;
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, wallStart);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, wallEnd);
            yield return new WaitForSecondsRealtime(0.1f);
            Capture("MapWall");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, wallEnd);
            yield return new WaitForSecondsRealtime(0.5f);
            Debug.Log($"[CombatHudVerification] Wall operation {Construction().LastOperationId} {Construction().LastOutcome} count {Construction().LastBuiltCount}");
            Require(_view.MapExpanded && mapCamera.transform.position == beforeWall &&
                Construction().LastOperationId != previousOperation, "Drawing a wall should submit a build without panning.");
            Capture("MapBuilt");
            yield return Tap(selection);
            Require(!_view.MapBuilding && _view.MapExpanded, "Cancel should return to map navigation.");
            Check("Expanded map sends tower and wall requests and cancels placement independently");
            yield return Tap(_view.transform.Find("CloseMap"));
            Require(!_view.MapExpanded && map.rect.size == mapSize, "Closing the map lost its minimap size.");
            yield return Tap(map);
            Require(Mathf.Approximately(mapCamera.orthographicSize, originalSize), "Reopening should restore the map overview.");
            yield return Tap(hammer);
            yield return PinchMap(center, center.x * 0.1f, center.x * 0.6f);
            Require(_view.MapExpanded && !_view.ChoicesOpen && Mathf.Abs(mapCamera.orthographicSize * 4 - originalSize) < 0.1f,
                "Map zoom should stop at 4x and keep the map open.");
            yield return PinchMap(center, center.x * 0.6f, center.x * 0.1f);
            Require(_view.MapExpanded && Mathf.Approximately(mapCamera.orthographicSize, originalSize),
                "Zooming out should stop at the original map size.");
            Check("Expanded map zoom limits and reset");
            yield return Tap(map);
            Require(!_view.MapExpanded && map.rect.size == mapSize, "Repeated tap did not restore the minimap.");
            Check("Fullscreen map opens, pans and closes with the button or a second tap");

            Vector2 CombatFocus = new Vector2(UnityEngine.Device.Screen.width * 0.4f, UnityEngine.Device.Screen.height * 0.45f);
            foreach (ClientControlMode ControlMode in new[] { ClientControlMode.MapSwipe, ClientControlMode.TapConstruction })
            {
                ClientControlSettings.Mode = ControlMode;
                yield return new WaitForSecondsRealtime(0.2f);
                yield return PinchMap(CombatFocus, center.x * 0.4f, center.x * 0.36f);
                Require(!_view.MapExpanded && !Surface.IsGestureActive,
                    "A small battle zoom-out should keep the battle visible and release both fingers.");
                yield return PinchMap(CombatFocus, center.x * 0.36f, center.x * 0.44f, true);
                Require(!_view.MapExpanded, "Spreading the combat fingers should not open the map.");
                previousOperation = Construction().LastOperationId;
                yield return PinchMap(CombatFocus, center.x * 0.44f, center.x * 0.16f,
                    ControlMode == ClientControlMode.TapConstruction);
                Require(_view.MapExpanded && !Surface.IsGestureActive && !_view.ChoicesOpen &&
                    Construction().LastOperationId == previousOperation &&
                    !serverClock.GetSingleton<RunActivityState>().bMapSlowMotion &&
                    math.lengthsq(_server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Direction) < 0.01f,
                    "Battle pinch should open the map without movement, construction or slow motion.");
                var CloseMap = (RectTransform)_view.transform.Find("CloseMap");
                var CloseCorners = new Vector3[4];
                CloseMap.GetWorldCorners(CloseCorners);
                Require(CloseMap.anchorMin == Vector2.right && CloseMap.anchorMax == Vector2.right &&
                    CloseCorners[0].y >= UnityEngine.Device.Screen.safeArea.yMin &&
                    CloseCorners[2].y < UnityEngine.Device.Screen.height * 0.5f &&
                    CloseCorners[2].x <= UnityEngine.Device.Screen.safeArea.xMax,
                    "The map close button must be inside the bottom-right safe area.");
                hammer.GetComponent<RectTransform>().GetWorldCorners(corners);
                Require(corners[0].y > CloseCorners[2].y, "Construction controls overlap the map close button.");
                Capture("BattlePinchMap" + ControlMode);
                yield return PinchMap(center, center.x * 0.2f, center.x * 0.3f);
                Require(_view.MapExpanded, "Map pinch after the transition closed the map.");
                yield return Tap(CloseMap);
                Require(!_view.MapExpanded && map.rect.size == mapSize,
                    "The bottom-right close button did not restore the minimap after battle pinch.");
                Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
                yield return new WaitForSecondsRealtime(0.1f);
                Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, _walking);
                yield return new WaitForSecondsRealtime(0.3f);
                Require(Surface.IsGestureActive && _server.EntityManager.GetComponentData<HeroMoveInput>(_hero).Direction.x < -0.2f,
                    "The joystick did not regain input after closing the pinched map.");
                Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _walking);
                yield return new WaitForSecondsRealtime(0.2f);
                Check("Battle pinch opens the map, preserves input ownership and closes at bottom right in " + ControlMode);
            }
            ClientControlSettings.Mode = ClientControlMode.MapSwipe;
            yield return new WaitForSecondsRealtime(0.2f);

            Vector2 mapCenter = RectTransformUtility.WorldToScreenPoint(null, map.TransformPoint(map.rect.center));
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, mapCenter);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, mapCenter - Vector2.up * 100 * Scale);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, mapCenter - Vector2.up * 100 * Scale);
            yield return new WaitForSecondsRealtime(0.3f);
            Require(serverClock.GetSingleton<RunActivityState>().bMapSlowMotion && map.rect.size == mapSize,
                "Map swipe should slow time without resizing.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
            yield return new WaitForSecondsRealtime(0.1f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, _walking);
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!serverClock.GetSingleton<RunActivityState>().bMapSlowMotion, "Movement did not restore normal speed.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _walking);
            yield return new WaitForSecondsRealtime(0.2f);
            Check("Map slowdown and movement recovery preserve the minimap size");
            HeroActionState Action = PrepareCharge();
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
            deadline = Time.realtimeSinceStartup + 1;
            while (Time.realtimeSinceStartup < deadline &&
                _server.EntityManager.GetComponentData<HeroActionState>(_hero).SpecialUses == Action.SpecialUses)
            {
                yield return null;
            }
            Require(_server.EntityManager.GetComponentData<HeroActionState>(_hero).SpecialUses > Action.SpecialUses,
                "Dragging the charged center did not execute the special ability.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _origin + Vector2.right * 65 * Scale);
            Check("Charged drag executes the server special ability");
            yield return new WaitForSecondsRealtime(1.1f);

            yield return Tap(sword);
            var weaponScroll = weapons.GetComponent<UnityEngine.UI.ScrollRect>();
            Require(weaponScroll.isActiveAndEnabled && weaponScroll.content.childCount == _view.Gameplay.Weapons.Length,
                "The weapon list does not match the equipped slots.");
            yield return new WaitForSecondsRealtime(0.1f);
            Capture("WeaponSlider");
            yield return SwipeAndSettle(weaponScroll);
            Capture("WeaponSliderEnd");
            Require(_server.EntityManager.GetComponentData<HeroActionState>(_hero).ActiveSlot == 0,
                "Scrolling changed the equipped weapon.");
            yield return Tap(weaponScroll.content.Find("WeaponSlot2"));
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!_view.ChoicesOpen && _server.EntityManager.GetComponentData<HeroActionState>(_hero).ActiveSlot == 2 &&
                _view.Gameplay.Action.ActiveSlot == 2, "Tapping the weapon card did not equip its slot on both peers.");
            Require(hammer.gameObject.activeInHierarchy && sword.gameObject.activeInHierarchy,
                "Weapon selection did not restore both shortcuts.");
            yield return Tap(sword);
            yield return Tap(Area);
            Require(!_view.ChoicesOpen && _view.Gameplay.Action.ActiveSlot == 2, "Closing changed the active slot.");
            Check("Weapon tap equips on both peers and dismissal preserves the slot");

            PrepareCharge();
            yield return new WaitForSecondsRealtime(0.2f);
            Touch(1, UnityEngine.InputSystem.TouchPhase.Began, _origin);
            deadline = Time.realtimeSinceStartup + _view.ChargeSeconds + 1.5f;
            while (!_view.IsSpecialCharged && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Require(_view.IsSpecialCharged, "Closing choices prevented the next charge.");
            Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, _origin);
            deadline = Time.realtimeSinceStartup + 1;
            while (Time.realtimeSinceStartup < deadline &&
                _server.EntityManager.GetComponentData<HeroActionState>(_hero).DamageBonusRemaining <= 0)
            {
                yield return null;
            }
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
            System.IO.File.WriteAllText("Builds/CombatHud/Checks.json", "[\"" + string.Join("\",\"", _checks) + "\"]");
            Debug.Log("[CombatHudVerification] PASS: real touch, walking, running, stamina, multi-touch, charge, special and cancellation.");
        }
        finally
        {
            ClientControlSettings.Mode = OriginalControlMode;
            _view.GetComponentInChildren<ClientJoystickGraphic>(true).GetComponent<ClientPointerSurface>().CancelInput();
            InputSystem.RemoveDevice(_touchscreen);
        }
    }

    private static IEnumerator SwipeAndSettle(UnityEngine.UI.ScrollRect scroll)
    {
        RectTransform viewport = scroll.viewport;
        float range = scroll.content.rect.height - viewport.rect.height;
        Vector2 start = RectTransformUtility.WorldToScreenPoint(null, viewport.TransformPoint(viewport.rect.center));
        Vector2 drag = Vector2.up * (range * 0.62f * _view.GetComponent<Canvas>().scaleFactor);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Began, start);
        yield return new WaitForSecondsRealtime(0.08f);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, start + drag * 0.4f);
        yield return new WaitForSecondsRealtime(0.08f);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, start + drag);
        yield return new WaitForSecondsRealtime(0.08f);
        float released = scroll.content.anchoredPosition.y;
        Require(released > 0 && released < range, "The partial swipe did not move between rows.");
        Capture("WeaponSwipe");
        Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, start + drag);
        yield return new WaitForSecondsRealtime(0.45f);
        Require(Mathf.Abs(scroll.content.anchoredPosition.y - range) < 1, "The swipe did not settle on a complete row.");
        Check("A partial swipe settles on the next weapon without selecting it");
    }

    private static IEnumerator ScrollToEnd(UnityEngine.UI.ScrollRect scroll)
    {
        RectTransform viewport = scroll.viewport;
        Vector2 start = RectTransformUtility.WorldToScreenPoint(null, viewport.TransformPoint(viewport.rect.center));
        Vector2 end = start + Vector2.up * scroll.content.rect.height * _view.GetComponent<Canvas>().scaleFactor;
        Touch(1, UnityEngine.InputSystem.TouchPhase.Began, start);
        yield return new WaitForSecondsRealtime(0.1f);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, start + Vector2.up * 24);
        yield return new WaitForSecondsRealtime(0.1f);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, end);
        yield return new WaitForSecondsRealtime(0.1f);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Ended, end);
        yield return new WaitForSecondsRealtime(0.2f);
        Require(scroll.verticalNormalizedPosition < 0.02f, "Swipe did not reach the final card.");
    }

    private static IEnumerator PinchMap(Vector2 focus, float from, float to, bool releaseSecondFirst = false)
    {
        Vector2 start = Vector2.right * from;
        Vector2 end = Vector2.right * to;
        Touch(1, UnityEngine.InputSystem.TouchPhase.Began, focus - start);
        yield return new WaitForSecondsRealtime(0.06f);
        Touch(2, UnityEngine.InputSystem.TouchPhase.Began, focus + start);
        yield return new WaitForSecondsRealtime(0.06f);
        Touch(1, UnityEngine.InputSystem.TouchPhase.Moved, focus - end);
        Touch(2, UnityEngine.InputSystem.TouchPhase.Moved, focus + end);
        yield return new WaitForSecondsRealtime(0.1f);
        int first = releaseSecondFirst ? 2 : 1;
        Vector2 offset = releaseSecondFirst ? end : -end;
        Touch(first, UnityEngine.InputSystem.TouchPhase.Ended, focus + offset);
        yield return new WaitForSecondsRealtime(0.06f);
        Touch(3 - first, UnityEngine.InputSystem.TouchPhase.Ended, focus - offset);
        yield return new WaitForSecondsRealtime(0.2f);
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

    private static HeroActionState PrepareCharge()
    {
        HeroActionState action = _server.EntityManager.GetComponentData<HeroActionState>(_hero);
        action.Combo = action.ComboRequired;
        action.ComboIdle = 0;
        action.ComboPendingLoss = 0;
        action.SpecialRemaining = 0;
        // The server clears a shield without an active guard. Keep live enemies from resetting the combo during the gesture.
        action.GuardRemaining = _view.ChargeSeconds + 2.5f;
        action.DefenseSlot = action.ActiveSlot;
        action.Shield = 100;
        _server.EntityManager.SetComponentData(_hero, action);
        return action;
    }

    private static void Capture(string Name)
    {
        System.IO.Directory.CreateDirectory("Builds/CombatHud");
        Texture2D Picture = ScreenCapture.CaptureScreenshotAsTexture();
        System.IO.File.WriteAllBytes("Builds/CombatHud/" + Name + ".png", Picture.EncodeToPNG());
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
