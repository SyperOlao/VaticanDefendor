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
        private bool _placingWall;
        private uint _wallOperation;
        private Vector3 _constructionPoint;
        private RectTransform _constructionMarker;
        private UnityEngine.UI.Button _closeConstructionButton;

        public float MapSwipeDistance => _presentation.MapSwipeDistance * _joystick.canvas.scaleFactor;

        public bool CanStartMapSwipe(Vector2 ScreenPoint)
        {
            if (!UsesTacticalMap || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _joystick.rectTransform, ScreenPoint, null, out Vector2 Point))
            {
                return false;
            }
            Vector2 Center = _joystick.DefaultCenter;
            float Radius = _presentation.RunRadius;
            return Point.x >= Center.x - Radius && Point.y >= Center.y - Radius &&
                (Point - Center).sqrMagnitude > Radius * Radius;
        }

        public void SetMapExpanded(bool bExpanded)
        {
            float Fraction = ClientMapSettings.Presets[0];
            if (bExpanded)
            {
                Fraction = ClientMapSettings.Presets[ClientMapSettings.Presets.Count - 1];
            }
            MapRatioRequested?.Invoke(Fraction);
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
                    CloseConstructionMenu();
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
            OpenConstructionMenu();
        }

        private void OpenConstructionMenu()
        {
            CancelBuildGesture();
            _buildStatus.text = string.Empty;
            _palette.gameObject.SetActive(true);
            LayoutBuildingPalette();
        }

        public void CloseConstructionMenu()
        {
            _palette.gameObject.SetActive(false);
            _constructionMarker.gameObject.SetActive(false);
        }

        private void BuildAtSelectedPoint(ClientConstructionOfferModel Offer)
        {
            if (!_palette.gameObject.activeSelf || !_combatPointer.enabled ||
                (_model.Tutorial.Active && (byte)Offer.Kind != _model.Tutorial.PaletteKind))
            {
                return;
            }
            CloseConstructionMenu();
            float2 Position = new float2(_constructionPoint.x, _constructionPoint.z);
            if (Offer.Kind == StructureKind.Wall)
            {
                _selectedKind = Offer.Kind;
                _buildStart = Position;
                _buildEnd = Position;
                _placingWall = true;
                return;
            }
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
            CloseConstructionMenu();
            _placingWall = false;
            _wallOperation = 0;
            _selectedKind = 0;
            RefreshBuildingSelection();
        }

        private void ApplyControlLayout()
        {
            _combatPointer.CancelInput();
            _weaponDock.CancelInput();
            _mapSurface.GetComponent<ClientPointerSurface>().CancelInput();
            _divider.GetComponent<ClientPointerSurface>().CancelInput();
            CancelConstruction();
            _pointers.Clear();
            SetTouchMovement(Vector2.zero, false);
            _cameraZoom = 1;
            _mapArea.gameObject.SetActive(UsesTacticalMap);
            _mapSurface.OutputCamera.enabled = UsesTacticalMap && _split.gameObject.activeInHierarchy;
            _divider.gameObject.SetActive(UsesTacticalMap);
            RectTransform Parent = _battleArea;
            float StockHeight = StockBarBottom;
            if (UsesTacticalMap)
            {
                Parent = _mapArea;
                StockHeight = 0;
            }
            _palette.SetParent(Parent, false);
            _stockBar.SetParent(Parent, false);
            _buildStatus.transform.SetParent(Parent, false);

            if (UsesTacticalMap)
            {
                CombatUIFactory.Stretch(_palette, new Vector2(4, 16), new Vector2(-4, -StockBarBottom));
                _buildStatus.rectTransform.anchoredPosition = new Vector2(0, 25);
            }
            else
            {
                float Height = _presentation.BuildingPaletteHeight * 2 + _presentation.BuildingCardSpacing + 12;
                SiegeUiTheme.Place(_palette, Vector2.zero, Vector2.right, new Vector2(6, 250), new Vector2(-6, 250 + Height));
                _buildStatus.rectTransform.anchoredPosition = new Vector2(0, 252 + Height);
            }
            _buildStatus.rectTransform.localScale = Vector3.one;
            _combatHud.SetStockHeight(StockHeight);
            _tutorialPanel.anchoredPosition = new Vector2(0, -330 - StockHeight);
            RectTransform PauseButton = (RectTransform)_battleArea.Find("Menu");
            SiegeUiTheme.Place(PauseButton, Vector2.one, Vector2.one,
                new Vector2(-80, -89 - StockHeight), new Vector2(-16, -25 - StockHeight));
            _stockBar.SetAsLastSibling();
            _palette.SetAsLastSibling();
            _buildStatus.transform.SetAsLastSibling();
        }
    }
}
#endif
