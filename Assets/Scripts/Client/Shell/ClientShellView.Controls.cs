#if !UNITY_SERVER || UNITY_EDITOR
using Unity.Mathematics;
using UnityEngine;
using VaticanDefendor.Client.Accounts;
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
            _buildStatus.text = string.Empty;
            _paletteRoot.SetActive(true);
            LayoutBuildingPalette();
        }

        public void CloseConstructionMenu()
        {
            if (!UsesTacticalMap)
            {
                _paletteRoot.SetActive(false);
            }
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
            _paletteRoot.transform.SetParent(_battleArea, false);
            _stockBar.SetParent(_battleArea, false);
            _buildStatus.transform.SetParent(_battleArea, false);
            float PaletteBottom = 250;
            float StockHeight = StockBarBottom;
            if (UsesTacticalMap)
            {
                _paletteRoot.transform.SetParent(_mapArea, false);
                _stockBar.SetParent(_mapArea, false);
                _buildStatus.transform.SetParent(_mapArea, false);
                PaletteBottom = BuildingPaletteBottom;
                StockHeight = 0;
            }
            RectTransform PaletteBounds = (RectTransform)_paletteRoot.transform;
            PaletteBounds.offsetMin = new Vector2(10, PaletteBottom);
            PaletteBounds.offsetMax = new Vector2(-10, PaletteBottom + _presentation.BuildingPaletteHeight);
            _buildStatus.rectTransform.anchoredPosition = new Vector2(0, PaletteBottom + _presentation.BuildingPaletteHeight + 2);
            _buildStatus.rectTransform.localScale = Vector3.one;
            _paletteRoot.SetActive(UsesTacticalMap);
            _closeConstructionButton.gameObject.SetActive(!UsesTacticalMap);
            _combatHud.SetStockHeight(StockHeight);
            _stockBar.SetAsLastSibling();
            _paletteRoot.transform.SetAsLastSibling();
            _buildStatus.transform.SetAsLastSibling();
        }
    }
}
#endif
