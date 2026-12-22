#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Mathematics;
using UnityEngine;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.Construction;

namespace VaticanDefendor.Client.Shell
{
    public sealed partial class ClientShellView
    {
        private float _cameraZoom = 1;
        private RectTransform _mapFrame;
        private GameObject _closeMap;
        private RectTransform _mapControls;
        private const float MapButtonBottom = 24;
        public bool MapBuilding => MapExpanded && _selectedKind != 0 && !_placingWall && _wallOperation == 0;
        public bool DrawingMapWall => MapBuilding && _selectedKind == StructureKind.Wall;
        private int _mapSibling;
        private Vector2 _mapCenter;
        private const float MaxMapZoom = 4;
        private float _mapZoom = 1;
        private float _mapPinchDistance;
        private Vector2 _mapPinchAnchor;
        private float _mapBaseSize;
        public bool MapExpanded { get; private set; }
        private bool _placingWall;
        private uint _wallOperation;
        private Vector3 _constructionPoint;
        private RectTransform _constructionMarker;
        private bool _hasConstructionPoint;
        private bool _canChooseWeapon;
        private bool _canChooseBuilding;
        private float _switchProgress;

        private float ButtonBottom => _joystick.DefaultCenter.y - _joystick.rectTransform.rect.yMin + _presentation.RunRadius + 24;
        private float ButtonStride => _presentation.ButtonSize + 12;

        public void ToggleMap()
        {
            if (!MapExpanded && (!_combatPointer.enabled || _model.Screen != ClientShellScreen.Game ||
                (UsesTacticalMap && (_selectedKind != 0 || _model.Tutorial.ShowArtillery))))
            {
                return;
            }
            MapExpanded = !MapExpanded;
            _mapSurface.GetComponent<ClientPointerSurface>().CancelInput();
            if (MapExpanded)
            {
                _combatPointer.CancelInput();
                CloseChoices();
                CloseStructureActions();
                SetCharging(false);
                SetTouchMovement(Vector2.zero, false);
                _presenter.SubmitMovement(Vector2.zero, false);
                _mapZoom = 1;
                _mapCenter = new Vector2(_model.HeroPosition.x, _model.HeroPosition.z);
                _mapSibling = _mapArea.GetSiblingIndex();
                // The safe-area mask clips the outer edges of a full-screen map.
                _mapArea.SetParent(transform, false);
                _closeMap.transform.SetAsLastSibling();
                _switchProgress = 0;
                _buildStatus.text = string.Empty;
            }
            else
            {
                CloseChoices();
                if (!_placingWall && _wallOperation == 0)
                {
                    CancelConstruction();
                }
                _mapArea.SetParent(_split, false);
                _mapArea.SetSiblingIndex(_mapSibling);
            }
            LayoutMapControls();
            _closeMap.SetActive(MapExpanded);
            _mapFrame.gameObject.SetActive(!MapExpanded);
            ApplyMapRatio();
        }

        private void LayoutMapControls()
        {
            // Use the same offers, prices and selection on both surfaces.
            RectTransform parent = MapExpanded ? _mapControls : _split;
            _mapControls.gameObject.SetActive(MapExpanded);
            _palette.transform.SetParent(parent, false);
            _stock.SetParent(parent, false);
            _buildStatus.transform.SetParent(MapExpanded ? _mapControls : _battleArea, false);
            _buildStatus.rectTransform.anchoredPosition = new Vector2(0, MapExpanded ? 124 : 320);
            float bottom = MapExpanded ? MapButtonBottom : ButtonBottom + ButtonStride;
            var hammer = (RectTransform)OpenConstructionButton.transform;
            hammer.SetParent(parent, false);
            hammer.anchoredPosition = new Vector2(-16, bottom);
            hammer.sizeDelta = ((RectTransform)_weaponButton.transform).sizeDelta = Vector2.one * _presentation.ButtonSize;
            var cancel = (RectTransform)CancelSelectionButton.transform;
            cancel.SetParent(parent, false);
            cancel.anchoredPosition = new Vector2(-16 - ButtonStride, bottom);
            RefreshChoiceButtons();
        }

        private void ToggleConstructionMenu()
        {
            if (_palette.IsOpen)
            {
                CloseChoices();
            }
            else
            {
                OpenConstructionMenu(false);
            }
        }

        public void PanMap(Vector2 screenDelta)
        {
            Camera camera = _mapSurface.OutputCamera;
            float pixels = UnityEngine.Device.Screen.height;
            _mapCenter -= screenDelta * (2 * camera.orthographicSize / Mathf.Max(1, pixels));
        }

        public void BeginMapPinch(Vector2 first, Vector2 second)
        {
            _mapPinchDistance = Mathf.Max(1, Vector2.Distance(first, second)) / _mapZoom;
            _mapPinchAnchor = _mapCenter + MapFocusOffset(first, second);
        }

        public void UpdateMapPinch(Vector2 first, Vector2 second)
        {
            _mapZoom = Mathf.Clamp(Vector2.Distance(first, second) / _mapPinchDistance, 1, MaxMapZoom);
            // Keep the original world point between the fingers, even when both fingers move.
            _mapCenter = _mapPinchAnchor - MapFocusOffset(first, second);
        }

        private Vector2 MapFocusOffset(Vector2 first, Vector2 second)
        {
            Vector2 screen = new(UnityEngine.Device.Screen.width, UnityEngine.Device.Screen.height);
            Vector2 offset = (first + second - screen) * 0.5f;
            return offset * (2 * _mapBaseSize / (_mapZoom * Mathf.Max(1, screen.y)));
        }

        private void PositionExpandedMap(Camera camera, Vector3 center, float halfSize)
        {
            // Fit the long axis at minimum zoom. Drag to see the rest.
            _mapBaseSize = halfSize / Mathf.Max(1, camera.aspect);
            camera.orthographicSize = _mapBaseSize / _mapZoom;
            Vector2 limits = new(halfSize - camera.orthographicSize * camera.aspect,
                halfSize - camera.orthographicSize);
            _mapCenter.x = Mathf.Clamp(_mapCenter.x, center.x - limits.x, center.x + limits.x);
            _mapCenter.y = Mathf.Clamp(_mapCenter.y, center.z - limits.y, center.z + limits.y);
            camera.transform.position = new Vector3(_mapCenter.x, camera.transform.position.y, _mapCenter.y);
        }

        public void EndMapSwipe(Vector2 offset)
        {
            if (UsesTacticalMap && _selectedKind == 0 && !_model.Tutorial.Active && !ChoicesOpen &&
                _combatPointer.enabled && -offset.y >= _presentation.MapSwipeDistance * _joystick.canvas.scaleFactor &&
                -offset.y > Mathf.Abs(offset.x))
            {
                _presenter.StartMapSlowMotion();
            }
        }

        public void AdjustCameraZoom(float Scale)
        {
            if (!UsesTacticalMap)
            {
                _cameraZoom = Mathf.Clamp(_cameraZoom * Scale, 1, 1.65f);
            }
        }

        public void SelectConstructionPoint(Vector2 ScreenPoint)
        {
            if (UsesTacticalMap || !_combatPointer.enabled || _wallOperation != 0)
            {
                return;
            }
            if (_model.Tutorial.Active && _model.Tutorial.ShowArtillery)
            {
                if (_battleSurface.TryGetWorldPoint(ScreenPoint, out Vector3 Point))
                {
                    CloseChoices();
                    _presenter.SubmitStructureAction(ConstructionOperation.Artillery, 0, Point.x, Point.z);
                }
                return;
            }
            if (_placingWall)
            {
                UpdateWallEnd();
                if (TryOffer(out ClientConstructionOfferModel Wall) &&
                    ConstructionGeometry.SegmentCount(_buildStart, _buildEnd, Wall.HalfExtentMeters, true) > 1)
                {
                    _wallOperation = _presenter.SubmitConstruction(Wall.DefinitionId, _buildStart.x, _buildStart.y,
                        _buildEnd.x, _buildEnd.y);
                }
                return;
            }
            if (_buildingButtons.Count == 0 || (_model.Tutorial.Active && _model.Tutorial.PaletteKind == 0) ||
                !_battleSurface.TryGetWorldPoint(ScreenPoint, out Vector3 ConstructionPoint))
            {
                return;
            }
            _constructionPoint = ConstructionPoint;
            if (TryOffer(out ClientConstructionOfferModel selected))
            {
                BuildAtSelectedPoint(selected);
                return;
            }
            OpenConstructionMenu(true);
        }

        private void OpenConstructionMenu(bool hasPoint)
        {
            CloseChoices();
            CloseStructureActions();
            CancelBuildGesture();
            _hasConstructionPoint = hasPoint;
            _buildStatus.text = string.Empty;
            ShowSlider(_palette);
            RefreshCosts();
        }

        private void ShowSlider(CombatChoiceSlider slider)
        {
            float bottom = (MapExpanded ? MapButtonBottom : ButtonBottom) + ButtonStride;
            float top = MapExpanded ? _mapControls.rect.height - 120 : _split.rect.height + _combatHud.Bottom - 12;
            slider.Show(bottom, Mathf.Max(_presentation.BuildingPaletteHeight + 12, top - bottom));
            RefreshChoiceButtons();
        }

        private void RefreshChoiceButtons()
        {
            _weaponButton.gameObject.SetActive(_canChooseWeapon && !MapExpanded && !_weapons.IsOpen);
            OpenConstructionButton.gameObject.SetActive(_canChooseBuilding && (MapExpanded || !_palette.IsOpen));
        }

        private void AnimateChoiceButtons()
        {
            if (MapExpanded)
            {
                return;
            }
            float target = ChoicesOpen ? 1 : 0;
            if (_switchProgress == target)
            {
                return;
            }
            _switchProgress = Mathf.MoveTowards(_switchProgress, target, Time.unscaledDeltaTime / 0.14f);
            float progress = Mathf.SmoothStep(0, 1, _switchProgress);
            // Both categories use the same switch position directly below the open list.
            var hammer = (RectTransform)OpenConstructionButton.transform;
            var weapon = (RectTransform)_weaponButton.transform;
            float size = _presentation.ButtonSize;
            hammer.anchoredPosition = new Vector2(-16, ButtonBottom + (1 - progress) * ButtonStride);
            hammer.sizeDelta = weapon.sizeDelta = new Vector2(Mathf.Lerp(size, CombatChoiceSlider.CardWidth, progress), size);
        }

        public void CloseChoices()
        {
            if (ChoicesOpen)
            {
                _weapons.Hide();
                _palette.Hide();
                RefreshChoiceButtons();
            }
            _hasConstructionPoint = false;
            _constructionMarker.gameObject.SetActive(false);
        }

        private void BuildAtSelectedPoint(ClientConstructionOfferModel Offer)
        {
            CloseChoices();
            float2 Position = new float2(_constructionPoint.x, _constructionPoint.z);
            if (Offer.Kind == StructureKind.Wall)
            {
                _selectedKind = Offer.Kind;
                RefreshBuildingSelection();
                _buildStart = Position;
                _buildEnd = Position;
                _placingWall = true;
                return;
            }
            CancelConstruction();
            _presenter.SubmitConstruction(Offer.DefinitionId, Position.x, Position.y, Position.x, Position.y);
        }

        private void UpdateWallEnd()
        {
            if (!TryOffer(out ClientConstructionOfferModel Offer))
            {
                return;
            }
            float2 Hero = new float2(_model.HeroPosition.x, _model.HeroPosition.z);
            float2 Offset = Hero - _buildStart;
            float Reach = math.min(math.max(0, math.length(Offset) - Offer.HalfExtentMeters - 1.5f),
                math.max(0, (Offer.MaximumWallCells - 1) * Offer.HalfExtentMeters * 2 - 0.001f));
            _buildEnd = _buildStart + math.normalizesafe(Offset) * Reach;
        }

        private void CancelConstruction()
        {
            CancelBuildGesture();
            CloseChoices();
            _placingWall = false;
            _wallOperation = 0;
            _selectedKind = 0;
            RefreshBuildingSelection();
        }

        private void ApplyControlLayout()
        {
            _combatPointer.CancelInput();
            _mapSurface.GetComponent<ClientPointerSurface>().CancelInput();
            CancelConstruction();
            _pointers.Clear();
            SetTouchMovement(Vector2.zero, false);
            _cameraZoom = 1;
            _mapArea.gameObject.SetActive(true);
            _mapSurface.OutputCamera.enabled = _split.gameObject.activeInHierarchy;
            _buildStatus.rectTransform.anchoredPosition = new Vector2(0, 320);
            RectTransform pause = (RectTransform)_battleArea.Find("Menu");
            SiegeUiTheme.Place(pause, Vector2.up, Vector2.up, new Vector2(20, -96), new Vector2(96, -20));
        }
    }
}
#endif
