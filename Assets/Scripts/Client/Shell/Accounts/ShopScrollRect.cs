#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Accounts
{
    internal sealed class ShopScrollRect : ScrollRect
    {
        [SerializeField, Min(0.01f)] private float _wheelSmoothTime = 0.095f;
        private float? _wheelTarget;
        private float _wheelVelocity;
        private bool _dragging;

        private float Range => Mathf.Max(0, content.rect.height - viewport.rect.height);
        internal bool Moving => _dragging || _wheelTarget.HasValue || Mathf.Abs(velocity.y) > 1;

        public override void OnScroll(PointerEventData data)
        {
            if (!IsActive() || _dragging)
            {
                return;
            }

            Vector2 delta = data.scrollDelta;
            float step = Mathf.Abs(delta.x) > Mathf.Abs(delta.y) ? delta.x : -delta.y;
            StopMovement();
            if (step * _wheelVelocity < 0)
            {
                CancelWheel();
            }
            _wheelTarget = Mathf.Clamp((_wheelTarget ?? content.anchoredPosition.y) + step * scrollSensitivity, 0, Range);
        }

        public override void OnBeginDrag(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left && IsActive())
            {
                CancelWheel();
                _dragging = true;
            }
            base.OnBeginDrag(data);
        }

        public override void OnEndDrag(PointerEventData data)
        {
            if (data.button == PointerEventData.InputButton.Left)
            {
                _dragging = false;
            }
            base.OnEndDrag(data);
        }

        protected override void SetNormalizedPosition(float value, int axis)
        {
            CancelWheel();
            base.SetNormalizedPosition(value, axis);
        }

        protected override void OnDisable()
        {
            CancelWheel();
            _dragging = false;
            base.OnDisable();
        }

        private void CancelWheel()
        {
            _wheelTarget = null;
            _wheelVelocity = 0;
        }

        protected override void LateUpdate()
        {
            if (_wheelTarget.HasValue && content != null && Time.unscaledDeltaTime > 0)
            {
                float target = Mathf.Min(_wheelTarget.Value, Range);
                float y = Mathf.SmoothDamp(content.anchoredPosition.y, target, ref _wheelVelocity,
                    _wheelSmoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
                if (Mathf.Abs(target - y) < 0.25f)
                {
                    y = target;
                    CancelWheel();
                }
                SetContentAnchoredPosition(new Vector2(0, y));
            }
            base.LateUpdate();
        }
    }
}
#endif
