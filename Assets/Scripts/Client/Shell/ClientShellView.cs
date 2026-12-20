#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using Screen = UnityEngine.Device.Screen;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.Construction;
using VaticanDefendor.Content;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Client.Shell
{
    public sealed partial class ClientShellView : MonoBehaviour, IClientShellView
    {
        [SerializeField] private CombatRenderCatalog _renderCatalog;
        [SerializeField] private ClientPresentationDefinition _presentation;

        private readonly PointerOwnership _pointers = new PointerOwnership();
        private readonly List<(UnityEngine.UI.Button Button, UnityEngine.Events.UnityAction Action)> _bindings = new();
        private readonly Dictionary<StructureKind, UnityEngine.UI.Button> _buildingButtons = new();
        private readonly List<ResourceCostView> BuildingCosts = new();
        private readonly List<GameObject> _previews = new();
        private ClientShellPresenter _presenter;
        private ClientShellViewModel _model;
        private RectTransform _connectionRecovery;
        private ConnectionLoadingScreen _connectionScreen;
        private RectTransform _split;
        private Transform _settings;
        private Transform _pause;
        private RectTransform _mapArea;
        private RectTransform _battleArea;
        private RectTransform _divider;
        private CombatRenderSurface _mapSurface;
        private CombatRenderSurface _battleSurface;
        private TMP_FontAsset _font;
        private TMP_Text _connectionStatus;
        private readonly TMP_Text[] ResourceCounts = new TMP_Text[3];
        private ClientCombatHud _combatHud;
        private ClientPointerSurface _combatPointer;
        private ClientJoystickGraphic _joystick;
        private SpecialReadyEdgeEffect _readyEdges;
        private SpecialReadyEdgeEffect _damageEdges;
        private CombatEdgeIndicators _edgeIndicators;
        private Dictionary<int, uint> _structureHitSequences = new();
        private Dictionary<int, uint> _nextStructureHitSequences = new();
        private readonly List<(int StructureId, Vector3 Position, float HitTime)> _structureAlerts = new();
        private readonly List<TMP_Text> _damageNumbers = new();
        private readonly List<ClientDamageNumber> _damageEvents = new();
        private readonly List<TMP_Text> _infiniteResourceLabels = new();
        private readonly List<(UnityEngine.UI.Image Frame, UnityEngine.UI.Image Stem, ResourceIconGraphic Icon, TMP_Text Infinity)> _depositMarkers = new();
        private readonly List<Rect> _depositMarkerBounds = new();
        private readonly List<ClientStructureSnapshot> _exploredMapStructures = new();
        private TacticalMapExploration _mapExploration;
        private TacticalBuildingGraphic _buildingMarkers;
        private TacticalEnemyGraphic _enemyMarkers;
        private readonly List<Vector3> _enemyPositions = new();
        private RectTransform _heroMapMarker;
        private IClientWorldPresentation _worldPresentation;
        private TMP_Text _buildStatus;
        private ResourceCostView BuildCost;
        private ResourceCostView UpgradeCost;
        private ResourceCostView ForgeWeaponCost;
        private ResourceCostView ForgeHealthCost;
        private TMP_Text _gatheringHint;
        private ClientPointerSurface _weaponDock;
        private ClientWeaponDockGraphic _weaponDockGraphic;
        private ClientWeaponWheel _wheel;
        private RectTransform _palette;
        private UnityEngine.UI.GridLayoutGroup BuildingGrid;
        private UnityEngine.UI.Button OpenConstructionButton;
        private UnityEngine.UI.Button CancelSelectionButton;
        private RectTransform SelectedBuildingIcon;
        private ResourceCostView SelectedBuildingCost;
        private StructureKind _selectedKind;
        private int _buildPointer = int.MinValue;
        private Unity.Mathematics.float2 _buildStart;
        private Unity.Mathematics.float2 _buildEnd;
        private Vector2 _movement;
        private bool _run;
        private int _offerCount = -1;
        private uint _lastConstructionOperation;
        private int _width;
        private int _height;
        private Rect _safeArea;
        private float _mapFraction = -1;
        private ClientControlMode _controlMode;
        private RectTransform _stockBar;
        private bool _bound;
        private int _selectedStructure;
        private readonly List<(UnityEngine.UI.Button Button, TMP_Text Caption)> VisibleActions = new();
        private bool bCombinedDock;
        private bool bActionsOpen;
        private bool bConfirmSale;
        private TMP_Text SellCaption;
        private RectTransform ActionFrame;
        private RectTransform _structureActions;
        private TMP_Text _structureLabel;
        private UnityEngine.UI.Image _structureProgress;
        private RectTransform _structureProgressFill;
        private UnityEngine.UI.Button _sellButton;
        private UnityEngine.UI.Button _upgradeButton;
        private UnityEngine.UI.Button _archersButton;
        private UnityEngine.UI.Button _cannonButton;
        private ResourceCostView _archersCost;
        private ResourceCostView _cannonCost;
        private UnityEngine.UI.Button _forgeWeaponButton;
        private UnityEngine.UI.Button _forgeHealthButton;
        private UnityEngine.UI.Button _connectButton;
        private RectTransform _result;
        private UnityEngine.UI.Text _resultTitle;
        private TMP_Text _resultText;
        private UnityEngine.UI.Button _returnButton;

        public event Action StartRequested;
        public event Action MenuRequested;
        public event Action ResumeRequested;
        public event Action SettingsRequested;
        public event Action BackRequested;
        public event Action LeaveRequested;
        public event Action ExitRequested;
        public event Action<float> MapRatioRequested;

        public bool IsSpecialCharged => _model.Gameplay.ChargeSeconds > 0 && _model.Gameplay.Action.ComboRequired > 0 &&
            _model.Gameplay.Action.SpecialRemaining <= 0 && _model.Gameplay.Action.Combo >= _model.Gameplay.Action.ComboRequired &&
            _model.Gameplay.Action.ChargeProgress >= _model.Gameplay.ChargeSeconds;
        public float ChargeSeconds => _model.Gameplay.ChargeSeconds;
        public float CenterRadius => _presentation.CenterRadius * GetComponent<Canvas>().scaleFactor;
        public bool CanStartCombatGesture => !_wheel.gameObject.activeSelf;
        public bool UsesTacticalMap => _controlMode == ClientControlMode.MapSwipe;
        public ClientGameplaySnapshot Gameplay => _model.Gameplay;

        public void Initialize(IClientSessionPort Port, IClientWorldPresentation WorldPresentation)
        {
            if (_presenter != null)
            {
                throw new InvalidOperationException("Client shell is already initialized.");
            }
            BindLayout();
            _worldPresentation = WorldPresentation;
            _worldPresentation.ConfigureOcclusionCameras(_battleSurface.OutputCamera, _mapSurface.OutputCamera);
            _presenter = new ClientShellPresenter(this, Port, ClientMapSettings.InitialFraction);
            StartRequested?.Invoke();
            var startup = UnityEngine.Object.FindAnyObjectByType<VaticanDefendor.Bootstrap.OnlineStartup>();
            if (startup != null)
            {
                startup.OnConnectionScreenReady();
            }
        }

        private void Start()
        {
            if (_presenter != null)
            {
                return;
            }
            ClientShellComposition.Initialize(this, _renderCatalog, _presentation);
        }

        public void Render(ClientShellViewModel Model)
        {
            bool bControlModeChanged = _controlMode != ClientControlSettings.Mode;
            if (bControlModeChanged)
            {
                CancelConstruction();
                _controlMode = ClientControlSettings.Mode;
            }
            if (_model.RunId != Model.RunId)
            {
                ClearEdgeIndicators();
                CancelConstruction();
                _cameraZoom = 1;
            }
            _model = Model;
            bool bFinished = Model.Run.Phase != VaticanDefendor.RunRules.RunPhase.Active && Model.Run.Revision > 0;
            bool bGame = (bFinished || Model.HasHero) && (Model.Screen == ClientShellScreen.Game || Model.Screen == ClientShellScreen.Menu || Model.Screen == ClientShellScreen.Settings);
            bool connectionFailed = Model.Screen == ClientShellScreen.Lost || Model.Screen == ClientShellScreen.Error;
            _connectionRecovery.gameObject.SetActive(connectionFailed);
            _connectionScreen.gameObject.SetActive(!connectionFailed && !bGame && Model.Screen != ClientShellScreen.Settings);
            bool showBattle = bGame && !_split.gameObject.activeSelf;
            _split.gameObject.SetActive(bGame);
            _settings.gameObject.SetActive(Model.Screen == ClientShellScreen.Settings);
            _pause.gameObject.SetActive(Model.Screen == ClientShellScreen.Menu);
            if (connectionFailed)
            {
                _connectionStatus.text = Model.Message;
                _connectButton.interactable = Model.CanAct;
            }
            bool bResultConfirmed = Model.Run.Phase == VaticanDefendor.RunRules.RunPhase.Completed;
            bool bSavingResult = Model.Run.bRequiresResultDelivery && !bResultConfirmed;
            _returnButton.interactable = bFinished && !bSavingResult;
            _result.gameObject.SetActive(bFinished && bGame);
            if (_result.gameObject.activeSelf)
            {
                string Outcome = "Поражение";
                if (Model.Run.Outcome == VaticanDefendor.RunRules.RunOutcome.Victory)
                {
                    Outcome = "Победа";
                }
                string Delivery = string.Empty;
                if (bResultConfirmed)
                {
                    Delivery = "Оружие и прогресс сохранены\nПрестиж  +" + Model.Run.ConfirmedPermanentReward;
                }
                else if (bSavingResult)
                {
                    Delivery = "Сохранение результата…";
                }
                _resultTitle.text = Outcome;
                _resultTitle.color = Model.Run.Outcome == VaticanDefendor.RunRules.RunOutcome.Victory
                    ? SiegeUiTheme.Brass : SiegeUiTheme.Health;
                _resultText.text = Delivery;
            }
            ResourceAmounts Stock = Model.Gameplay.Resources;
            ResourceCounts[0].text = Stock.Wood.ToString();
            ResourceCounts[1].text = Stock.Stone.ToString();
            ResourceCounts[2].text = Stock.Iron.ToString();
            _readyEdges.SetReady(Model.Gameplay.Action.ComboRequired > 0 && Model.Gameplay.Action.Combo >= Model.Gameplay.Action.ComboRequired &&
                Model.Gameplay.Action.SpecialRemaining <= 0 && Model.Screen == ClientShellScreen.Game, 0.28f);
            _damageEdges.SetReady(ClientCombatDisplaySettings.DamageFlash && Model.Gameplay.FlashRemaining > 0,
                Mathf.Clamp01(Model.Gameplay.FlashRemaining / 0.18f) * 0.6f);
            _combatHud.Render(Model);
            bool bActive = Model.HasHero && Model.Screen == ClientShellScreen.Game &&
                Model.Run.Phase == VaticanDefendor.RunRules.RunPhase.Active && Model.Run.Paused == 0 &&
                (!Model.Tutorial.Active || Model.Tutorial.TrainingPage == 0);
            _combatPointer.enabled = bActive;
            _joystick.enabled = bActive;
            if (!bActive)
            {
                CancelBuildGesture();
                CloseConstructionMenu();
                ClearEdgeIndicators();
            }
            ClientWeaponSnapshot[] Weapons = Model.Gameplay.Weapons;
            bool bHasWeapon = Weapons != null && Model.Gameplay.Action.ActiveSlot < Weapons.Length;
            _weaponDock.gameObject.SetActive(bActive && bHasWeapon && (!Model.Tutorial.Active || Model.Tutorial.ShowWheel));
            RenderStructureActions(bActive);
            if (bHasWeapon)
            {
                _weaponDockGraphic.Render(Weapons[Model.Gameplay.Action.ActiveSlot]);
            }
            BuildPalette();
            RenderTutorial(Model, bFinished, bGame);
            if (_palette.gameObject.activeSelf)
            {
                foreach (ResourceCostView Cost in BuildingCosts)
                {
                    Cost.SetAvailableResources(Stock);
                }
            }
            OpenConstructionButton.gameObject.SetActive(bActive && UsesTacticalMap && !_palette.gameObject.activeSelf &&
                _buildingButtons.Count > 0 && (!Model.Tutorial.Active || Model.Tutorial.PaletteKind != 0));
            CancelSelectionButton.gameObject.SetActive(OpenConstructionButton.gameObject.activeSelf && _selectedKind != 0);
            if (CancelSelectionButton.gameObject.activeSelf && _buildPointer == int.MinValue &&
                TryOffer(out ClientConstructionOfferModel SelectedOffer))
            {
                SelectedBuildingCost.SetAmounts(new ResourceAmounts(SelectedOffer.WoodPrice, SelectedOffer.StonePrice, SelectedOffer.IronPrice));
                SelectedBuildingCost.SetAvailableResources(Stock);
            }
            if (Model.Construction.LastOperationId != _lastConstructionOperation)
            {
                _lastConstructionOperation = Model.Construction.LastOperationId;
                BuildCost.gameObject.SetActive(false);
                _buildStatus.text = ConstructionMessage(Model.Construction.LastOutcome);
                if (_wallOperation == _lastConstructionOperation)
                {
                    _wallOperation = 0;
                    if (Model.Construction.LastOutcome == ConstructionOutcome.Built)
                    {
                        CancelConstruction();
                    }
                }
            }
            if (showBattle || bControlModeChanged)
            {
                ApplyControlLayout();
            }
            if (showBattle || bControlModeChanged || Mathf.Abs(_mapFraction - Model.MapFraction) > 0.001f ||
                _width != Screen.width || _height != Screen.height || _safeArea != Screen.safeArea)
            {
                _mapFraction = Model.MapFraction;
                ApplyMapRatio();
            }
        }

        private void Update()
        {
            if (_presenter == null)
            {
                return;
            }
            _presenter.Tick();
            Keyboard Keyboard = Keyboard.current;
            if (_wheel.gameObject.activeSelf)
            {
                if (Keyboard != null && Keyboard.escapeKey.wasPressedThisFrame)
                {
                    _weaponDock.CancelInput();
                }
                _gatheringHint.gameObject.SetActive(false);
                _presenter.SubmitMovement(Vector2.zero, false);
                return;
            }
            Vector2 Direction = _movement;
            bool bRun = _run;
            if (Keyboard != null && _combatPointer.enabled && !_combatPointer.IsGestureActive)
            {
                Vector2 Keys = Vector2.zero;
                if (Keyboard.wKey.isPressed || Keyboard.upArrowKey.isPressed)
                {
                    Keys.y++;
                }
                if (Keyboard.sKey.isPressed || Keyboard.downArrowKey.isPressed)
                {
                    Keys.y--;
                }
                if (Keyboard.dKey.isPressed || Keyboard.rightArrowKey.isPressed)
                {
                    Keys.x++;
                }
                if (Keyboard.aKey.isPressed || Keyboard.leftArrowKey.isPressed)
                {
                    Keys.x--;
                }
                if (Keys.sqrMagnitude > 0)
                {
                    Direction = Keys.normalized;
                }
                bRun |= Keyboard.leftShiftKey.isPressed;
                if (Keyboard.spaceKey.wasPressedThisFrame)
                {
                    _presenter.SubmitDash();
                }
                _presenter.SetCharging(Keyboard.qKey.isPressed || Keyboard.rKey.isPressed);
                if (IsSpecialCharged)
                {
                    if (Keyboard.rKey.wasReleasedThisFrame)
                    {
                        _presenter.SubmitDefense();
                    }
                    else if (Keyboard.qKey.wasReleasedThisFrame)
                    {
                        _presenter.SubmitAttack(Vector2.zero);
                    }
                }
                if (Keyboard.digit1Key.wasPressedThisFrame)
                {
                    _presenter.SelectWeapon(0);
                }
                if (Keyboard.digit2Key.wasPressedThisFrame)
                {
                    _presenter.SelectWeapon(1);
                }
                if (Keyboard.digit3Key.wasPressedThisFrame)
                {
                    _presenter.SelectWeapon(2);
                }
            }
            if (Keyboard != null && Keyboard.escapeKey.wasPressedThisFrame && _model.Screen == ClientShellScreen.Game)
            {
                if (_palette.gameObject.activeSelf || _placingWall || _selectedKind != 0)
                {
                    CancelConstruction();
                }
                else
                {
                    MenuRequested?.Invoke();
                }
            }
            bool bShowGatheringHint = _combatPointer.enabled && _model.Gameplay.bNearGatheringSource && Direction != Vector2.zero;
            _gatheringHint.gameObject.SetActive(bShowGatheringHint);
            if (bShowGatheringHint)
            {
                _gatheringHint.alpha = 0.84f + 0.16f * Mathf.Cos(Time.unscaledTime * 2 * Mathf.PI / 1.4f);
            }
            _presenter.SubmitMovement(Direction, bRun);
        }

        private void LateUpdate()
        {
            if (_presenter == null)
            {
                return;
            }
            if (!_model.HasHero)
            {
                _worldPresentation.ClearOcclusionTarget();
                _battleSurface.ClearBackdrop();
                UpdateTacticalMarkers(_mapSurface.OutputCamera);
                return;
            }
            Camera Battle = _battleSurface.OutputCamera;
            Battle.transform.position = _model.HeroPosition + _presentation.BattleCameraOffset * _cameraZoom;
            Battle.transform.LookAt(_model.HeroPosition);
            if (ClientCombatDisplaySettings.CameraShake && _model.Run.Paused == 0 &&
                _model.Run.Phase == VaticanDefendor.RunRules.RunPhase.Active)
            {
                float Impact = _model.Gameplay.Action.CameraImpactRemaining;
                float Phase = Time.unscaledTime * 65;
                Battle.transform.position += Battle.transform.right * Mathf.Sin(Phase) * Impact * _presentation.CameraImpactScale +
                    Battle.transform.up * Mathf.Cos(Phase * 1.37f) * Impact * _presentation.CameraImpactScale * 0.5f;
            }
            if (_model.Combat.HeroDead)
            {
                _worldPresentation.ClearOcclusionTarget();
            }
            else
            {
                _worldPresentation.SetOcclusionTarget(Battle, _model.HeroPosition);
            }
            Camera Map = _mapSurface.OutputCamera;
            Map.transform.position = _model.Run.ChurchPosition + Vector3.up * _presentation.MapHeight;
            Map.transform.rotation = Quaternion.Euler(90, 0, 0);
            Map.orthographic = true;
            Map.orthographicSize = _presentation.MapSize;
            RiverMapConfiguration Surface = _worldPresentation.Surface;
            _mapSurface.SetSurface(Surface);
            _battleSurface.SetSurface(Surface);
            if (Surface != null)
            {
                _battleSurface.SetBackdrop(_presentation.BattleBackdropShader, _presentation.BattleBackdropForSeed(Surface.Seed));
                Map.transform.position = new Vector3(0, 80, 0);
                Map.orthographicSize = (Surface.WidthMeters * 0.5f + 2) / Mathf.Min(1, Map.aspect);
            }
            else
            {
                _battleSurface.ClearBackdrop();
            }
            float RevealRadius = _presentation.MapExplorationRadius;
            if (_model.Combat.HeroDead)
            {
                RevealRadius = 0;
            }
            if (UsesTacticalMap)
            {
                _mapExploration.Render(Map, _model.RunId, Surface?.WidthMeters ?? _presentation.MapSize * 2,
                    _model.HeroPosition, RevealRadius);
                UpdateTacticalMarkers(Map);
            }
            UpdateDamageNumbers(Battle);
            UpdateInfiniteResourceLabels(Battle);
            UpdateEdgeIndicators(Battle);
            if (!UsesTacticalMap && _palette.gameObject.activeSelf)
            {
                Vector3 Viewport = Battle.WorldToViewportPoint(_constructionPoint);
                _constructionMarker.anchorMin = _constructionMarker.anchorMax = new Vector2(Viewport.x, Viewport.y);
                _constructionMarker.gameObject.SetActive(Viewport.z > 0 && Viewport.x >= 0 && Viewport.x <= 1 &&
                    Viewport.y >= 0 && Viewport.y <= 1);
            }
            if (_placingWall)
            {
                UpdateWallEnd();
            }
            UpdatePreview();
        }

        private void UpdateTacticalMarkers(Camera Map)
        {
            _exploredMapStructures.Clear();
            if (_split.gameObject.activeSelf && _model.HasHero && _model.Construction.Structures != null)
            {
                foreach (ClientStructureSnapshot Structure in _model.Construction.Structures)
                {
                    if ((Structure.bCanInteract || Structure.InfiniteResource) && _mapExploration.IsExplored(Structure.Position))
                    {
                        _exploredMapStructures.Add(Structure);
                    }
                }
            }
            UpdateDepositMarkers(Map);
            _buildingMarkers.Render(Map, _exploredMapStructures, _depositMarkerBounds);
            _enemyPositions.Clear();
            if (_split.gameObject.activeSelf && _model.HasHero)
            {
                IReadOnlyList<Vector3> Positions = _model.Gameplay.EnemyPositions;
                if (Positions != null)
                {
                    _enemyPositions.AddRange(Positions);
                }
            }
            _enemyMarkers.Render(Map, _mapExploration, _enemyPositions);
            Vector3 Hero = Map.WorldToViewportPoint(_model.HeroPosition);
            bool bShowHero = _model.HasHero && Hero.z > 0 && Hero.x >= 0 && Hero.x <= 1 && Hero.y >= 0 && Hero.y <= 1;
            if (bShowHero)
            {
                _heroMapMarker.anchorMin = Hero;
                _heroMapMarker.anchorMax = Hero;
            }
            _heroMapMarker.gameObject.SetActive(bShowHero);
        }

        private void UpdateDepositMarkers(Camera Map)
        {
            _depositMarkerBounds.Clear();
            int Visible = 0;
            RectTransform MapImage = _mapSurface.Image.rectTransform;
            Rect Bounds = MapImage.rect;
            if (_exploredMapStructures.Count > 0)
            {
                foreach (ClientStructureSnapshot Structure in _exploredMapStructures)
                {
                    if (!Structure.InfiniteResource || Structure.Health <= 0)
                    {
                        continue;
                    }
                    Vector3 Viewport = Map.WorldToViewportPoint(Structure.Position);
                    if (Viewport.z <= 0 || Viewport.x < 0 || Viewport.x > 1 || Viewport.y < 0 || Viewport.y > 1)
                    {
                        continue;
                    }
                    if (Visible == _depositMarkers.Count)
                    {
                        Vector2 Center = new Vector2(0.5f, 0.5f);
                        GameObject Frame = CombatUIFactory.Panel(MapImage, "InfiniteDeposit", Color.white, Center,
                            Vector2.zero, new Vector2(46, 25));
                        var FrameImage = Frame.GetComponent<UnityEngine.UI.Image>();
                        FrameImage.raycastTarget = false;
                        var StemObject = new GameObject("DepositStem", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                        StemObject.transform.SetParent(MapImage, false);
                        StemObject.transform.SetSiblingIndex(_mapExploration.transform.GetSiblingIndex() + 1);
                        var Stem = StemObject.GetComponent<UnityEngine.UI.Image>();
                        Stem.raycastTarget = false;
                        GameObject Background = CombatUIFactory.Panel(Frame.transform, "Background",
                            new Color(0.07f, 0.09f, 0.10f), Center, Vector2.zero, new Vector2(42, 21));
                        Background.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
                        var IconObject = new GameObject("ResourceIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(ResourceIconGraphic));
                        RectTransform IconRectangle = (RectTransform)IconObject.transform;
                        IconRectangle.SetParent(Background.transform, false);
                        IconRectangle.sizeDelta = new Vector2(16, 16);
                        IconRectangle.anchoredPosition = new Vector2(-10, 0);
                        TMP_Text Infinity = CombatUIFactory.Text(Background.transform, "Infinity", "∞", Center,
                            new Vector2(9, 0), new Vector2(20, 21), 19, _font);
                        Infinity.alignment = TextAlignmentOptions.Center;
                        _depositMarkers.Add((FrameImage, Stem, IconObject.GetComponent<ResourceIconGraphic>(), Infinity));
                        _enemyMarkers.transform.SetAsLastSibling();
                        _heroMapMarker.SetAsLastSibling();
                    }
                    var Marker = _depositMarkers[Visible];
                    Color Tint = _presentation.InfiniteDepositColor(Structure.DepositKind);
                    Marker.Frame.color = Tint;
                    Marker.Infinity.color = Tint;
                    Marker.Icon.SetKind(Structure.DepositKind);
                    Vector2 Size = Marker.Frame.rectTransform.sizeDelta;
                    Vector2 Anchor = Bounds.min + Vector2.Scale(Viewport, Bounds.size);
                    Vector2 Position = FindDepositMarkerPosition(Anchor, Size, Bounds, Visible);
                    Marker.Frame.rectTransform.localPosition = Position;
                    _depositMarkerBounds.Add(new Rect(Position - Size * 0.5f, Size));
                    Vector2 Offset = Position - Anchor;
                    bool bShowStem = Mathf.Abs(Offset.x) > Size.x * 0.5f || Mathf.Abs(Offset.y) > Size.y * 0.5f;
                    Marker.Stem.gameObject.SetActive(bShowStem);
                    if (bShowStem)
                    {
                        Marker.Stem.color = Tint;
                        Marker.Stem.rectTransform.localPosition = Anchor + Offset * 0.5f;
                        Marker.Stem.rectTransform.sizeDelta = new Vector2(Offset.magnitude, 2);
                        Marker.Stem.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(Offset.y, Offset.x) * Mathf.Rad2Deg);
                    }
                    Marker.Frame.gameObject.SetActive(true);
                    Visible++;
                }
            }
            for (int Index = Visible; Index < _depositMarkers.Count; Index++)
            {
                _depositMarkers[Index].Frame.gameObject.SetActive(false);
                _depositMarkers[Index].Stem.gameObject.SetActive(false);
            }
        }

        private Vector2 FindDepositMarkerPosition(Vector2 Anchor, Vector2 Size, Rect Bounds, int Visible)
        {
            Vector2 Minimum = Bounds.min + Size * 0.5f;
            Vector2 Maximum = Bounds.max - Size * 0.5f;
            Vector2 Position = new Vector2(Mathf.Clamp(Anchor.x, Minimum.x, Maximum.x), Mathf.Clamp(Anchor.y, Minimum.y, Maximum.y));
            Vector2 Separation = Size + Vector2.one * 2;
            Vector2 Best = Position;
            float BestDistance = float.PositiveInfinity;
            for (int Axis = 0; Axis < 2; Axis++)
            {
                for (int Direction = -1; Direction <= 1; Direction += 2)
                {
                    Vector2 Candidate = Position;
                    for (int Index = 0; Index < Visible; Index++)
                    {
                        Vector2 Other = _depositMarkers[Index].Frame.rectTransform.localPosition;
                        if (Mathf.Abs(Other.x - Candidate.x) < Separation.x && Mathf.Abs(Other.y - Candidate.y) < Separation.y)
                        {
                            Candidate[Axis] = Other[Axis] + Direction * (Separation[Axis] + 0.01f);
                            Index = -1;
                        }
                    }
                    float Distance = (Candidate - Position).sqrMagnitude;
                    if (Candidate[Axis] >= Minimum[Axis] && Candidate[Axis] <= Maximum[Axis] && Distance < BestDistance)
                    {
                        Best = Candidate;
                        BestDistance = Distance;
                    }
                }
            }
            return Best;
        }

        private void ClearEdgeIndicators()
        {
            _structureHitSequences.Clear();
            _nextStructureHitSequences.Clear();
            _structureAlerts.Clear();
            _edgeIndicators.enabled = false;
        }

        private void UpdateEdgeIndicators(Camera Battle)
        {
            if (!_combatPointer.enabled || _model.Construction.Structures == null)
            {
                return;
            }

            const float AlertSeconds = 1.65f;
            float Now = Time.unscaledTime;
            foreach (ClientStructureSnapshot Structure in _model.Construction.Structures)
            {
                if (!Structure.bCanInteract)
                {
                    continue;
                }
                int StructureId = Structure.StructureId;
                uint Sequence = Structure.HitSequence;
                bool bKnown = _structureHitSequences.TryGetValue(StructureId, out uint Previous);
                _nextStructureHitSequences[StructureId] = Math.Max(Sequence, Previous);
                if (!bKnown || Sequence <= Previous)
                {
                    continue;
                }
                int AlertIndex = _structureAlerts.FindIndex(Alert => Alert.StructureId == StructureId);
                var Alert = (StructureId, Structure.Position, Now);
                if (AlertIndex >= 0)
                {
                    _structureAlerts[AlertIndex] = Alert;
                }
                else
                {
                    _structureAlerts.Add(Alert);
                }
            }
            (_structureHitSequences, _nextStructureHitSequences) = (_nextStructureHitSequences, _structureHitSequences);
            _nextStructureHitSequences.Clear();

            _edgeIndicators.BeginFrame();
            IReadOnlyList<Vector3> Enemies = _model.Gameplay.EnemyPositions;
            if (Enemies != null)
            {
                for (int Index = 0; Index < Enemies.Count; Index++)
                {
                    _edgeIndicators.AddEnemy(Battle.WorldToViewportPoint(Enemies[Index]));
                }
            }
            for (int Index = _structureAlerts.Count - 1; Index >= 0; Index--)
            {
                var Alert = _structureAlerts[Index];
                float Age = Now - Alert.HitTime;
                if (Age >= AlertSeconds)
                {
                    _structureAlerts.RemoveAt(Index);
                    continue;
                }
                float Opacity = Mathf.Clamp01((AlertSeconds - Age) / 0.42f);
                _edgeIndicators.AddStructure(Battle.WorldToViewportPoint(Alert.Position), Opacity, Age);
            }
            _edgeIndicators.EndFrame();
        }

        private void UpdateInfiniteResourceLabels(Camera Battle)
        {
            int Visible = 0;
            if (_model.Screen == ClientShellScreen.Game && _model.Construction.Structures != null)
            {
                foreach (ClientStructureSnapshot Structure in _model.Construction.Structures)
                {
                    if (!Structure.InfiniteResource || Structure.StructureId == 0 || Structure.Health <= 0)
                    {
                        continue;
                    }
                    float LabelHeight = Structure.HalfExtent * 2.7f + 0.8f;
                    Vector3 Viewport = Battle.WorldToViewportPoint(Structure.Position + Vector3.up * LabelHeight);
                    if (Viewport.z <= 0 || Viewport.x < 0 || Viewport.x > 1 || Viewport.y < 0 || Viewport.y > 1)
                    {
                        continue;
                    }
                    if (Visible == _infiniteResourceLabels.Count)
                    {
                        TMP_Text NewLabel = CombatUIFactory.Text(_battleArea, "InfiniteResource", "∞", Vector2.zero,
                            Vector2.zero, new Vector2(96, 30), 23, _font);
                        NewLabel.alignment = TextAlignmentOptions.Center;
                        NewLabel.outlineWidth = 0.2f;
                        NewLabel.outlineColor = Color.black;
                        NewLabel.rectTransform.pivot = new Vector2(0.5f, 0);
                        NewLabel.transform.SetSiblingIndex(_structureActions.GetSiblingIndex());
                        _infiniteResourceLabels.Add(NewLabel);
                    }
                    TMP_Text Label = _infiniteResourceLabels[Visible++];
                    Label.gameObject.SetActive(true);
                    Label.rectTransform.anchoredPosition = new Vector2(Viewport.x * _battleArea.rect.width,
                        Viewport.y * _battleArea.rect.height);
                }
            }
            for (int Index = Visible; Index < _infiniteResourceLabels.Count; Index++)
            {
                _infiniteResourceLabels[Index].gameObject.SetActive(false);
            }
        }

        private static string RomanLevel(int Level)
        {
            switch (Level)
            {
                case 1: return "I";
                case 2: return "II";
                case 3: return "III";
                case 4: return "IV";
                case 5: return "V";
                default: return Level.ToString();
            }
        }

        private void UpdateDamageNumbers(Camera Battle)
        {
            int Visible = 0;
            if (ClientCombatDisplaySettings.DamageNumbers)
            {
                _worldPresentation.ReadDamageNumbers(_damageEvents);
                foreach (ClientDamageNumber Damage in _damageEvents)
                {
                    if (Visible >= _damageNumbers.Count)
                    {
                        break;
                    }
                    Vector3 Viewport = Battle.WorldToViewportPoint(Damage.Position);
                    if (Viewport.z <= 0 || Viewport.x < 0 || Viewport.x > 1 || Viewport.y < 0 || Viewport.y > 1)
                    {
                        continue;
                    }
                    TMP_Text Text = _damageNumbers[Visible++];
                    Text.gameObject.SetActive(true);
                    Text.text = Damage.Amount.ToString("0");
                    Color Tint = new Color(1, 0.85f, 0.3f, Damage.Opacity);
                    if (Damage.bHero)
                    {
                        Tint = new Color(1, 0.3f, 0.15f, Tint.a);
                        Text.text = "−" + Text.text;
                    }
                    Text.color = Tint;
                    Text.rectTransform.anchoredPosition = new Vector2(Viewport.x * _battleArea.rect.width, Viewport.y * _battleArea.rect.height);
                }
            }
            for (int Index = Visible; Index < _damageNumbers.Count; Index++)
            {
                _damageNumbers[Index].gameObject.SetActive(false);
            }
        }

        public void SetTouchMovement(Vector2 Direction, bool bRun)
        {
            _movement = Direction;
            _run = bRun;
        }

        public void SetCharging(bool bCharging)
        {
            _presenter?.SetCharging(bCharging);
        }

        public void ReleaseChargedAttack(Vector2 Direction)
        {
            SetCharging(false);
            _presenter?.SubmitAttack(Direction);
        }

        public void ReleaseChargedDefense()
        {
            SetCharging(false);
            _presenter?.SubmitDefense();
        }

        public void ReleaseDash()
        {
            _presenter?.SubmitDash();
        }

        public bool BeginWeaponSelection(Vector2 ScreenPoint)
        {
            ClientWeaponSnapshot[] Weapons = _model.Gameplay.Weapons;
            if (!_weaponDock.gameObject.activeInHierarchy || Weapons == null || Weapons.Length == 0)
            {
                return false;
            }
            _combatPointer.CancelInput();
            CloseStructureActions();
            CancelBuildGesture();
            SetCharging(false);
            _presenter.SubmitMovement(Vector2.zero, false);
            _weaponDockGraphic.SetPressed(true);
            _wheel.Open(ScreenPoint, Weapons, _model.Gameplay.Action.ActiveSlot, _presentation.WheelRadius);
            return true;
        }

        public void UpdateWeaponSelection(Vector2 ScreenPoint)
        {
            _wheel.Move(ScreenPoint);
        }

        public void EndWeaponSelection(Vector2 ScreenPoint)
        {
            int Slot = _wheel.Move(ScreenPoint);
            CancelWeaponSelection();
            if (Slot >= 0 && Slot < _model.Gameplay.Weapons.Length)
            {
                _presenter.SelectWeapon(Slot);
            }
        }

        public void CancelWeaponSelection()
        {
            _weaponDockGraphic.SetPressed(false);
            _wheel.gameObject.SetActive(false);
        }

        public void BeginBuildGesture(int PointerId, Vector2 ScreenPoint)
        {
            if (!UsesTacticalMap || _palette.gameObject.activeSelf || !_combatPointer.enabled || _model.Screen != ClientShellScreen.Game ||
                (_model.Tutorial.Active && _model.Tutorial.PaletteKind == 0 && !_model.Tutorial.ShowArtillery))
            {
                return;
            }
            if (_selectedKind == 0 && _mapSurface.TryGetWorldPoint(ScreenPoint, out Vector3 Pick))
            {
                if (_model.Tutorial.Active && _model.Tutorial.ShowArtillery)
                {
                    ClientConstructionOfferModel[] Offers = _model.Construction.Offers;
                    if (Offers != null && Offers.Length > 0)
                    {
                        _presenter.SubmitStructureAction(ConstructionOperation.Artillery, 0,
                            Pick.x, Pick.z);
                    }
                    return;
                }
                return;
            }
            if (!TryPosition(ScreenPoint, out Unity.Mathematics.float2 Position))
            {
                return;
            }
            _buildPointer = PointerId;
            _buildStart = _buildEnd = Position;
        }

        public void UpdateBuildGesture(int PointerId, Vector2 ScreenPoint)
        {
            if (_buildPointer == PointerId && TryPosition(ScreenPoint, out Unity.Mathematics.float2 Position))
            {
                _buildEnd = Position;
            }
        }

        public void EndBuildGesture(int PointerId, Vector2 ScreenPoint)
        {
            if (_buildPointer != PointerId)
            {
                return;
            }
            UpdateBuildGesture(PointerId, ScreenPoint);
            if (TryOffer(out ClientConstructionOfferModel Offer))
            {
                _presenter.SubmitConstruction(Offer.DefinitionId, _buildStart.x, _buildStart.y, _buildEnd.x, _buildEnd.y);
            }
            CancelBuildGesture();
        }

        public void CancelBuildGesture()
        {
            _buildPointer = int.MinValue;
            if (BuildCost != null)
            {
                BuildCost.gameObject.SetActive(false);
            }
            foreach (GameObject Preview in _previews)
            {
                if (Preview != null)
                {
                    Preview.SetActive(false);
                }
            }
        }

        private bool TryPosition(Vector2 ScreenPoint, out Unity.Mathematics.float2 Position)
        {
            Position = default;
            if (!TryOffer(out ClientConstructionOfferModel Offer) || !_mapSurface.TryGetWorldPoint(ScreenPoint, out Vector3 WorldPosition))
            {
                return false;
            }
            Position = new Unity.Mathematics.float2(WorldPosition.x, WorldPosition.z);
            return true;
        }

        private bool TryOffer(out ClientConstructionOfferModel Selected)
        {
            foreach (ClientConstructionOfferModel Offer in _model.Construction.Offers ?? Array.Empty<ClientConstructionOfferModel>())
            {
                if (Offer.Kind == _selectedKind)
                {
                    Selected = Offer;
                    return true;
                }
            }
            Selected = default;
            return false;
        }

        private void BindLayout()
        {
            if (_bound)
            {
                return;
            }
            _bound = true;
            _controlMode = ClientControlSettings.Mode;
            if (_renderCatalog == null || _presentation == null)
            {
                throw new InvalidOperationException("Client presentation assets are required.");
            }
            _split = (RectTransform)transform.Find("PhoneSafeArea/SplitContainer");
            _settings = transform.Find("PhoneSafeArea/SettingsModal");
            _pause = transform.Find("PhoneSafeArea/PauseOverlay");
            _mapArea = (RectTransform)_split.Find("TacticalMap");
            _battleArea = (RectTransform)_split.Find("BattleViewport");
            _divider = (RectTransform)_split.Find("CurtainHandle");
            _mapSurface = _mapArea.Find("TacticalMapCanvas").GetComponent<CombatRenderSurface>();
            _battleSurface = _battleArea.Find("BattleRenderSurface").GetComponent<CombatRenderSurface>();
            var BuildingMarkers = new GameObject("BuildingMarkers", typeof(RectTransform), typeof(CanvasRenderer), typeof(TacticalBuildingGraphic));
            RectTransform MapImage = _mapSurface.Image.rectTransform;
            var Exploration = new GameObject("MapExploration", typeof(RectTransform), typeof(CanvasRenderer), typeof(TacticalMapExploration));
            var ExplorationBounds = (RectTransform)Exploration.transform;
            ExplorationBounds.SetParent(MapImage, false);
            ExplorationBounds.SetAsFirstSibling();
            CombatUIFactory.Stretch(ExplorationBounds, Vector2.zero, Vector2.zero);
            _mapExploration = Exploration.GetComponent<TacticalMapExploration>();
            _mapExploration.color = new Color32(38, 52, 39, 255);
            _mapExploration.raycastTarget = false;
            var BuildingMarkerBounds = (RectTransform)BuildingMarkers.transform;
            BuildingMarkerBounds.SetParent(MapImage, false);
            BuildingMarkerBounds.pivot = MapImage.pivot;
            CombatUIFactory.Stretch(BuildingMarkerBounds, Vector2.zero, Vector2.zero);
            _buildingMarkers = BuildingMarkers.GetComponent<TacticalBuildingGraphic>();
            _buildingMarkers.raycastTarget = false;
            var EnemyMarkers = new GameObject("EnemyMapMarkers", typeof(RectTransform), typeof(CanvasRenderer), typeof(TacticalEnemyGraphic));
            _enemyMarkers = EnemyMarkers.GetComponent<TacticalEnemyGraphic>();
            _enemyMarkers.rectTransform.SetParent(MapImage, false);
            CombatUIFactory.Stretch(_enemyMarkers.rectTransform, Vector2.zero, Vector2.zero);
            _enemyMarkers.raycastTarget = false;
            var HeroMarker = new GameObject("HeroMapMarker", typeof(RectTransform), typeof(CanvasRenderer), typeof(TacticalHeroGraphic));
            _heroMapMarker = (RectTransform)HeroMarker.transform;
            _heroMapMarker.SetParent(MapImage, false);
            _heroMapMarker.sizeDelta = new Vector2(20, 20);
            HeroMarker.GetComponent<TacticalHeroGraphic>().raycastTarget = false;
            HeroMarker.SetActive(false);
            _font = GetComponentInChildren<TMP_Text>(true).font;
            Sprite PanelSprite = null;
            foreach (UnityEngine.UI.Image Image in GetComponentsInChildren<UnityEngine.UI.Image>(true))
            {
                if (Image.sprite != null && Image.sprite.name == "PhoneRounded")
                {
                    PanelSprite = Image.sprite;
                    break;
                }
            }
            CombatUIFactory.RoundSprite = PanelSprite;
            Bind("PhoneSafeArea/SplitContainer/BattleViewport/Menu", () => MenuRequested?.Invoke());
            Bind("PhoneSafeArea/PauseOverlay/Paused/Resume", () => ResumeRequested?.Invoke());
            Bind("PhoneSafeArea/PauseOverlay/Paused/MainMenu", ReturnToMainMenu);
            Bind("PhoneSafeArea/PauseOverlay/Paused/Settings", () => SettingsRequested?.Invoke());
            Bind("PhoneSafeArea/SettingsModal/SettingsWindow/Done", () => BackRequested?.Invoke());
            Bind("PhoneSafeArea/SettingsModal/SettingsWindow/Close", () => BackRequested?.Invoke());
            StyleMenus();
            Transform CombatInput = _battleArea.Find("CombatInput");
            ConfigureSurface(CombatInput, PointerRegion.Combat);
            _combatPointer = CombatInput.GetComponent<ClientPointerSurface>();
            _joystick = CombatInput.gameObject.AddComponent<ClientJoystickGraphic>();
            _joystick.Configure(_combatPointer, this, _presentation);
            ConfigureSurface(_mapSurface.transform, PointerRegion.Map);
            ConfigureSurface(_divider, PointerRegion.Divider);
            foreach (string Name in new[] { "SpecialReadyEdges", "CombatDamageEdges" })
            {
                GameObject Edges = new GameObject(Name, typeof(RectTransform), typeof(CanvasRenderer), typeof(SpecialReadyEdgeEffect));
                Edges.transform.SetParent(_battleArea, false);
                CombatUIFactory.Stretch((RectTransform)Edges.transform, Vector2.zero, Vector2.zero);
                SpecialReadyEdgeEffect Graphic = Edges.GetComponent<SpecialReadyEdgeEffect>();
                Graphic.raycastTarget = false;
                Graphic.SetReady(false, 0);
                if (Name == "SpecialReadyEdges")
                {
                    _readyEdges = Graphic;
                }
                else
                {
                    _damageEdges = Graphic;
                    Graphic.bParticles = false;
                }
            }
            for (int Index = 0; Index < 32; Index++)
            {
                TMP_Text Number = CombatUIFactory.Text(_battleArea, "DamageNumber" + Index, "", Vector2.zero, Vector2.zero, new Vector2(130, 45), 26, _font);
                Number.alignment = TextAlignmentOptions.Center;
                Number.raycastTarget = false;
                Number.outlineWidth = 0.2f;
                Number.outlineColor = Color.black;
                Number.gameObject.SetActive(false);
                _damageNumbers.Add(Number);
            }
            RectTransform stock = CreateStockBar();
            _stockBar = stock;
            float ResourceWidth = 1f / ResourceCounts.Length;
            for (int ResourceIndex = 0; ResourceIndex < ResourceCounts.Length; ResourceIndex++)
            {
                RectTransform Bounds = new GameObject(((ResourceKind)(ResourceIndex + 1)) + "Resource", typeof(RectTransform)).GetComponent<RectTransform>();
                Bounds.SetParent(stock, false);
                SiegeUiTheme.Place(Bounds, new Vector2(ResourceIndex * ResourceWidth, 0), new Vector2((ResourceIndex + 1) * ResourceWidth, 1),
                    new Vector2(4, 5), new Vector2(-4, -5));
                var IconObject = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(ResourceIconGraphic));
                IconObject.transform.SetParent(Bounds, false);
                var Icon = IconObject.GetComponent<ResourceIconGraphic>();
                Icon.rectTransform.anchorMin = Icon.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                Icon.rectTransform.anchoredPosition = new Vector2(-40, 0);
                Icon.rectTransform.sizeDelta = Vector2.one * 42;
                Icon.SetKind((ResourceKind)(ResourceIndex + 1));
                ResourceCounts[ResourceIndex] = CombatUIFactory.Text(Bounds, "Amount", "0", Vector2.zero,
                    Vector2.zero, Vector2.zero, 25, _font);
                ResourceCounts[ResourceIndex].color = SiegeUiTheme.Ink;
                ResourceCounts[ResourceIndex].fontStyle = FontStyles.Bold;
                ResourceCounts[ResourceIndex].enableAutoSizing = true;
                ResourceCounts[ResourceIndex].fontSizeMin = 15;
                ResourceCounts[ResourceIndex].fontSizeMax = 25;
                ResourceCounts[ResourceIndex].textWrappingMode = TextWrappingModes.NoWrap;
                SiegeUiTheme.Place(ResourceCounts[ResourceIndex].rectTransform, new Vector2(0.5f, 0), Vector2.one,
                    new Vector2(-10, 0), new Vector2(-6, 0));
            }
            GameObject Vitals = new GameObject("BattleVitals", typeof(RectTransform), typeof(ClientCombatHud));
            Vitals.transform.SetParent(_battleArea, false);
            _combatHud = Vitals.GetComponent<ClientCombatHud>();
            _combatHud.Initialize(_battleArea, _font);
            CreateTutorialPanel();
            _buildStatus = CombatUIFactory.Text(_mapArea, "BuildStatus", "", new Vector2(0.5f, 0), Vector2.zero, new Vector2(620, 50), 20, _font);
            _buildStatus.color = SiegeUiTheme.Ink;
            _buildStatus.alignment = TextAlignmentOptions.Center;
            _buildStatus.outlineWidth = 0.22f;
            _buildStatus.outlineColor = SiegeUiTheme.Background;
            BuildCost = ResourceCostView.Create(_buildStatus.transform, _font, Vector2.zero, new Vector2(400, 32));
            BuildCost.gameObject.SetActive(false);
            var Marker = new GameObject("ConstructionPoint", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            _constructionMarker = (RectTransform)Marker.transform;
            _constructionMarker.SetParent(_battleArea, false);
            _constructionMarker.sizeDelta = new Vector2(16, 16);
            _constructionMarker.localRotation = Quaternion.Euler(0, 0, 45);
            Marker.GetComponent<UnityEngine.UI.Image>().color = SiegeUiTheme.Brass;
            Marker.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
            Marker.SetActive(false);
            _gatheringHint = CombatUIFactory.Text(_battleArea, "GatheringHint", "Остановись, чтобы добывать ресурсы",
                new Vector2(0.5f, 0), Vector2.zero, Vector2.zero, 26, _font);
            SiegeUiTheme.Place(_gatheringHint.rectTransform, Vector2.zero, Vector2.right,
                new Vector2(24, 245), new Vector2(-24, 303));
            _gatheringHint.alignment = TextAlignmentOptions.Center;
            _gatheringHint.fontStyle = FontStyles.Bold;
            _gatheringHint.color = SiegeUiTheme.Ink;
            _gatheringHint.outlineWidth = 0.24f;
            _gatheringHint.outlineColor = SiegeUiTheme.Background;
            _gatheringHint.gameObject.SetActive(false);
            var Dock = new GameObject("WeaponDock", typeof(RectTransform), typeof(ClientWeaponDockGraphic));
            Dock.transform.SetParent(_split, false);
            _weaponDockGraphic = Dock.GetComponent<ClientWeaponDockGraphic>();
            _weaponDockGraphic.Initialize(_font, _presentation.MaximumViewportAspect, SelectDockAction);
            ConfigureSurface(Dock.transform, PointerRegion.Wheel);
            _weaponDock = Dock.GetComponent<ClientPointerSurface>();
            GameObject Selection = new GameObject("WeaponSelection", typeof(RectTransform), typeof(ClientWeaponWheel));
            Selection.transform.SetParent(_split, false);
            CombatUIFactory.Stretch((RectTransform)Selection.transform, Vector2.zero, Vector2.zero);
            _wheel = Selection.GetComponent<ClientWeaponWheel>();
            _wheel.Initialize(_font);
            Dock.transform.SetAsLastSibling();
            var Indicators = new GameObject("CombatEdgeIndicators", typeof(RectTransform), typeof(CombatEdgeIndicators));
            Indicators.transform.SetParent(_battleArea, false);
            _edgeIndicators = Indicators.GetComponent<CombatEdgeIndicators>();
            _edgeIndicators.raycastTarget = false;
            CombatUIFactory.Stretch(_edgeIndicators.rectTransform, Vector2.zero, Vector2.zero);
            _palette = (RectTransform)_mapArea.Find("BuildingPalette");
            _palette.gameObject.AddComponent<UnityEngine.UI.Image>().color = SiegeUiTheme.Background;
            BuildingGrid = _palette.gameObject.AddComponent<UnityEngine.UI.GridLayoutGroup>();
            BuildingGrid.padding = new RectOffset(6, 6, 6, 6);
            BuildingGrid.childAlignment = TextAnchor.MiddleCenter;
            BuildingGrid.constraint = UnityEngine.UI.GridLayoutGroup.Constraint.FixedColumnCount;
            BuildingGrid.spacing = Vector2.one * _presentation.BuildingCardSpacing;
            _closeConstructionButton = MakeButton(_palette, "CloseConstruction", "×", Vector2.zero,
                Vector2.zero, Vector2.zero, CloseConstructionMenu, combat: true);
            StyleButtonLabel(_closeConstructionButton, SiegeUiTheme.Ink, 54, true);
            _palette.gameObject.SetActive(false);
            OpenConstructionButton = MakeButton(_mapArea, "OpenConstruction", "", Vector2.right,
                new Vector2(-18, 26), Vector2.one * 84, OpenConstructionMenu, combat: true);
            RectTransform Hammer = CombatHudRelief.Icon(OpenConstructionButton.transform, CombatHudRelief.Emblem.Hammer);
            CombatUIFactory.Stretch(Hammer, Vector2.one * 12, Vector2.one * -12);
            Hammer.localRotation = Quaternion.Euler(0, 0, -34);
            CancelSelectionButton = MakeButton(_mapArea, "CancelSelection", "×", Vector2.right,
                new Vector2(-110, 26), new Vector2(136, 84), CancelConstruction, combat: true);
            SiegeUiTheme.Place(CancelSelectionButton.transform.Find("Label").GetComponent<RectTransform>(),
                Vector2.right, Vector2.one, new Vector2(-40, 26), new Vector2(-8, -4));
            SelectedBuildingCost = ResourceCostView.Create(CancelSelectionButton.transform, _font,
                new Vector2(0, -23), new Vector2(120, 24));
            CancelSelectionButton.gameObject.SetActive(false);
            CreateStructureActions();
            BindSettingsControls();
            _result = (RectTransform)CombatUIFactory.Panel(_battleArea, "MatchResult", SiegeUiTheme.Panel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(580, 288)).transform;
            SiegeUiTheme.Rule(_result, SiegeUiTheme.Brass, 22);
            _resultTitle = SiegeUiTheme.Heading(_result, "", 73, TextAnchor.MiddleCenter);
            TopBand(_resultTitle.rectTransform, 24, 25, 120);
            _resultText = CombatUIFactory.Text(_result, "ResultText", "", new Vector2(0.5f, 1), new Vector2(0, -118), new Vector2(510, 62), 23, _font);
            _resultText.color = SiegeUiTheme.Muted;
            _resultText.alignment = TextAlignmentOptions.Center;
            _returnButton = MakeButton(_result, "ReturnToLobby", "В профиль", new Vector2(0.5f, 0), new Vector2(0, 22), new Vector2(310, 66),
                () => UnityEngine.Object.FindAnyObjectByType<VaticanDefendor.Bootstrap.OnlineStartup>().ReturnToLobby(), primary: true, combat: true);
#if UNITY_EDITOR || (UNITY_ANDROID && DEVELOPMENT_BUILD)
            var Startup = UnityEngine.Object.FindAnyObjectByType<VaticanDefendor.Bootstrap.OnlineStartup>();
            if (Startup != null && Startup.IsLocalSession)
            {
                _returnButton.transform.Find("Label").GetComponent<TMP_Text>().text = "Новый матч";
            }
#endif
            _result.gameObject.SetActive(false);
            _width = Screen.width;
            _height = Screen.height;
        }

        private void BuildPalette()
        {
            ClientConstructionOfferModel[] Offers = _model.Construction.Offers;
            if (Offers == null || Offers.Length == _offerCount)
            {
                return;
            }
            _offerCount = Offers.Length;
            foreach (UnityEngine.UI.Button Button in _buildingButtons.Values)
            {
                Destroy(Button.gameObject);
            }
            _buildingButtons.Clear();
            BuildingCosts.Clear();
            for (int Index = 0; Index < Offers.Length; Index++)
            {
                ClientConstructionOfferModel Offer = Offers[Index];
                UnityEngine.UI.Button Button = MakeButton(_palette, Offer.Kind.ToString(), BuildingName(Offer.Kind),
                    Vector2.zero, Vector2.zero, Vector2.zero, () => SelectBuilding(Offer), combat: true);
                StyleBuildingCard(Button, Offer.Kind);
                ResourceCostView Cost = ResourceCostView.Create(Button.transform, _font, Vector2.zero, new Vector2(130, 24));
                SiegeUiTheme.Place((RectTransform)Cost.transform, Vector2.zero, Vector2.right,
                    new Vector2(8, 6), new Vector2(-8, 30));
                Cost.SetAmounts(new ResourceAmounts(Offer.WoodPrice, Offer.StonePrice, Offer.IronPrice));
                BuildingCosts.Add(Cost);
                _buildingButtons.Add(Offer.Kind, Button);
            }
            _closeConstructionButton.transform.SetAsLastSibling();
            LayoutBuildingPalette();
            RefreshBuildingSelection();
        }

        private void SelectBuilding(ClientConstructionOfferModel Offer)
        {
            if (!UsesTacticalMap)
            {
                BuildAtSelectedPoint(Offer);
                return;
            }
            CancelBuildGesture();
            _selectedKind = Offer.Kind;
            RefreshBuildingSelection();
            CloseConstructionMenu();
        }

        private static void StyleBuildingCard(UnityEngine.UI.Button Button, StructureKind Kind)
        {
            RectTransform Icon = CombatHudRelief.BuildingIcon(Button.transform, Kind);
            SiegeUiTheme.Place(Icon, Vector2.zero, Vector2.one, new Vector2(6, 52), new Vector2(-6, -4));
            var Caption = Button.transform.Find("Label").GetComponent<TMP_Text>();
            SiegeUiTheme.Place(Caption.rectTransform, Vector2.zero, Vector2.right, new Vector2(6, 29), new Vector2(-6, 54));
            Caption.fontSizeMin = 13;
            Caption.fontSizeMax = 20;
            Caption.textWrappingMode = TextWrappingModes.NoWrap;
        }

        private void LayoutBuildingPalette()
        {
            if (!_palette.gameObject.activeSelf)
            {
                return;
            }
            int Count = _buildingButtons.Count + 1;
            if (_model.Tutorial.Active)
            {
                Count = 2;
            }
            int Columns = Mathf.Min(Count, _presentation.BuildingCardsVisible);
            int Rows = Mathf.CeilToInt((float)Count / Columns);
            float Gap = _presentation.BuildingCardSpacing;
            float Width = (_palette.rect.width - BuildingGrid.padding.horizontal + Gap) / _presentation.BuildingCardsVisible - Gap;
            float Height = (_palette.rect.height - BuildingGrid.padding.vertical + Gap) / Rows - Gap;
            BuildingGrid.constraintCount = Columns;
            BuildingGrid.cellSize = new Vector2(Width, Mathf.Min(Height, Width));
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(_palette);
            foreach (ResourceCostView Cost in BuildingCosts)
            {
                Cost.RefreshLayout();
                Cost.SetAvailableResources(_model.Gameplay.Resources);
            }
        }

        private void RefreshBuildingSelection()
        {
            foreach (var Pair in _buildingButtons)
            {
                CombatHudRelief.SetSelected(Pair.Value, Pair.Key == _selectedKind);
            }
            if (SelectedBuildingIcon != null)
            {
                Destroy(SelectedBuildingIcon.gameObject);
            }
            if (_selectedKind != 0)
            {
                SelectedBuildingIcon = CombatHudRelief.BuildingIcon(CancelSelectionButton.transform, _selectedKind);
                SiegeUiTheme.Place(SelectedBuildingIcon, Vector2.zero, Vector2.one, new Vector2(14, 28), new Vector2(-36, -4));
            }
        }

        private void CreateStructureActions()
        {
            _structureActions = (RectTransform)CombatUIFactory.Panel(_battleArea, "StructureActions",
                Color.clear, new Vector2(1, 0.58f), new Vector2(-14, 0), new Vector2(176, 240)).transform;
            _structureActions.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
            ActionFrame = CombatHudRelief.AddPanelFace(_structureActions);
            _structureLabel = CombatUIFactory.Text(_structureActions, "Structure", "", new Vector2(0.5f, 1),
                new Vector2(0, -6), new Vector2(154, 44), 17, _font);
            _structureLabel.color = SiegeUiTheme.Ink;
            _structureLabel.alignment = TextAlignmentOptions.Center;
            _structureProgress = SiegeUiTheme.Plate(_structureActions, "UpgradeProgress", SiegeUiTheme.Scrim);
            _structureProgress.rectTransform.anchorMin = new Vector2(0.5f, 1);
            _structureProgress.rectTransform.anchorMax = new Vector2(0.5f, 1);
            _structureProgress.rectTransform.sizeDelta = new Vector2(154, 6);
            _structureProgress.rectTransform.anchoredPosition = new Vector2(0, -35);
            _structureProgressFill = SiegeUiTheme.Plate(_structureProgress.transform, "Fill", SiegeUiTheme.Brass).rectTransform;
            _structureProgressFill.anchorMin = Vector2.zero;
            _structureProgressFill.anchorMax = Vector2.one;
            _structureProgressFill.offsetMin = Vector2.zero;
            _structureProgressFill.offsetMax = Vector2.zero;
            _upgradeButton = MakeStructureAction(ConstructionOperation.Upgrade, "↑", "Улучшить");
            _forgeWeaponButton = MakeStructureAction(ConstructionOperation.ForgeWeapon, "↑", "Оружие");
            _forgeHealthButton = MakeStructureAction(ConstructionOperation.ForgeHealth, "+", "Здоровье");
            _sellButton = MakeStructureAction(ConstructionOperation.Sell, "−", "Продать");
            SellCaption = _sellButton.transform.Find("Label").GetComponent<TMP_Text>();
            _archersButton = MakeStructureAction(ConstructionOperation.UpgradeArchers, "↑", "Лучники");
            _cannonButton = MakeStructureAction(ConstructionOperation.UpgradeCannon, "↑", "Пушка");
            _archersCost = AddActionCost(_archersButton);
            _cannonCost = AddActionCost(_cannonButton);
            UpgradeCost = AddActionCost(_upgradeButton);
            ForgeWeaponCost = AddActionCost(_forgeWeaponButton);
            ForgeHealthCost = AddActionCost(_forgeHealthButton);
            _structureActions.gameObject.SetActive(false);
        }

        private UnityEngine.UI.Button MakeStructureAction(ConstructionOperation Operation, string Icon, string Caption)
        {
            UnityEngine.UI.Button Button = MakeButton(_structureActions, Operation.ToString(), Caption,
                new Vector2(0.5f, 1), Vector2.zero, new Vector2(162, 76),
                () => SelectStructureAction(Operation), combat: true);
            TMP_Text Symbol = CombatUIFactory.Text(Button.transform, "Icon", Icon, new Vector2(0, 0.5f),
                new Vector2(7, 0), new Vector2(21, 34), 23, _font);
            Symbol.alignment = TextAlignmentOptions.Center;
            Symbol.color = new Color(0.96f, 0.77f, 0.41f);
            TMP_Text Label = Button.transform.Find("Label").GetComponent<TMP_Text>();
            Label.rectTransform.anchorMin = Label.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            Label.rectTransform.anchoredPosition = new Vector2(10, 0);
            Label.rectTransform.sizeDelta = new Vector2(120, 28);
            return Button;
        }

        private void SelectStructureAction(ConstructionOperation Operation)
        {
            if (bCombinedDock && Operation == ConstructionOperation.Sell && !bConfirmSale)
            {
                bConfirmSale = true;
                SellCaption.text = "Продать?";
                return;
            }
            CloseStructureActions();
            _presenter.SubmitStructureAction(Operation, _selectedStructure);
        }

        private void SelectDockAction()
        {
            if (VisibleActions.Count == 1)
            {
                VisibleActions[0].Button.onClick.Invoke();
                return;
            }
            if (bActionsOpen)
            {
                CloseStructureActions();
                return;
            }
            CloseConstructionMenu();
            bActionsOpen = true;
        }

        public void CloseStructureActions()
        {
            bActionsOpen = false;
            if (bConfirmSale)
            {
                bConfirmSale = false;
                SellCaption.text = "Продать";
            }
        }

        private void RenderStructureActions(bool bActive)
        {
            ClientStructureActions Actions = _model.Construction.Actions;
            ClientStructureSnapshot Selected = Actions.Selected;
            if (!bActive)
            {
                Selected = default;
            }
            bool bCombined = Selected.StructureId != 0 && _weaponDock.gameObject.activeSelf && ClientControlSettings.CombinedDock;
            bool bChangedStructure = _selectedStructure != Selected.StructureId || bCombinedDock != bCombined;
            _selectedStructure = Selected.StructureId;
            bCombinedDock = bCombined;
            _weaponDockGraphic.SetCombined(bCombined);
            if (_selectedStructure == 0)
            {
                CloseStructureActions();
                _structureActions.gameObject.SetActive(false);
                return;
            }
            bool bUpgrade = Actions.bCanUpgrade;
            bool bForgeWeapon = Selected.Kind == StructureKind.Forge;
            bool bForgeHealth = bForgeWeapon;
            bool bSell = Selected.Kind != StructureKind.Church;
            if (_model.Tutorial.Active)
            {
                byte Mask = _model.Tutorial.ActionMask;
                bUpgrade &= (Mask & TutorialMission.ActionUpgrade) != 0;
                bSell &= (Mask & TutorialMission.ActionSell) != 0;
                bForgeWeapon &= (Mask & TutorialMission.ActionForgeWeapon) != 0;
                bForgeHealth &= (Mask & TutorialMission.ActionForgeHealth) != 0;
            }
            ResourceAmounts Upgrade = Actions.UpgradeCost;
            _structureLabel.text = BuildingName(Selected.Kind);
            if (Selected.Branch == Combat.TowerBranch.Archers)
            {
                _structureLabel.text = "Лучники";
            }
            else if (Selected.Branch == Combat.TowerBranch.Cannon)
            {
                _structureLabel.text = "Пушка";
            }
            if (Selected.bSupportsUpgrades)
            {
                int Level = Selected.Level;
                if (Selected.Kind == StructureKind.Wall)
                {
                    Level = Actions.WallSectionLevel;
                }
                _structureLabel.text += " " + RomanLevel(Level);
            }
            if (Selected.Kind == StructureKind.Wall)
            {
                if (Actions.bCanUpgrade)
                {
                    _structureLabel.text += " → " + RomanLevel(Actions.UpgradeLevel);
                }
                string Spacing = "\n";
                if (bCombined)
                {
                    Spacing = "   ";
                }
                _structureLabel.text += Spacing + Actions.WallSectionLength.ToString("0.#") + " м";
            }
            bool bUpgrading = Selected.UpgradeSecondsRemaining > 0 && Selected.UpgradeDurationSeconds > 0;
            _structureProgress.gameObject.SetActive(bUpgrading && !bCombined);
            _structureLabel.rectTransform.sizeDelta = new Vector2(154, 44);
            if (bUpgrading)
            {
                _structureLabel.rectTransform.sizeDelta = new Vector2(154, 22);
                _structureProgressFill.anchorMax = new Vector2(
                    Mathf.Clamp01(1 - Selected.UpgradeSecondsRemaining / Selected.UpgradeDurationSeconds), 1);
            }
            ResourceAmounts Weapon = Actions.ForgeWeaponCost;
            ResourceAmounts Health = Actions.ForgeHealthCost;
            bool bChoose = bUpgrade && Actions.bChooseBranch;
            bUpgrade &= !bChoose;
            _archersCost.SetAmounts(Upgrade);
            _cannonCost.SetAmounts(Upgrade);
            UpgradeCost.SetAmounts(Upgrade);
            ForgeWeaponCost.SetAmounts(Weapon);
            ForgeHealthCost.SetAmounts(Health);
            ResourceAmounts Resources = _model.Gameplay.Resources;
            UpgradeCost.SetAvailableResources(Resources);
            _archersCost.SetAvailableResources(Resources);
            _cannonCost.SetAvailableResources(Resources);
            ForgeWeaponCost.SetAvailableResources(Resources);
            ForgeHealthCost.SetAvailableResources(Resources);
            bool bLayoutChanged = bChangedStructure || _archersButton.gameObject.activeSelf != bChoose || _upgradeButton.gameObject.activeSelf != bUpgrade ||
                _forgeWeaponButton.gameObject.activeSelf != bForgeWeapon || _forgeHealthButton.gameObject.activeSelf != bForgeHealth ||
                _sellButton.gameObject.activeSelf != bSell;
            _upgradeButton.interactable = _archersButton.interactable = _cannonButton.interactable = Resources.Covers(Upgrade);
            _forgeWeaponButton.interactable = Selected.UpgradeSecondsRemaining == 0 && Resources.Covers(Weapon);
            _forgeHealthButton.interactable = Selected.UpgradeSecondsRemaining == 0 && Resources.Covers(Health);
            if (bLayoutChanged)
            {
                CloseStructureActions();
                VisibleActions.Clear();
                AddStructureAction(_archersButton, bChoose);
                AddStructureAction(_cannonButton, bChoose);
                AddStructureAction(_upgradeButton, bUpgrade);
                AddStructureAction(_forgeWeaponButton, bForgeWeapon);
                AddStructureAction(_forgeHealthButton, bForgeHealth);
                AddStructureAction(_sellButton, bSell);
                LayoutStructureActions();
            }
            _structureActions.gameObject.SetActive(!bCombined || bActionsOpen);
            if (bCombined)
            {
                string Caption = "Действия";
                bool bEnabled = !_wheel.gameObject.activeSelf && VisibleActions.Count > 0;
                ResourceAmounts Price = default;
                float Progress = -1;
                if (bUpgrading)
                {
                    Progress = _structureProgressFill.anchorMax.x;
                }
                if (VisibleActions.Count == 0)
                {
                    Caption = "Макс. уровень";
                    if (bUpgrading)
                    {
                        Caption = "Улучшение";
                    }
                }
                else if (VisibleActions.Count == 1)
                {
                    UnityEngine.UI.Button Action = VisibleActions[0].Button;
                    Caption = VisibleActions[0].Caption.text;
                    bEnabled &= Action.interactable;
                    if (Action == _upgradeButton)
                    {
                        Price = Upgrade;
                    }
                    else if (Action == _forgeWeaponButton)
                    {
                        Price = Weapon;
                    }
                    else if (Action == _forgeHealthButton)
                    {
                        Price = Health;
                    }
                }
                else if (bActionsOpen)
                {
                    Caption = "Закрыть";
                }
                _weaponDockGraphic.RenderStructure(Selected.Kind, _structureLabel.text, Caption, bEnabled, Price, Resources, Progress);
            }
        }

        private void AddStructureAction(UnityEngine.UI.Button Button, bool bVisible)
        {
            Button.gameObject.SetActive(bVisible);
            if (bVisible)
            {
                VisibleActions.Add((Button, Button.transform.Find("Label").GetComponent<TMP_Text>()));
            }
        }

        private void LayoutStructureActions()
        {
            ActionFrame.gameObject.SetActive(!bCombinedDock);
            _structureLabel.gameObject.SetActive(!bCombinedDock);
            Vector2 Anchor = new Vector2(1, 0.58f);
            Vector2 Position = new Vector2(-14, 0);
            float Scale = 1;
            if (bCombinedDock)
            {
                Anchor = new Vector2(0.5f, 0);
                float RightEdge = _joystick.DefaultCenter.x - _presentation.RunRadius - 16;
                float Width = VisibleActions.Count * 170;
                Scale = Mathf.Min(1, (RightEdge - _battleArea.rect.xMin - 12) / Mathf.Max(1, Width));
                Position = new Vector2(RightEdge - Width * Scale * 0.5f, 114);
            }
            _structureActions.anchorMin = _structureActions.anchorMax = _structureActions.pivot = Anchor;
            _structureActions.anchoredPosition = Position;
            _structureActions.localScale = Vector3.one * Scale;
            _structureActions.sizeDelta = new Vector2(176, 53 + VisibleActions.Count * 80);
            for (int Index = 0; Index < VisibleActions.Count; Index++)
            {
                RectTransform Bounds = (RectTransform)VisibleActions[Index].Button.transform;
                if (bCombinedDock)
                {
                    float Offset = Index - (VisibleActions.Count - 1) * 0.5f;
                    Bounds.anchorMin = Bounds.anchorMax = new Vector2(0.5f, 0);
                    Bounds.anchoredPosition = new Vector2(Offset * 170, 104 - Offset * Offset * 12);
                }
                else
                {
                    Bounds.anchorMin = Bounds.anchorMax = TopCenter;
                    Bounds.anchoredPosition = new Vector2(0, -50 - Index * 80);
                }
            }
        }

        public void DragDivider(Vector2 ScreenPoint)
        {
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_split, ScreenPoint, null, out Vector2 Point))
            {
                float Fraction = 1 - Mathf.InverseLerp(_split.rect.yMin, _split.rect.yMax, Point.y);
                MapRatioRequested?.Invoke(Mathf.Clamp(Fraction, 0.2f, 0.5f));
            }
        }

        private void UpdatePreview()
        {
            if (!_combatPointer.enabled || (_buildPointer == int.MinValue && !_placingWall) || !TryOffer(out ClientConstructionOfferModel Offer))
            {
                return;
            }
            List<Unity.Mathematics.float2> Cells = ConstructionGeometry.Positions(_buildStart, _buildEnd, Offer.HalfExtentMeters, _selectedKind == StructureKind.Wall);
            float Rotation = ConstructionGeometry.Rotation(_buildStart, _buildEnd);
            Unity.Mathematics.float2 HalfExtents = ConstructionGeometry.HalfExtents(_selectedKind, Offer.HalfExtentMeters);
            bool bLevelGround = ConstructionGeometry.UsesLeveledFoundation(_selectedKind);
            RiverMapConfiguration Surface = _mapSurface.Surface;
            ResourceAmounts Cost = new ResourceAmounts(Offer.WoodPrice, Offer.StonePrice, Offer.IronPrice) * Cells.Count;
            bool bAvailable = _model.Gameplay.Resources.Covers(Cost);
            _buildStatus.text = string.Empty;
            ResourceCostView PreviewCost = SelectedBuildingCost;
            if (!UsesTacticalMap)
            {
                PreviewCost = BuildCost;
                BuildCost.gameObject.SetActive(true);
            }
            PreviewCost.SetAmounts(Cost);
            PreviewCost.SetAvailableResources(_model.Gameplay.Resources);
            while (_previews.Count < Cells.Count)
            {
                GameObject Preview = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Preview.name = "PlacementPreview";
                Destroy(Preview.GetComponent<Collider>());
                _previews.Add(Preview);
            }
            for (int Index = 0; Index < _previews.Count; Index++)
            {
                GameObject Preview = _previews[Index];
                Preview.SetActive(Index < Cells.Count);
                if (Index >= Cells.Count)
                {
                    continue;
                }
                float Height = 0;
                bool bSupported = true;
                if (Surface != null)
                {
                    Height = Surface.Height(Cells[Index].x, Cells[Index].y);
                    if (bLevelGround)
                    {
                        bSupported = Surface.TryGetBuildingFoundation(Cells[Index].x, Cells[Index].y, HalfExtents.x,
                            HalfExtents.y, Rotation, out float FoundationHeight);
                        if (bSupported)
                        {
                            Height = FoundationHeight;
                        }
                    }
                    else
                    {
                        bSupported = Surface.CanSupport(Cells[Index].x, Cells[Index].y, HalfExtents.x, HalfExtents.y, Rotation);
                    }
                }
                foreach (ClientStructureSnapshot Structure in _model.Construction.Structures ?? Array.Empty<ClientStructureSnapshot>())
                {
                    if (Structure.Health > 0 && Structure.Kind != StructureKind.Artillery &&
                        !ConstructionGeometry.CanClearForConstruction(Structure.Kind) &&
                        ConstructionGeometry.Overlaps(Cells[Index], HalfExtents, Rotation,
                            new Unity.Mathematics.float2(Structure.Position.x, Structure.Position.z),
                            ConstructionGeometry.HalfExtents(Structure.Kind, Structure.HalfExtent), Structure.RotationRadians))
                    {
                        bSupported = false;
                    }
                }
                Preview.transform.position = new Vector3(Cells[Index].x, Height + 0.2f, Cells[Index].y);
                Preview.transform.rotation = Quaternion.Euler(0, Rotation * Mathf.Rad2Deg, 0);
                Preview.transform.localScale = new Vector3(HalfExtents.x * 2, 0.4f, HalfExtents.y * 2);
                Color Tint = Color.green;
                if (!bAvailable || !bSupported)
                {
                    Tint = Color.red;
                }
                Preview.GetComponent<Renderer>().material.color = Tint;
            }
        }

        private void ApplyMapRatio()
        {
            _safeArea = Screen.safeArea;
            Rect Bounds = _safeArea;
            float MaximumWidth = Bounds.height * _presentation.MaximumViewportAspect;
            if (Bounds.width > MaximumWidth)
            {
                Bounds.x += (Bounds.width - MaximumWidth) * 0.5f;
                Bounds.width = MaximumWidth;
            }
            RectTransform SafeArea = (RectTransform)_split.parent;
            SafeArea.anchorMin = new Vector2(Bounds.xMin / Screen.width, Bounds.yMin / Screen.height);
            SafeArea.anchorMax = new Vector2(Bounds.xMax / Screen.width, Bounds.yMax / Screen.height);
            SafeArea.offsetMin = SafeArea.offsetMax = Vector2.zero;
            FitPauseWindow(SafeArea.rect);
            FitSettingsWindow(SafeArea.rect);
            float MapFraction = 0;
            if (UsesTacticalMap)
            {
                MapFraction = _model.MapFraction;
            }
            _mapArea.anchorMin = new Vector2(0, 1 - MapFraction);
            _mapArea.anchorMax = Vector2.one;
            _battleArea.anchorMin = Vector2.zero;
            _battleArea.anchorMax = new Vector2(1, 1 - MapFraction);
            _mapArea.offsetMin = _mapArea.offsetMax = Vector2.zero;
            _battleArea.offsetMin = _battleArea.offsetMax = Vector2.zero;
            _divider.anchorMin = new Vector2(0, 1 - MapFraction);
            _divider.anchorMax = new Vector2(1, 1 - MapFraction);
            UpdateMapSizeStyle();
            _width = Screen.width;
            _height = Screen.height;
            ConfigureSurface(_combatPointer.transform, PointerRegion.Combat);
            Canvas.ForceUpdateCanvases();
            if (bCombinedDock)
            {
                LayoutStructureActions();
            }
            LayoutBuildingPalette();
            if (UsesTacticalMap)
            {
                FitConstructionOverlay(_buildStatus.rectTransform);
            }
            if (_split.gameObject.activeInHierarchy)
            {
                if (UsesTacticalMap)
                {
                    _mapSurface.Refresh();
                }
                _battleSurface.Refresh();
            }
        }

        private void FitConstructionOverlay(RectTransform overlay)
        {
            float availableHeight = _mapArea.rect.height - StockBarBottom - overlay.anchoredPosition.y;
            float scale = Mathf.Clamp(Mathf.Min(availableHeight / overlay.rect.height, (_mapArea.rect.width - 20) / overlay.rect.width),
                0.5f, 1);
            overlay.localScale = new Vector3(scale, scale, 1);
        }

        private void ConfigureSurface(Transform Target, PointerRegion Region)
        {
            ClientPointerSurface Surface = Target.GetComponent<ClientPointerSurface>();
            if (Surface == null)
            {
                Surface = Target.gameObject.AddComponent<ClientPointerSurface>();
            }
            float Scale = GetComponent<Canvas>().scaleFactor;
            Surface.Configure(_pointers, Region, this, _presentation.JoystickRadius * Scale);
        }

        private void Bind(string Path, UnityEngine.Events.UnityAction Action)
        {
            Transform Target = transform.Find(Path);
            if (Target == null)
            {
                return;
            }
            UnityEngine.UI.Button Button = Target.GetComponent<UnityEngine.UI.Button>();
            Button.onClick.AddListener(Action);
            _bindings.Add((Button, Action));
        }

        private UnityEngine.UI.Button MakeButton(Transform Parent, string Name, string Caption, Vector2 Anchor, Vector2 Position,
            Vector2 Size, UnityEngine.Events.UnityAction Action, bool primary = false, bool combat = false)
        {
            UnityEngine.UI.Button Button = CombatUIFactory.Button(Parent, Name, Caption, Anchor, Position, Size, _font);
            if (combat)
            {
                StyleCombatButton(Button, primary);
            }
            else
            {
                StyleButton(Button, primary);
            }
            Button.onClick.AddListener(Action);
            _bindings.Add((Button, Action));
            return Button;
        }

        private static string ConstructionMessage(ConstructionOutcome Outcome)
        {
            switch (Outcome)
            {
                case ConstructionOutcome.Built: return string.Empty;
                case ConstructionOutcome.InsufficientResources: return "Недостаточно ресурсов";
                case ConstructionOutcome.HeroTooFar: return "Вне зоны действия";
                case ConstructionOutcome.UpgradeInProgress: return "Улучшение уже идёт";
                case ConstructionOutcome.Occupied: return "Место занято";
                case ConstructionOutcome.Blocked: return "Место недоступно";
                case ConstructionOutcome.OutOfBounds: return "Выберите место внутри карты";
                case ConstructionOutcome.CapacityReached: return "Достигнут предел улучшений или построек";
                case ConstructionOutcome.RateLimited: return "Повторите действие чуть позже";
                default: return "Действие недоступно";
            }
        }

        private ResourceCostView AddActionCost(UnityEngine.UI.Button Button)
        {
            TMP_Text Caption = Button.transform.Find("Label").GetComponent<TMP_Text>();
            Caption.rectTransform.anchoredPosition = new Vector2(10, 12);
            return ResourceCostView.Create(Button.transform, _font, new Vector2(10, -15), new Vector2(115, 24));
        }

        internal static string WeaponName(int Model)
        {
            switch (Model) { case 1: return "Копьё"; case 2: return "Топор"; default: return "Меч"; }
        }

        internal static Color RarityColor(WeaponRarity Rarity)
        {
            switch (Rarity)
            {
                case WeaponRarity.Rare: return new Color(0.12f, 0.3f, 0.55f);
                case WeaponRarity.Epic: return new Color(0.35f, 0.15f, 0.5f);
                case WeaponRarity.Legendary: return new Color(0.6f, 0.35f, 0.1f);
                default: return new Color(0.2f, 0.25f, 0.3f);
            }
        }

        private static string BuildingName(StructureKind Kind)
        {
            switch (Kind)
            {
                case StructureKind.Wall: return "Стена";
                case StructureKind.Tower: return "Башня";
                case StructureKind.Sawmill: return "Лесопилка";
                case StructureKind.Quarry: return "Каменоломня";
                case StructureKind.IronMine: return "Шахта";
                case StructureKind.Forge: return "Кузница";
                case StructureKind.HealingShrine: return "Лечение";
                case StructureKind.Church: return "Церковь";
                default: return Kind.ToString();
            }
        }

        private void OnApplicationPause(bool suspended)
        {
            if (_presenter == null) return;
            if (_combatPointer != null) _combatPointer.CancelInput();
            if (_weaponDock != null) _weaponDock.CancelInput();
            CancelConstruction();
            _presenter.SetSuspended(suspended);
        }

        private void OnApplicationFocus(bool bFocused)
        {
            if (!bFocused && _presenter != null)
            {
                _combatPointer.CancelInput();
                _weaponDock.CancelInput();
                SetCharging(false);
            }
        }

        private void OnDestroy()
        {
            _worldPresentation?.ClearOcclusionTarget();
            _presenter?.Dispose();
            _presenter = null;
            foreach (var Binding in _bindings)
            {
                if (Binding.Button != null)
                {
                    Binding.Button.onClick.RemoveListener(Binding.Action);
                }
            }
            foreach (GameObject Preview in _previews)
            {
                if (Preview != null)
                {
                    Material Material = Preview.GetComponent<Renderer>().sharedMaterial;
                    Destroy(Material);
                    Destroy(Preview);
                }
            }
            DestroyTutorialMarker();
            _pointers.Clear();
        }
    }
}
#endif
