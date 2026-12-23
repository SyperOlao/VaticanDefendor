#if !UNITY_SERVER || UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VaticanDefendor.Content;

namespace VaticanDefendor.Client.Shell
{
    public sealed class CombatChoiceSlider : ScrollRect
    {
        public const int CardWidth = 168;
        private readonly List<CanvasGroup> _cards = new();
        private GridLayoutGroup _grid;
        private CanvasGroup _group;
        private float _stride;
        private int _maxRows;
        private int _lastRow;
        private int _lastStep;
        private float _nextTickTime;
        private float _target;
        private float _speed;
        private float _visibility;
        private float _bottom;
        private bool _settling;

        public bool IsOpen { get; private set; }

        public static CombatChoiceSlider Create(RectTransform area, ClientPresentationDefinition presentation)
        {
            area.gameObject.SetActive(false);
            area.anchorMin = area.anchorMax = area.pivot = Vector2.right;
            area.gameObject.AddComponent<Image>().color = Color.clear;
            area.gameObject.AddComponent<RectMask2D>().softness = new Vector2Int(0, 30);
            var slider = area.gameObject.AddComponent<CombatChoiceSlider>();
            slider.Initialize(area, presentation);
            return slider;
        }

        private void Initialize(RectTransform area, ClientPresentationDefinition presentation)
        {
            viewport = area;
            _group = gameObject.AddComponent<CanvasGroup>();
            horizontal = false;
            movementType = MovementType.Clamped;
            _maxRows = presentation.BuildingCardsVisible;
            _stride = presentation.BuildingPaletteHeight + presentation.BuildingCardSpacing;
            scrollSensitivity = _stride;
            onValueChanged.AddListener(OnPositionChanged);
            content = (RectTransform)new GameObject("Cards", typeof(RectTransform), typeof(GridLayoutGroup)).transform;
            content.SetParent(area, false);
            content.anchorMin = Vector2.up;
            content.anchorMax = Vector2.one;
            content.pivot = Vector2.up;
            _grid = content.GetComponent<GridLayoutGroup>();
            _grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            _grid.constraintCount = 1;
            _grid.cellSize = new Vector2(CardWidth, presentation.BuildingPaletteHeight);
            _grid.spacing = Vector2.one * presentation.BuildingCardSpacing;
            _grid.padding = new RectOffset(0, 0, 6, 6);
        }

        public void Show(float bottom, float availableHeight)
        {
            _cards.Clear();
            foreach (Transform card in content)
            {
                if (!card.gameObject.activeSelf)
                {
                    continue;
                }
                if (!card.TryGetComponent(out CanvasGroup group))
                {
                    group = card.gameObject.AddComponent<CanvasGroup>();
                    ((RectTransform)card).pivot = new Vector2(0.5f, 0.5f);
                }
                _cards.Add(group);
            }
            if (_cards.Count == 0)
            {
                Hide();
                return;
            }

            // Stop only on complete rows. Keep a short loadout scrollable, too.
            float extra = _grid.padding.vertical - _grid.spacing.y;
            int capacity = Mathf.Max(1, Mathf.FloorToInt((availableHeight - extra) / _stride));
            int desired = _cards.Count == 3 ? 2 : Mathf.Min(3, _cards.Count);
            int rows = Mathf.Min(desired, Mathf.Min(capacity, _maxRows));
            _lastRow = _cards.Count - rows;
            _bottom = bottom;
            viewport.sizeDelta = new Vector2(CardWidth, rows * _stride + extra);
            content.sizeDelta = new Vector2(0, _cards.Count * _stride + extra);
            _lastStep = IsOpen ? Mathf.Clamp(_lastStep, 0, _lastRow) : 0;
            _nextTickTime = 0;
            _settling = false;
            StopMovement();
            content.anchoredPosition = Vector2.up * (_lastStep * _stride);
            IsOpen = true;
            _group.blocksRaycasts = true;
            gameObject.SetActive(true);
            ApplyTransition();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            UpdateCards();
        }

        public void Hide()
        {
            IsOpen = false;
            _settling = false;
            _group.blocksRaycasts = false;
            StopMovement();
            if (!gameObject.activeInHierarchy)
            {
                gameObject.SetActive(false);
                _visibility = 0;
            }
        }

        public override void OnBeginDrag(PointerEventData data)
        {
            _settling = false;
            base.OnBeginDrag(data);
        }

        public override void OnEndDrag(PointerEventData data)
        {
            base.OnEndDrag(data);
            // Project the release velocity a short distance, then brake into the nearest row.
            float travel = Mathf.Clamp(velocity.y * 0.12f, -2 * _stride, 2 * _stride);
            Settle(content.anchoredPosition.y + travel);
        }

        public override void OnScroll(PointerEventData data)
        {
            if (data.scrollDelta.y != 0)
            {
                Settle((_settling ? _target : content.anchoredPosition.y) - Mathf.Sign(data.scrollDelta.y) * _stride);
            }
        }

        private void Settle(float projected)
        {
            _target = Mathf.Clamp(Mathf.RoundToInt(projected / _stride), 0, _lastRow) * _stride;
            _speed = Mathf.Clamp(velocity.y, -8 * _stride, 8 * _stride);
            StopMovement();
            _settling = true;
        }

        protected override void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            if (_visibility != (IsOpen ? 1 : 0))
            {
                _visibility = Mathf.MoveTowards(_visibility, IsOpen ? 1 : 0, dt / (IsOpen ? 0.19f : 0.12f));
                ApplyTransition();
            }
            if (!IsOpen && _visibility <= 0)
            {
                gameObject.SetActive(false);
                return;
            }
            if (_settling)
            {
                float y = Mathf.SmoothDamp(content.anchoredPosition.y, _target, ref _speed, 0.09f, Mathf.Infinity, dt);
                _settling = Mathf.Abs(y - _target) > 0.2f;
                content.anchoredPosition = Vector2.up * (_settling ? Mathf.Clamp(y, 0, _lastRow * _stride) : _target);
            }
            base.LateUpdate();
        }

        private void ApplyTransition()
        {
            float t = Mathf.SmoothStep(0, 1, _visibility);
            _group.alpha = t;
            viewport.anchoredPosition = new Vector2(-16, _bottom - 18 * (1 - t));
            viewport.localScale = Vector3.one * Mathf.Lerp(0.94f, 1, t);
        }

        private void UpdateCards()
        {
            float y = content.anchoredPosition.y;
            for (int i = 0; i < _cards.Count; i++)
            {
                float center = _grid.padding.top + _grid.cellSize.y * 0.5f + i * _stride - y;
                float distance = Mathf.Min(center, viewport.rect.height - center);
                float visible = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-0.25f * _stride, 0.5f * _stride, distance));
                _cards[i].alpha = visible;
                _cards[i].blocksRaycasts = visible > 0.45f;
                _cards[i].transform.localScale = Vector3.one * Mathf.Lerp(0.84f, 1, visible);
            }
        }

        private void OnPositionChanged(Vector2 position)
        {
            UpdateCards();
            int step = Mathf.RoundToInt((1 - Mathf.Clamp01(position.y)) * _lastRow);
            if (!IsOpen || step == _lastStep)
            {
                return;
            }
            _lastStep = step;
            if (Time.unscaledTime >= _nextTickTime)
            {
                _nextTickTime = Time.unscaledTime + 0.06f;
                PlaySelectionTick();
            }
        }

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "VaticanSelectionTick")]
        private static extern void PlaySelectionTick();
#else
        private static void PlaySelectionTick()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            UnityEngine.Android.AndroidApplication.InvokeOnUIThread(() =>
            {
                const int clockTick = 4; // HapticFeedbackConstants.CLOCK_TICK
                using var window = UnityEngine.Android.AndroidApplication.currentActivity.Call<AndroidJavaObject>("getWindow");
                using var view = window.Call<AndroidJavaObject>("getDecorView");
                view.Call<bool>("performHapticFeedback", clockTick);
            });
#endif
        }
#endif

    }
}
#endif
