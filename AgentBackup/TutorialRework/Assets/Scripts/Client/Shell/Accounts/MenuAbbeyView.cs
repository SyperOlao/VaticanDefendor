#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VaticanDefendor.Client.Accounts
{
    [RequireComponent(typeof(RawImage))]
    internal sealed class MenuAbbeyView : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private const int MaxHeight = 1600;
        private RawImage _image;
        private GameObject _instance;
        private AbbeyDusk _abbey;
        private RenderTexture _target;
        private int? _pointer;

        private void OnEnable()
        {
            if (_instance == null)
            {
                _image = GetComponent<RawImage>();
                GameObject prefab = Resources.Load<GameObject>("SiegeUI/MenuAbbey");
                _instance = Instantiate(prefab, Vector3.zero, Quaternion.identity, _image.canvas.transform.parent);
                _abbey = _instance.GetComponentInChildren<AbbeyDusk>();
            }
            _instance.SetActive(true);
            Resize();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (_abbey != null && isActiveAndEnabled)
            {
                Resize();
            }
        }

        private void Resize()
        {
            Rect rect = _image.GetPixelAdjustedRect();
            if (rect.height <= 0 || rect.width <= 0)
            {
                return;
            }
            float scale = Mathf.Min(_image.canvas.scaleFactor, MaxHeight / Mathf.Max(rect.height, rect.width));
            int width = Mathf.Max(1, Mathf.RoundToInt(rect.width * scale));
            int height = Mathf.Max(1, Mathf.RoundToInt(rect.height * scale));
            if (_target != null && width == _target.width && height == _target.height)
            {
                return;
            }

            ReleaseTarget();
            _target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            _target.filterMode = FilterMode.Bilinear;
            _abbey.ViewCamera.targetTexture = _target;
            _image.texture = _target;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_pointer.HasValue || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            _pointer = eventData.pointerId;
            RectTransform rect = _image.rectTransform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera, out Vector2 point);
            _abbey.Stir(Rect.PointToNormalized(rect.rect, point));
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_pointer == eventData.pointerId)
            {
                _abbey.Pan((eventData.position - eventData.pressPosition) / (_image.rectTransform.rect.width * _image.canvas.scaleFactor));
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_pointer == eventData.pointerId)
            {
                _pointer = null;
                _abbey.Pan(Vector2.zero);
            }
        }

        private void OnDisable()
        {
            _pointer = null;
            if (_abbey != null)
            {
                _abbey.Pan(Vector2.zero);
                _instance.SetActive(false);
            }
            ReleaseTarget();
        }

        private void ReleaseTarget()
        {
            if (_target == null)
            {
                return;
            }
            if (_abbey != null)
            {
                _abbey.ViewCamera.targetTexture = null;
            }
            if (_image != null)
            {
                _image.texture = null;
            }
            RenderTexture.ReleaseTemporary(_target);
            _target = null;
        }

        private void OnDestroy()
        {
            if (_instance != null)
            {
                Destroy(_instance);
            }
        }
    }
}
#endif
