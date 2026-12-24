#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

namespace VaticanDefendor.Client.Shell
{
    public sealed class ClientPointerSurface : MonoBehaviour, IPointerDownHandler, IInitializePotentialDragHandler, IDragHandler, IPointerUpHandler, ICancelHandler
    {
        private PointerOwnership _ownership;
        private PointerRegion _region;
        private int _activePointer = int.MinValue;
        private Vector2 _origin;
        private Vector2 _offset;
        private bool _attackSelected;
        private bool _dashArmed;
        private const float ConstructionTapSeconds = 0.22f;
        private int _zoomPointer = int.MinValue;
        private bool _gestureSuppressed;
        private bool _primaryTouch;
        private Vector2 _primaryTouchPosition;
        private Vector2 _zoomTouchPosition;
        private bool _constructionTap;
        private bool _mapTap;
        private float _pressedAt;
        private float _radius;
        private ClientShellView _view;
        private readonly HashSet<int> _ownedPointers = new();

        public bool IsGestureActive => _activePointer != int.MinValue && !_gestureSuppressed;
        public Vector2 GestureOrigin => _origin;
        public Vector2 GestureOffset => _offset;

        public void Configure(PointerOwnership ownership, PointerRegion region, ClientShellView view, float radius)
        {
            _ownership = ownership;
            _region = region;
            _view = view;
            _radius = Mathf.Max(1f, radius);
        }

        public void OnInitializePotentialDrag(PointerEventData Event)
        {
            if (_region == PointerRegion.Combat || (_region == PointerRegion.Map && _view.MapExpanded))
            {
                Event.useDragThreshold = false;
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            bool dismissedMapChoices = _view.MapExpanded && _view.ChoicesOpen;
            if (_view.ChoicesOpen)
            {
                _view.CloseChoices();
                if (_region != PointerRegion.Map)
                {
                    return;
                }
            }
            bool bTouch = eventData is ExtendedPointerEventData Touch && Touch.device is Touchscreen;
            if (_gestureSuppressed)
            {
                return;
            }
            if (_activePointer != int.MinValue)
            {
                bool map = _region == PointerRegion.Map;
                if (map)
                {
                    _mapTap = false;
                    _view.CancelBuildGesture();
                }
                bool bCanZoom = _region == PointerRegion.Combat || (map && _view.MapExpanded);
                if (bCanZoom && _primaryTouch && bTouch && _ownership.TryAcquire(eventData.pointerId, _region))
                {
                    _zoomPointer = eventData.pointerId;
                    _zoomTouchPosition = eventData.position;
                    _gestureSuppressed = true;
                    _ownedPointers.Add(eventData.pointerId);
                    if (map)
                    {
                        _view.BeginMapPinch(_primaryTouchPosition, _zoomTouchPosition);
                    }
                    else
                    {
                        _offset = Vector2.zero;
                        _view.SetCharging(false);
                        _view.SetTouchMovement(Vector2.zero, false);
                        _view.CloseChoices();
                    }
                }
                return;
            }
            if (_ownership == null || !_ownership.TryAcquire(eventData.pointerId, _region))
            {
                return;
            }

            _activePointer = eventData.pointerId;
            _primaryTouch = bTouch;
            _primaryTouchPosition = eventData.position;
            _pressedAt = Time.unscaledTime;
            if (_region == PointerRegion.Combat)
            {
                _view.CloseStructureActions();
                _origin = eventData.position;
                _offset = Vector2.zero;
                _constructionTap = !_view.UsesTacticalMap;
                _attackSelected = false;
                _dashArmed = true;
                _view.SetCharging(true);
                _view.SetTouchMovement(Vector2.zero, false);
            }
            else if (_region == PointerRegion.Map)
            {
                // A touch that dismisses the palette may still become the first finger of a pinch.
                _mapTap = !dismissedMapChoices;
                if (!dismissedMapChoices && (!_view.MapExpanded || _view.MapBuilding))
                {
                    _view.BeginBuildGesture(eventData.pointerId, eventData.position);
                }
            }
            _ownedPointers.Add(eventData.pointerId);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_ownership.IsOwnedBy(eventData.pointerId, _region))
            {
                return;
            }
            if (_gestureSuppressed)
            {
                if (_activePointer != int.MinValue && _zoomPointer != int.MinValue)
                {
                    float PreviousDistance = Vector2.Distance(_primaryTouchPosition, _zoomTouchPosition);
                    if (eventData.pointerId == _activePointer)
                    {
                        _primaryTouchPosition = eventData.position;
                    }
                    else if (eventData.pointerId == _zoomPointer)
                    {
                        _zoomTouchPosition = eventData.position;
                    }
                    if (_region == PointerRegion.Map)
                    {
                        _view.UpdateMapPinch(_primaryTouchPosition, _zoomTouchPosition);
                        return;
                    }
                    float DistanceNow = Vector2.Distance(_primaryTouchPosition, _zoomTouchPosition);
                    if (PreviousDistance > 1 && DistanceNow > 1)
                    {
                        _view.AdjustCameraZoom(PreviousDistance / DistanceNow);
                    }
                }
                return;
            }
            if (_activePointer != eventData.pointerId)
            {
                return;
            }
            _primaryTouchPosition = eventData.position;
            if (_region == PointerRegion.Map)
            {
                _mapTap &= (eventData.position - eventData.pressPosition).magnitude < _radius * 0.3f;
                if (_view.MapExpanded && !_view.DrawingMapWall)
                {
                    if (!_mapTap)
                    {
                        _view.CancelBuildGesture();
                        _view.PanMap(eventData.delta);
                    }
                }
                else
                {
                    _view.UpdateBuildGesture(eventData.pointerId, eventData.position);
                }
                return;
            }
            _offset = eventData.position - _origin;
            float Distance = _offset.magnitude;
            float CenterRadius = _view.CenterRadius;
            if (_constructionTap && Distance > CenterRadius)
            {
                _constructionTap = false;
                _view.CloseChoices();
            }
            bool bReady = !_attackSelected && _view.IsSpecialCharged;
            bool bOuter = Distance >= _radius;
            if (bReady && bOuter)
            {
                _attackSelected = true;
                _view.ReleaseChargedAttack(_offset.normalized);
            }
            if (!bOuter)
            {
                _dashArmed = true;
            }
            _view.SetCharging(!_attackSelected && (Distance <= CenterRadius || bReady));
            Vector2 Movement = Vector2.zero;
            if (Distance > CenterRadius && (!bReady || _attackSelected))
            {
                Movement = _offset.normalized * Mathf.InverseLerp(CenterRadius, _radius, Distance);
            }
            _view.SetTouchMovement(Movement, bOuter);
            if (!_attackSelected && _dashArmed && bOuter)
            {
                _dashArmed = false;
                _view.ReleaseDash();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_ownership == null || !_ownership.IsOwnedBy(eventData.pointerId, _region))
            {
                return;
            }
            if (eventData is ExtendedPointerEventData Pointer && Pointer.touchId != 0 && Pointer.device is Touchscreen Screen)
            {
                foreach (var Touch in Screen.touches)
                {
                    if (Touch.touchId.ReadValue() == Pointer.touchId && Touch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Canceled)
                    {
                        ReleaseActive();
                        return;
                    }
                }
            }

            _ownership.Release(eventData.pointerId);
            _ownedPointers.Remove(eventData.pointerId);
            if (_gestureSuppressed)
            {
                if (_activePointer == eventData.pointerId)
                {
                    _activePointer = int.MinValue;
                }
                if (_zoomPointer == eventData.pointerId)
                {
                    _zoomPointer = int.MinValue;
                }
                _gestureSuppressed = _activePointer != int.MinValue || _zoomPointer != int.MinValue;
                return;
            }
            if (_region == PointerRegion.Map)
            {
                _activePointer = int.MinValue;
                Vector2 delta = eventData.position - eventData.pressPosition;
                bool stationary = _mapTap && delta.magnitude < _radius * 0.3f;
                if (_view.MapBuilding)
                {
                    // A drag pans the map unless the selected tool draws a wall.
                    if ((stationary || _view.DrawingMapWall) && eventData.pointerCurrentRaycast.gameObject == gameObject)
                    {
                        _view.EndBuildGesture(eventData.pointerId, eventData.position);
                    }
                    else
                    {
                        _view.CancelBuildGesture();
                    }
                }
                else
                {
                    if (!_view.MapExpanded)
                    {
                        _view.EndMapSwipe(delta);
                        _view.EndBuildGesture(eventData.pointerId, eventData.position);
                    }
                    if (stationary && Time.unscaledTime - _pressedAt <= 0.35f)
                    {
                        _view.ToggleMap();
                    }
                }
                return;
            }
            if (_activePointer == eventData.pointerId)
            {
                _view.SetCharging(false);
                Vector2 Offset = eventData.position - _origin;
                bool bPlaceConstruction = _constructionTap && Time.unscaledTime - _pressedAt <= ConstructionTapSeconds &&
                    Offset.magnitude <= _view.CenterRadius;
                if (bPlaceConstruction)
                {
                    _view.SelectConstructionPoint(eventData.position);
                }
                else if (!_attackSelected && _view.IsSpecialCharged)
                {
                    if (Offset.magnitude <= _view.CenterRadius)
                    {
                        _view.ReleaseChargedDefense();
                    }
                    else if (Offset.magnitude >= _radius)
                    {
                        _view.ReleaseChargedAttack(Offset.normalized);
                    }
                }
                _activePointer = int.MinValue;
                _offset = Vector2.zero;
                _view.SetTouchMovement(Vector2.zero, false);
            }
        }

        public void OnCancel(BaseEventData eventData)
        {
            ReleaseActive();
        }

        public void CancelInput()
        {
            ReleaseActive();
        }

        private void OnDisable()
        {
            ReleaseActive();
        }

        private void ReleaseActive()
        {
            if (_ownership != null)
            {
                foreach (int pointerId in _ownedPointers) _ownership.Release(pointerId);
            }
            _ownedPointers.Clear();
            if (_region == PointerRegion.Map && _view != null)
            {
                _view.CancelBuildGesture();
            }
            _zoomPointer = int.MinValue;
            _gestureSuppressed = false;
            if (_activePointer != int.MinValue)
            {
                _activePointer = int.MinValue;
                _offset = Vector2.zero;
                if (_region == PointerRegion.Combat && _view != null)
                {
                    _view.SetCharging(false);
                    _view.SetTouchMovement(Vector2.zero, false);
                }
            }
        }
    }
}
#endif
