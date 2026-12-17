#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Mathematics;
using UnityEngine.Rendering;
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
        private ClientShellPresenter _presenter;
        private ClientShellViewModel _model;
        private RectTransform _connectionRecovery;
        private ConnectionLoadingScreen _connectionScreen;
        private RectTransform _split;
        private Transform _settings;
        private Transform _pause;
        private RectTransform _battleArea;
        private CombatRenderSurface _battleSurface;
        private TMP_FontAsset _font;
        private TMP_Text _connectionStatus;
        private readonly TMP_Text[] ResourceCounts = new TMP_Text[3];
        private ClientCombatHud _combatHud;
        private ClientPointerSurface _combatPointer;
        private ClientJoystickGraphic _joystick;
        private SpecialReadyEdgeEffect _readyEdges;
        private SpecialReadyEdgeEffect _damageEdges;
        private SpecialReadyEdgeEffect _structureAlertEdges;
        private Dictionary<int, uint> _structureHitSequences = new();
        private Dictionary<int, uint> _nextStructureHitSequences = new();
        private readonly List<(int StructureId, Vector3 Position, float HitTime)> _structureAlerts = new();
        private readonly List<TMP_Text> _damageNumbers = new();
        private readonly List<ClientDamageNumber> _damageEvents = new();
        private readonly List<TMP_Text> _infiniteResourceLabels = new();
        private IClientWorldPresentation _worldPresentation;
        private TMP_Text _buildStatus;
        private ResourceCostView UpgradeCost;
        private ResourceCostView _archersCost;
        private ResourceCostView _cannonCost;
        private UnityEngine.UI.Button _archersButton;
        private UnityEngine.UI.Button _cannonButton;
        private ResourceCostView ForgeWeaponCost;
        private ResourceCostView ForgeHealthCost;
        private TMP_Text _gatheringHint;
        private ClientPointerSurface _weaponDock;
        private ClientWeaponDockGraphic _weaponDockGraphic;
        private ClientWeaponWheel _wheel;
        private RectTransform _palette;
        private UnityEngine.UI.ScrollRect BuildingScroll;
        private UnityEngine.UI.HorizontalLayoutGroup BuildingLayout;
        private UnityEngine.UI.Button PreviousBuildings;
        private UnityEngine.UI.Button NextBuildings;
        private float BuildingCardStride;
        private float _cameraZoom = 1;
        private const float WallCursorClearanceMeters = 1.5f;
        private uint _wallOperation;
        private bool _placingWall;
        private float2 _wallStart;
        private Vector3 _constructionPoint;
        private RectTransform _constructionMarker;
        private ClientConstructionOfferModel _wallOffer;
        private Mesh _wallPreviewMesh;
        private MaterialPropertyBlock _wallPreviewColor;
        private Vector2 _movement;
        private bool _run;
        private int _offerCount = -1;
        private uint _lastConstructionOperation;
        private int _width;
        private int _height;
        private Rect _safeArea;
        private bool _bound;
        private bool _artilleryArmed;
        private int _selectedStructure;
        private RectTransform _structureActions;
        private TMP_Text _structureLabel;
        private UnityEngine.UI.Image _structureProgress;
        private RectTransform _structureProgressFill;
        private UnityEngine.UI.Button _sellButton;
        private UnityEngine.UI.Button _upgradeButton;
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

        public bool IsSpecialCharged => _model.Gameplay.ChargeSeconds > 0 && _model.Gameplay.Action.ComboRequired > 0 &&
            _model.Gameplay.Action.SpecialRemaining <= 0 && _model.Gameplay.Action.Combo >= _model.Gameplay.Action.ComboRequired &&
            _model.Gameplay.Action.ChargeProgress >= _model.Gameplay.ChargeSeconds;
        public float ChargeSeconds => _model.Gameplay.ChargeSeconds;
        public float CenterRadius => _presentation.CenterRadius * GetComponent<Canvas>().scaleFactor;
        public bool CanStartCombatGesture => !_wheel.gameObject.activeSelf;
        public ClientGameplaySnapshot Gameplay => _model.Gameplay;

        public void Initialize(IClientSessionPort Port, IClientWorldPresentation WorldPresentation)
        {
            if (_presenter != null)
            {
                throw new InvalidOperationException("Client shell is already initialized.");
            }
            BindLayout();
            _worldPresentation = WorldPresentation;
            _worldPresentation.ConfigureOcclusionCamera(_battleSurface.OutputCamera);
            _presenter = new ClientShellPresenter(this, Port);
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
            if (_model.RunId != Model.RunId)
            {
                ClearStructureAlerts();
                _cameraZoom = 1;
                _placingWall = false;
                _wallOperation = 0;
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
            ClientWeaponSnapshot[] Weapons = Model.Gameplay.Weapons;
            bool bHasWeapon = Weapons != null && Model.Gameplay.Action.ActiveSlot < Weapons.Length;
            _weaponDock.gameObject.SetActive(bActive && bHasWeapon && (!Model.Tutorial.Active || Model.Tutorial.ShowWheel));
            if (bHasWeapon)
            {
                _weaponDockGraphic.Render(Weapons[Model.Gameplay.Action.ActiveSlot]);
            }
            BuildPalette();
            RenderTutorial(Model, bFinished, bGame);
            if (!bActive)
            {
                CloseConstructionMenu();
                ClearStructureAlerts();
                _artilleryArmed = false;
            }
            if (Model.Construction.LastOperationId != _lastConstructionOperation)
            {
                _lastConstructionOperation = Model.Construction.LastOperationId;
                _buildStatus.text = ConstructionMessage(Model.Construction.LastOutcome);
                if (_wallOperation == _lastConstructionOperation)
                {
                    _wallOperation = 0;
                    if (Model.Construction.LastOutcome == ConstructionOutcome.Built)
                    {
                        _placingWall = false;
                    }
                }
            }
            RenderStructureActions();
            if (showBattle || _width != Screen.width || _height != Screen.height || _safeArea != Screen.safeArea)
            {
                ApplyViewport();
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
                if (_paletteRoot.activeSelf || _placingWall)
                {
                    CloseConstructionMenu();
                    _placingWall = false;
                }
                else
                {
                    MenuRequested?.Invoke();
                }
            }
            bool bShowGatheringHint = _combatPointer.enabled && _model.Gameplay.bNearGatheringSource && Direction != Vector2.zero;
            _gatheringHint.gameObject.SetActive(bShowGatheringHint && !_paletteRoot.activeSelf);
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
            RiverMapConfiguration Surface = _worldPresentation.Surface;
            _battleSurface.SetSurface(Surface);
            if (Surface != null)
            {
                _battleSurface.SetBackdrop(_presentation.BattleBackdropShader, _presentation.BattleBackdropForSeed(Surface.Seed));
            }
            else
            {
                _battleSurface.ClearBackdrop();
            }
            UpdateDamageNumbers(Battle);
            UpdateInfiniteResourceLabels(Battle);
            UpdateStructureAlerts(Battle);
            if (_paletteRoot.activeSelf)
            {
                Vector3 Viewport = Battle.WorldToViewportPoint(_constructionPoint);
                _constructionMarker.anchorMin = _constructionMarker.anchorMax = new Vector2(Viewport.x, Viewport.y);
                _constructionMarker.gameObject.SetActive(Viewport.z > 0 && Viewport.x >= 0 && Viewport.x <= 1 &&
                    Viewport.y >= 0 && Viewport.y <= 1);
            }
            DrawWallPreview(Battle, Surface);
        }

        public void AdjustCameraZoom(float Scale)
        {
            _cameraZoom = Mathf.Clamp(_cameraZoom * Scale, 1, 1.65f);
        }

        private float2 WallPreviewEnd()
        {
            float2 Hero = new float2(_model.HeroPosition.x, _model.HeroPosition.z);
            float2 Offset = Hero - _wallStart;
            float Distance = math.length(Offset);
            float Spacing = _wallOffer.HalfExtentMeters * 2;
            float Reach = math.min(math.max(0, Distance - _wallOffer.HalfExtentMeters - WallCursorClearanceMeters),
                math.max(0, (_wallOffer.MaximumWallCells - 1) * Spacing - 0.001f));
            return _wallStart + math.normalizesafe(Offset) * Reach;
        }

        private void DrawWallPreview(Camera Battle, RiverMapConfiguration Surface)
        {
            if (!_placingWall || !_combatPointer.enabled)
            {
                return;
            }
            float2 End = WallPreviewEnd();
            List<float2> Segments = ConstructionGeometry.Positions(_wallStart, End, _wallOffer.HalfExtentMeters, true);
            if (_wallPreviewMesh == null)
            {
                _wallPreviewMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                _wallPreviewColor = new MaterialPropertyBlock();
            }
            float Rotation = ConstructionGeometry.Rotation(_wallStart, End);
            float2 Extents = ConstructionGeometry.HalfExtents(StructureKind.Wall, _wallOffer.HalfExtentMeters);
            float Height = _presentation.BuildingHeightMeters(StructureKind.Wall);
            foreach (float2 Center in Segments)
            {
                float Ground = 0;
                bool bSupported = Surface == null || Surface.TryGetBuildingFoundation(Center.x, Center.y, Extents.x, Extents.y,
                    Rotation, out Ground);
                Color Tint = new Color(0.90f, 0.72f, 0.37f, 0.45f);
                if (!bSupported)
                {
                    Ground = Surface.Height(Center.x, Center.y);
                    Tint = new Color(0.90f, 0.29f, 0.18f, 0.45f);
                }
                _wallPreviewColor.SetColor("_BaseColor", Tint);
                Matrix4x4 Matrix = Matrix4x4.TRS(new Vector3(Center.x, Ground + Height * 0.5f, Center.y),
                    Quaternion.Euler(0, Rotation * Mathf.Rad2Deg, 0), new Vector3(Extents.x * 2, Height, Extents.y * 2));
                Graphics.DrawMesh(_wallPreviewMesh, Matrix, _presentation.ObstructingBuildingMaterial, 0, Battle, 0,
                    _wallPreviewColor, ShadowCastingMode.Off, false);
            }
        }

        private void ClearStructureAlerts()
        {
            _structureHitSequences.Clear();
            _nextStructureHitSequences.Clear();
            _structureAlerts.Clear();
            _structureAlertEdges.SetDirectional(Vector4.zero);
        }

        private void UpdateStructureAlerts(Camera Battle)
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

            Vector4 Strengths = Vector4.zero;
            float Pulse = 0.60f + 0.40f * Mathf.Cos(Now * 7.3f);
            for (int Index = _structureAlerts.Count - 1; Index >= 0; Index--)
            {
                var Alert = _structureAlerts[Index];
                float Age = Now - Alert.HitTime;
                if (Age >= AlertSeconds)
                {
                    _structureAlerts.RemoveAt(Index);
                    continue;
                }
                Vector3 Displacement = Alert.Position - _model.HeroPosition;
                Displacement.y = 0;
                float Horizontal = Vector3.Dot(Displacement, Battle.transform.right);
                float Vertical = Vector3.Dot(Displacement, Battle.transform.up);
                float Dominant = Mathf.Max(Mathf.Abs(Horizontal), Mathf.Abs(Vertical));
                float Opacity = Mathf.Clamp01((AlertSeconds - Age) / 0.42f) * (0.25f + 0.38f * Pulse);
                if (Dominant < 0.1f)
                {
                    Strengths = Vector4.Max(Strengths, Vector4.one * (Opacity * 0.65f));
                    continue;
                }
                Vector4 Edges = new Vector4(Mathf.Max(0, -Horizontal), Mathf.Max(0, Horizontal),
                    Mathf.Max(0, Vertical), Mathf.Max(0, -Vertical));
                Strengths = Vector4.Max(Strengths, Edges * (Opacity / Dominant));
            }
            _structureAlertEdges.SetDirectional(Strengths);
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
            CloseConstructionMenu();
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

        public void SelectConstructionPoint(Vector2 ScreenPoint)
        {
            if (!_combatPointer.enabled || _wallOperation != 0)
            {
                return;
            }
            if (_artilleryArmed)
            {
                if (_battleSurface.TryGetWorldPoint(ScreenPoint, out Vector3 Point))
                {
                    _artilleryArmed = false;
                    CloseConstructionMenu();
                    _presenter.SubmitStructureAction(ConstructionOperation.Artillery, 0, Point.x, Point.z);
                }
                return;
            }
            if (_placingWall)
            {
                float2 End = WallPreviewEnd();
                if (ConstructionGeometry.SegmentCount(_wallStart, End, _wallOffer.HalfExtentMeters, true) > 1)
                {
                    _wallOperation = _presenter.SubmitConstruction(_wallOffer, _wallStart, End);
                }
                return;
            }
            if (_buildingButtons.Count == 0 || (_model.Tutorial.Active && _model.Tutorial.PaletteKind == 0) ||
                !_battleSurface.TryGetWorldPoint(ScreenPoint, out Vector3 ConstructionPoint))
            {
                return;
            }

            _constructionPoint = ConstructionPoint;
            _buildStatus.text = string.Empty;
            bool bWasOpen = _paletteRoot.activeSelf;
            _paletteRoot.SetActive(true);
            if (!bWasOpen)
            {
                LayoutBuildingPalette();
            }
        }

        public void CloseConstructionMenu()
        {
            _paletteRoot.SetActive(false);
            _constructionMarker.gameObject.SetActive(false);
        }

        private void BuildAtSelectedPoint(ClientConstructionOfferModel Offer)
        {
            if (!_paletteRoot.activeSelf || !_combatPointer.enabled ||
                (_model.Tutorial.Active && (byte)Offer.Kind != _model.Tutorial.PaletteKind))
            {
                return;
            }
            CloseConstructionMenu();
            float2 Position = new float2(_constructionPoint.x, _constructionPoint.z);
            if (Offer.Kind == StructureKind.Wall)
            {
                _wallStart = Position;
                _wallOffer = Offer;
                _placingWall = true;
                return;
            }
            _presenter.SubmitConstruction(Offer, Position, Position);
        }

        private void BindLayout()
        {
            if (_bound)
            {
                return;
            }
            _bound = true;
            if (_renderCatalog == null || _presentation == null)
            {
                throw new InvalidOperationException("Client presentation assets are required.");
            }
            _split = (RectTransform)transform.Find("PhoneSafeArea/SplitContainer");
            _settings = transform.Find("PhoneSafeArea/SettingsModal");
            _pause = transform.Find("PhoneSafeArea/PauseOverlay");
            _battleArea = (RectTransform)_split.Find("BattleViewport");
            _battleSurface = _battleArea.Find("BattleRenderSurface").GetComponent<CombatRenderSurface>();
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
            foreach (string Name in new[] { "SpecialReadyEdges", "CombatDamageEdges", "StructureAlertEdges" })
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
                else if (Name == "CombatDamageEdges")
                {
                    _damageEdges = Graphic;
                    Graphic.bParticles = false;
                }
                else
                {
                    _structureAlertEdges = Graphic;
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
            string[] resourceNames = { "Дерево", "Камень", "Железо" };
            for (int ResourceIndex = 0; ResourceIndex < ResourceCounts.Length; ResourceIndex++)
            {
                RectTransform Bounds = CombatHudRelief.Plate(stock, ((ResourceKind)(ResourceIndex + 1)) + "Resource");
                SiegeUiTheme.Place(Bounds, new Vector2(ResourceIndex * 0.26f, 0), new Vector2((ResourceIndex + 1) * 0.26f, 1),
                    new Vector2(4, 5), new Vector2(-2, -5));
                var IconObject = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(ResourceIconGraphic));
                IconObject.transform.SetParent(Bounds, false);
                var Icon = IconObject.GetComponent<ResourceIconGraphic>();
                Icon.rectTransform.anchorMin = Icon.rectTransform.anchorMax = new Vector2(0, 0.5f);
                Icon.rectTransform.anchoredPosition = new Vector2(29, 1);
                Icon.rectTransform.sizeDelta = Vector2.one * 42;
                Icon.SetKind((ResourceKind)(ResourceIndex + 1));
                TMP_Text name = CombatUIFactory.Text(Bounds, "Resource name", resourceNames[ResourceIndex], Vector2.up,
                    Vector2.zero, Vector2.zero, 18, _font);
                name.color = SiegeUiTheme.Muted;
                SiegeUiTheme.Place(name.rectTransform, Vector2.up, Vector2.one, new Vector2(54, -30), new Vector2(-10, -5));
                ResourceCounts[ResourceIndex] = CombatUIFactory.Text(Bounds, "Amount", "0", Vector2.zero,
                    Vector2.zero, Vector2.zero, 25, _font);
                ResourceCounts[ResourceIndex].color = SiegeUiTheme.Ink;
                ResourceCounts[ResourceIndex].fontStyle = FontStyles.Bold;
                ResourceCounts[ResourceIndex].enableAutoSizing = true;
                ResourceCounts[ResourceIndex].fontSizeMin = 15;
                ResourceCounts[ResourceIndex].fontSizeMax = 25;
                ResourceCounts[ResourceIndex].textWrappingMode = TextWrappingModes.NoWrap;
                SiegeUiTheme.Place(ResourceCounts[ResourceIndex].rectTransform, Vector2.zero, Vector2.right,
                    new Vector2(54, 7), new Vector2(-10, 34));
            }
            var artillery = MakeButton(stock, "Artillery", string.Empty, Vector2.one, Vector2.zero, Vector2.zero,
                () =>
                {
                    _artilleryArmed = true;
                    _placingWall = false;
                    CloseConstructionMenu();
                },
                primary: true, combat: true);
            SiegeUiTheme.Place((RectTransform)artillery.transform, new Vector2(0.78f, 0), Vector2.one,
                new Vector2(3, 4), new Vector2(-3, -4));
            RectTransform trebuchetIcon = CombatHudRelief.BuildingIcon(artillery.transform, StructureKind.Artillery);
            CombatUIFactory.Stretch(trebuchetIcon, new Vector2(5, 3), new Vector2(-5, -5));
            _artilleryButton = artillery;
            GameObject Vitals = new GameObject("BattleVitals", typeof(RectTransform), typeof(ClientCombatHud));
            Vitals.transform.SetParent(_battleArea, false);
            _combatHud = Vitals.GetComponent<ClientCombatHud>();
            _combatHud.Initialize(_battleArea, _font);
            CreateTutorialPanel();
            _buildStatus = CombatUIFactory.Text(_battleArea, "BuildStatus", "", new Vector2(0.5f, 0),
                new Vector2(0, BuildingPaletteTop + 28), new Vector2(620, 50), 20, _font);
            _buildStatus.raycastTarget = false;
            _buildStatus.color = SiegeUiTheme.Ink;
            _buildStatus.alignment = TextAlignmentOptions.Center;
            _buildStatus.outlineWidth = 0.22f;
            _buildStatus.outlineColor = SiegeUiTheme.Background;
            var Marker = new GameObject("ConstructionPoint", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            _constructionMarker = (RectTransform)Marker.transform;
            _constructionMarker.SetParent(_battleArea, false);
            _constructionMarker.sizeDelta = new Vector2(16, 16);
            _constructionMarker.localRotation = Quaternion.Euler(0, 0, 45);
            var MarkerImage = Marker.GetComponent<UnityEngine.UI.Image>();
            MarkerImage.color = SiegeUiTheme.Brass;
            MarkerImage.raycastTarget = false;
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
            _weaponDockGraphic.Initialize(_font, _presentation.MaximumViewportAspect);
            ConfigureSurface(Dock.transform, PointerRegion.Wheel);
            _weaponDock = Dock.GetComponent<ClientPointerSurface>();
            GameObject Selection = new GameObject("WeaponSelection", typeof(RectTransform), typeof(ClientWeaponWheel));
            Selection.transform.SetParent(_split, false);
            CombatUIFactory.Stretch((RectTransform)Selection.transform, Vector2.zero, Vector2.zero);
            _wheel = Selection.GetComponent<ClientWeaponWheel>();
            _wheel.Initialize(_font);
            Dock.transform.SetAsLastSibling();
            Transform Palette = _battleArea.Find("BuildingPalette");
            _paletteRoot = Palette.gameObject;
            UnityEngine.UI.ScrollRect Scroll = Palette.GetComponent<UnityEngine.UI.ScrollRect>();
            _palette = Scroll.content;
            BuildingScroll = Scroll;
            RectTransform PaletteBounds = (RectTransform)Palette;
            PaletteBounds.anchorMin = Vector2.zero;
            PaletteBounds.anchorMax = Vector2.right;
            PaletteBounds.pivot = new Vector2(0.5f, 0);
            PaletteBounds.offsetMin = new Vector2(10, BuildingPaletteBottom);
            PaletteBounds.offsetMax = new Vector2(-10, BuildingPaletteTop);
            var PaletteBackground = Palette.gameObject.AddComponent<UnityEngine.UI.Image>();
            PaletteBackground.color = Color.clear;
            CombatHudRelief.AddPanelFace(PaletteBounds);
            CombatUIFactory.Stretch(Scroll.viewport, new Vector2(48, 0), new Vector2(-48, 0));
            Scroll.viewport.GetComponent<UnityEngine.UI.Mask>().showMaskGraphic = false;
            _palette.anchorMin = Vector2.zero;
            _palette.anchorMax = Vector2.up;
            _palette.pivot = Vector2.zero;
            _palette.anchoredPosition = Vector2.zero;
            _palette.sizeDelta = new Vector2(0, 0);
            BuildingLayout = _palette.gameObject.AddComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            BuildingLayout.childAlignment = TextAnchor.LowerLeft;
            BuildingLayout.padding = new RectOffset(0, 0, 8, 8);
            BuildingLayout.spacing = _presentation.BuildingCardSpacing;
            BuildingLayout.childControlWidth = false;
            BuildingLayout.childControlHeight = false;
            BuildingLayout.childForceExpandWidth = false;
            BuildingLayout.childForceExpandHeight = false;
            Scroll.horizontal = true;
            Scroll.vertical = false;
            Scroll.inertia = false;
            Scroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;
            PreviousBuildings = MakeButton(Palette, "PreviousBuildings", "‹", new Vector2(0, 0.5f), new Vector2(4, 0), new Vector2(40, _presentation.BuildingPaletteHeight - 16), () => MoveBuildingPalette(-1), combat: true);
            NextBuildings = MakeButton(Palette, "NextBuildings", "›", new Vector2(1, 0.5f), new Vector2(-4, 0), new Vector2(40, _presentation.BuildingPaletteHeight - 16), () => MoveBuildingPalette(1), combat: true);
            var PaletteEvents = Palette.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>();
            var EndDrag = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = UnityEngine.EventSystems.EventTriggerType.EndDrag };
            EndDrag.callback.AddListener(Event => SnapBuildingPalette());
            PaletteEvents.triggers.Add(EndDrag);
            Scroll.onValueChanged.AddListener(Position => UpdateBuildingPaletteArrows());
            MakeButton(Palette, "CloseConstruction", "×", Vector2.one, new Vector2(-26, 24),
                new Vector2(46, 44), CloseConstructionMenu, combat: true);
            CloseConstructionMenu();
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
            for (int Index = 0; Index < Offers.Length; Index++)
            {
                ClientConstructionOfferModel Offer = Offers[Index];
                UnityEngine.UI.Button Button = MakeButton(_palette, Offer.Kind.ToString(), BuildingName(Offer.Kind),
                    new Vector2(0, 0.5f), new Vector2(Index * 150, 0), new Vector2(140, 72),
                    () => BuildAtSelectedPoint(Offer), combat: true);
                StyleBuildingCard(Button, Offer.Kind);
                ResourceCostView Cost = ResourceCostView.Create(Button.transform, _font, new Vector2(0, 3), new Vector2(130, 24));
                var costRect = (RectTransform)Cost.transform;
                costRect.anchorMin = costRect.anchorMax = new Vector2(0.5f, 0.125f);
                Cost.SetAmounts(new ResourceAmounts(Offer.WoodPrice, Offer.StonePrice, Offer.IronPrice));
                _buildingButtons.Add(Offer.Kind, Button);
            }
            LayoutBuildingPalette();
        }

        private static void StyleBuildingCard(UnityEngine.UI.Button button, StructureKind kind)
        {
            RectTransform icon = CombatHudRelief.BuildingIcon(button.transform, kind);
            SiegeUiTheme.Place(icon, new Vector2(0.5f, 0.47f), new Vector2(0.5f, 1),
                new Vector2(-34, 0), new Vector2(34, -5));
            var caption = button.transform.Find("Label").GetComponent<TMP_Text>();
            SiegeUiTheme.Place(caption.rectTransform, new Vector2(0, 0.27f), new Vector2(1, 0.47f),
                new Vector2(6, 0), new Vector2(-6, 0));
            caption.fontSizeMin = 13;
            caption.fontSizeMax = 20;
            caption.textWrappingMode = TextWrappingModes.NoWrap;
            caption.overflowMode = TextOverflowModes.Ellipsis;
        }

        private void LayoutBuildingPalette()
        {
            float ViewportWidth = BuildingScroll.viewport.rect.width;
            if (ViewportWidth <= 0)
            {
                return;
            }
            int VisibleCards = Mathf.Min(_presentation.BuildingCardsVisible, Mathf.Max(1, _offerCount));
            float Spacing = _presentation.BuildingCardSpacing;
            float CardWidth = (ViewportWidth - Spacing * (VisibleCards - 1)) / VisibleCards;
            float FirstCard = 0;
            if (BuildingCardStride > 0)
            {
                FirstCard = Mathf.Round(-_palette.anchoredPosition.x / BuildingCardStride);
            }
            BuildingCardStride = CardWidth + Spacing;
            float ContentWidth = Mathf.Max(ViewportWidth, _offerCount * BuildingCardStride - Spacing);
            _palette.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, ContentWidth);
            foreach (ClientConstructionOfferModel Offer in _model.Construction.Offers ?? Array.Empty<ClientConstructionOfferModel>())
            {
                UnityEngine.UI.Button Button = _buildingButtons[Offer.Kind];
                RectTransform Bounds = (RectTransform)Button.transform;
                Bounds.sizeDelta = new Vector2(CardWidth, _presentation.BuildingPaletteHeight - 16);
                ResourceCostView Cost = Button.GetComponentInChildren<ResourceCostView>(true);
                ((RectTransform)Cost.transform).sizeDelta = new Vector2(CardWidth - 16, 24);
                Cost.RefreshLayout();
            }
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(_palette);
            _palette.anchoredPosition = new Vector2(-Mathf.Clamp(FirstCard * BuildingCardStride, 0, ContentWidth - ViewportWidth), 0);
            UpdateBuildingPaletteArrows();
        }

        private void MoveBuildingPalette(int Direction)
        {
            BuildingScroll.StopMovement();
            float Maximum = Mathf.Max(0, _palette.rect.width - BuildingScroll.viewport.rect.width);
            float Position = -_palette.anchoredPosition.x + Direction * BuildingCardStride * _presentation.BuildingCardsVisible;
            _palette.anchoredPosition = new Vector2(-Mathf.Clamp(Position, 0, Maximum), 0);
            UpdateBuildingPaletteArrows();
        }

        private void SnapBuildingPalette()
        {
            if (BuildingCardStride <= 0)
            {
                return;
            }
            BuildingScroll.StopMovement();
            float Maximum = Mathf.Max(0, _palette.rect.width - BuildingScroll.viewport.rect.width);
            float Position = Mathf.Round(-_palette.anchoredPosition.x / BuildingCardStride) * BuildingCardStride;
            _palette.anchoredPosition = new Vector2(-Mathf.Clamp(Position, 0, Maximum), 0);
            UpdateBuildingPaletteArrows();
        }

        private void UpdateBuildingPaletteArrows()
        {
            float Maximum = Mathf.Max(0, _palette.rect.width - BuildingScroll.viewport.rect.width);
            PreviousBuildings.interactable = -_palette.anchoredPosition.x > 0.5f;
            NextBuildings.interactable = -_palette.anchoredPosition.x < Maximum - 0.5f;
        }

        private void CreateStructureActions()
        {
            _structureActions = (RectTransform)CombatUIFactory.Panel(_battleArea, "StructureActions",
                Color.clear, new Vector2(1, 0.58f), new Vector2(-14, 0), new Vector2(176, 240)).transform;
            _structureActions.GetComponent<UnityEngine.UI.Image>().raycastTarget = false;
            CombatHudRelief.AddPanelFace(_structureActions);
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
                () => _presenter.SubmitStructureAction(Operation, _selectedStructure), combat: true);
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

        private void RenderStructureActions()
        {
            ClientStructureActions Actions = _model.Construction.Actions;
            ClientStructureSnapshot Selected = Actions.Selected;
            if (_model.Screen != ClientShellScreen.Game)
            {
                Selected = default;
            }
            bool bChangedStructure = _selectedStructure != Selected.StructureId;
            _selectedStructure = Selected.StructureId;
            _structureActions.gameObject.SetActive(_selectedStructure != 0);
            if (_selectedStructure == 0)
            {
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
                _structureLabel.text += "\n" + Actions.WallSectionLength.ToString("0.#") + " м";
            }
            bool bUpgrading = Selected.UpgradeSecondsRemaining > 0 && Selected.UpgradeDurationSeconds > 0;
            _structureProgress.gameObject.SetActive(bUpgrading);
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
            bool bLayoutChanged = bChangedStructure || _archersButton.gameObject.activeSelf != bChoose || _upgradeButton.gameObject.activeSelf != bUpgrade ||
                _forgeWeaponButton.gameObject.activeSelf != bForgeWeapon || _forgeHealthButton.gameObject.activeSelf != bForgeHealth ||
                _sellButton.gameObject.activeSelf != bSell;
            _upgradeButton.interactable = _archersButton.interactable = _cannonButton.interactable = Resources.Covers(Upgrade);
            _forgeWeaponButton.interactable = Selected.UpgradeSecondsRemaining == 0 && Resources.Covers(Weapon);
            _forgeHealthButton.interactable = Selected.UpgradeSecondsRemaining == 0 && Resources.Covers(Health);
            if (!bLayoutChanged)
            {
                return;
            }
            float Top = 50;
            PositionStructureAction(_archersButton, bChoose, ref Top);
            PositionStructureAction(_cannonButton, bChoose, ref Top);
            PositionStructureAction(_upgradeButton, bUpgrade, ref Top);
            PositionStructureAction(_forgeWeaponButton, bForgeWeapon, ref Top);
            PositionStructureAction(_forgeHealthButton, bForgeHealth, ref Top);
            PositionStructureAction(_sellButton, bSell, ref Top);
            _structureActions.sizeDelta = new Vector2(_structureActions.sizeDelta.x, Top + 3);
        }

        private static void PositionStructureAction(UnityEngine.UI.Button Button, bool bVisible, ref float Top)
        {
            Button.gameObject.SetActive(bVisible);
            if (bVisible)
            {
                ((RectTransform)Button.transform).anchoredPosition = new Vector2(0, -Top);
                Top += ((RectTransform)Button.transform).sizeDelta.y + 4;
            }
        }

        private void ApplyViewport()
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
            _width = Screen.width;
            _height = Screen.height;
            _combatPointer.CancelInput();
            _weaponDock.CancelInput();
            ConfigureSurface(_combatPointer.transform, PointerRegion.Combat);
            Canvas.ForceUpdateCanvases();
            LayoutBuildingPalette();
            if (_split.gameObject.activeInHierarchy)
            {
                _battleSurface.Refresh();
            }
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
            CloseConstructionMenu();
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
            DestroyTutorialMarker();
            _pointers.Clear();
        }
    }
}
#endif
