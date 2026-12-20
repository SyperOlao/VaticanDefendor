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
        private float _pressedAt;
        private float _radius;
        private ClientShellView _view;
        private readonly HashSet<int> _ownedPointers = new();

        private bool bMapSwipe;
        private bool bMapSwipeCommitted;

        public bool IsGestureActive => _activePointer != int.MinValue && !_gestureSuppressed && !bMapSwipe;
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
            if (_region == PointerRegion.Combat || _region == PointerRegion.Wheel)
            {
                Event.useDragThreshold = false;
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if ((_region == PointerRegion.Combat || _region == PointerRegion.Wheel) &&
                eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            bool bTouch = eventData is ExtendedPointerEventData Touch && Touch.device is Touchscreen;
            if (_region == PointerRegion.Combat)
            {
                if (!_view.CanStartCombatGesture || _gestureSuppressed)
                {
                    return;
                }
                if (_activePointer != int.MinValue)
                {
                    if (!_view.UsesTacticalMap && _primaryTouch && bTouch && _ownership.TryAcquire(eventData.pointerId, _region))
                    {
                        _zoomPointer = eventData.pointerId;
                        _zoomTouchPosition = eventData.position;
                        _gestureSuppressed = true;
                        _ownedPointers.Add(eventData.pointerId);
                        _offset = Vector2.zero;
                        _view.SetCharging(false);
                        _view.SetTouchMovement(Vector2.zero, false);
                        _view.CloseConstructionMenu();
                    }
                    return;
                }
            }
            else if (_region == PointerRegion.Wheel && _activePointer != int.MinValue)
            {
                return;
            }
            if (_ownership == null || !_ownership.TryAcquire(eventData.pointerId, _region))
            {
                return;
            }

            if (_region == PointerRegion.Combat)
            {
                _view.CloseStructureActions();
                _activePointer = eventData.pointerId;
                _origin = eventData.position;
                _primaryTouch = bTouch;
                _primaryTouchPosition = eventData.position;
                _offset = Vector2.zero;
                _constructionTap = !_view.UsesTacticalMap;
                bMapSwipe = _view.CanStartMapSwipe(eventData.position);
                bMapSwipeCommitted = false;
                _pressedAt = Time.unscaledTime;
                _attackSelected = false;
                _dashArmed = true;
                _view.SetCharging(!bMapSwipe);
                _view.SetTouchMovement(Vector2.zero, false);
            }
            else if (_region == PointerRegion.Map)
            {
                _view.BeginBuildGesture(eventData.pointerId, eventData.position);
            }
            else if (_region == PointerRegion.Wheel)
            {
                if (!_view.BeginWeaponSelection(eventData.position))
                {
                    _ownership.Release(eventData.pointerId);
                    return;
                }
                _activePointer = eventData.pointerId;
            }
            _ownedPointers.Add(eventData.pointerId);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_region == PointerRegion.Divider && _ownership.IsOwnedBy(eventData.pointerId, _region))
            {
                _view.DragDivider(eventData.position);
                return;
            }
            if (_region == PointerRegion.Map && _ownership.IsOwnedBy(eventData.pointerId, _region))
            {
                _view.UpdateBuildGesture(eventData.pointerId, eventData.position);
                return;
            }
            if (_region == PointerRegion.Wheel && _activePointer == eventData.pointerId)
            {
                _view.UpdateWeaponSelection(eventData.position);
                return;
            }
            if (_region != PointerRegion.Combat ||
                !_ownership.IsOwnedBy(eventData.pointerId, PointerRegion.Combat))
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
            if (bMapSwipe)
            {
                Vector2 Offset = eventData.position - _origin;
                if (!bMapSwipeCommitted && Mathf.Abs(Offset.y) >= _view.MapSwipeDistance &&
                    Mathf.Abs(Offset.y) > Mathf.Abs(Offset.x))
                {
                    bMapSwipeCommitted = true;
                    _view.SwipeMap(Offset.y < 0);
                }
                return;
            }
            _primaryTouchPosition = eventData.position;
            _offset = eventData.position - _origin;
            float Distance = _offset.magnitude;
            float CenterRadius = _view.CenterRadius;
            if (_constructionTap && Distance > CenterRadius)
            {
                _constructionTap = false;
                _view.CloseConstructionMenu();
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

            if (_region == PointerRegion.Map)
            {
                _view.EndBuildGesture(eventData.pointerId, eventData.position);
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
            if (_region == PointerRegion.Wheel && _activePointer == eventData.pointerId)
            {
                _activePointer = int.MinValue;
                _view.EndWeaponSelection(eventData.position);
                return;
            }
            if (_activePointer == eventData.pointerId)
            {
                if (bMapSwipe)
                {
                    bMapSwipe = false;
                    bMapSwipeCommitted = false;
                    _activePointer = int.MinValue;
                    return;
                }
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
            bMapSwipe = false;
            bMapSwipeCommitted = false;
            _gestureSuppressed = false;
            if (_activePointer != int.MinValue)
            {
                _activePointer = int.MinValue;
                _offset = Vector2.zero;
                if (_view != null && _region == PointerRegion.Wheel)
                {
                    _view.CancelWeaponSelection();
                }
                else if (_view != null)
                {
                    _view.SetCharging(false);
                    _view.SetTouchMovement(Vector2.zero, false);
                }
            }
        }
    }
}
#endif
