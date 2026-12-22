#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Content;

namespace VaticanDefendor.Client.Shell
{
    public sealed class ClientJoystickGraphic : MaskableGraphic
    {
        private const int ArcSegments = 64;
        private ClientPointerSurface _surface;
        private ClientShellView _view;
        private ClientPresentationDefinition _presentation;
        private bool _lesson;
        private Vector2 _lessonOffset;

        public Vector2 DefaultCenter => new Vector2(rectTransform.rect.xMax - _presentation.RunRadius - 46,
            rectTransform.rect.yMin + _presentation.RunRadius + 122);

        public void Configure(ClientPointerSurface surface, ClientShellView view, ClientPresentationDefinition presentation)
        {
            _surface = surface;
            _view = view;
            _presentation = presentation;
            raycastTarget = true;
            SetVerticesDirty();
        }

        // The movement lesson draws the same stick, with a scripted offset and no pointer capture.
        public void BeginLesson(ClientPresentationDefinition presentation)
        {
            _presentation = presentation;
            _lesson = true;
            raycastTarget = false;
            SetVerticesDirty();
        }

        public void SetLessonOffset(Vector2 offset)
        {
            _lessonOffset = offset;
            SetVerticesDirty();
        }

        private void LateUpdate()
        {
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_lesson)
            {
                DrawStick(mesh, rectTransform.rect.center, _lessonOffset, 0, 0, false, 1f);
                return;
            }
            if (_surface == null || _view == null)
            {
                return;
            }

            Vector2 center = DefaultCenter;
            Vector2 offset = Vector2.zero;
            bool active = _surface.IsGestureActive;
            if (active)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, _surface.GestureOrigin, null, out center);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    rectTransform, _surface.GestureOrigin + _surface.GestureOffset, null, out Vector2 pointer);
                offset = pointer - center;
            }

            ClientGameplaySnapshot gameplay = _view.Gameplay;
            float combo = gameplay.Action.ComboRequired > 0
                ? Mathf.Clamp01(gameplay.Action.Combo / gameplay.Action.ComboRequired) : 0;
            float charge = gameplay.ChargeSeconds > 0
                ? Mathf.Clamp01(gameplay.Action.ChargeProgress / gameplay.ChargeSeconds) : 0;
            bool ready = combo >= 1 && gameplay.Action.SpecialRemaining <= 0;
            DrawStick(mesh, center, offset, combo, charge, ready, active ? 1f : 0.84f);
        }

        private void DrawStick(VertexHelper mesh, Vector2 center, Vector2 offset, float combo, float charge, bool ready, float opacity)
        {
            float movementRadius = _presentation.JoystickRadius;
            float outerRadius = _presentation.RunRadius;
            float centerRadius = _presentation.CenterRadius;
            bool pushedOut = offset.sqrMagnitude >= movementRadius * movementRadius;
            float fatigue = 0;
            if (!_lesson && _view.Gameplay.MaximumStamina > 0)
            {
                fatigue = Mathf.InverseLerp(0.45f, 0.08f, _view.Gameplay.Stamina / _view.Gameplay.MaximumStamina);
            }
            float effort = fatigue * (0.5f + 0.5f * Mathf.Sin(Time.time * 8));
            float radius = outerRadius - 3 * effort;
            const int brass = 0xe9b571;
            const int ivory = 0xffe6af;
            DrawDisc(mesh, center + Vector2.down * 3, radius + 3, ArcSegments, 0x25171a, 0x100d12, opacity * 0.8f);
            DrawDisc(mesh, center, radius, ArcSegments, 0x4d3533, 0x271c25, opacity * 0.84f);
            DrawRing(mesh, center, radius - 5, radius, ArcSegments, 1, 0xe2b479, 0x81472c, opacity);
            DrawRing(mesh, center, radius - 9, radius - 7, ArcSegments, 1, 0x9c6545, 0xd49b61, opacity * 0.78f);
            for (int index = 0; index < 8; index++)
            {
                Vector2 normal = Direction(index * Mathf.PI * 0.25f);
                Vector2 side = new Vector2(-normal.y, normal.x);
                float length = index % 2 == 0 ? 9 : 4;
                Vector2 tip = center + normal * (radius - 11);
                AddTriangle(mesh, tip + side * 4, tip - side * 4, tip - normal * length, Tint(ivory, opacity * 0.8f));
            }

            Vector2 knob = center + Vector2.ClampMagnitude(offset, (movementRadius + outerRadius) * 0.5f);
            if (offset.sqrMagnitude > 1)
            {
                Vector2 direction = offset.normalized;
                Vector2 side = new Vector2(-direction.y, direction.x);
                AddTriangle(mesh, center - side * 8, center + side * 8, knob, Tint(brass, opacity * 0.7f));
                Vector2 tip = center + direction * (radius + 12);
                AddTriangle(mesh, tip, tip - direction * 14 + side * 10, tip - direction * 14 - side * 10,
                    Tint(pushedOut ? brass : ivory, opacity));
            }
            float grip = centerRadius + 6 - effort * 3;
            int rim = fatigue > 0.5f ? 0xf3784e : ready || pushedOut ? ivory : brass;
            DrawDisc(mesh, knob + Vector2.down * 3, grip + 3, ArcSegments, 0x2c181c, 0x110e12, opacity);
            DrawDisc(mesh, knob, grip, ArcSegments, 0xab4941, 0x451e29, opacity);
            DrawRing(mesh, knob, grip - 4, grip, ArcSegments, 1, rim, 0x915237, opacity);
            DrawDisc(mesh, knob + Vector2.up * 2, grip * 0.61f, ArcSegments, 0xdf8056, 0x762d30, opacity);
            if (combo > 0)
            {
                float timer = _lesson || _view.Gameplay.ComboIdleSeconds <= 0 ? 1 :
                    Mathf.Clamp01(1 - _view.Gameplay.Action.ComboIdle / _view.Gameplay.ComboIdleSeconds);
                DrawRing(mesh, center, radius + 3, radius + 7, ArcSegments, combo, brass, brass, opacity * (0.45f + timer * 0.55f));
            }
            if (charge > 0)
            {
                DrawRing(mesh, center, radius - 7, radius - 2, ArcSegments, charge, ivory, brass, opacity);
            }
        }

        private static void DrawDisc(VertexHelper mesh, Vector2 center, float radius, int sides, int upper, int lower, float opacity)
        {
            if (radius <= 0)
            {
                return;
            }

            Color light = Tint(upper, opacity);
            Color shade = Tint(lower, opacity);
            int first = mesh.currentVertCount;
            mesh.AddVert(center, Color.Lerp(shade, light, 0.5f), Vector2.zero);
            for (int side = 0; side <= sides; side++)
            {
                Vector2 direction = Direction(2 * Mathf.PI * side / sides);
                Color tint = Color.Lerp(shade, light, (direction.y + 1) * 0.5f);
                mesh.AddVert(center + direction * radius, tint, Vector2.zero);
                if (side > 0)
                {
                    mesh.AddTriangle(first, first + side, first + side + 1);
                }
            }
        }

        private static void DrawRing(VertexHelper mesh, Vector2 center, float inner, float outer, int sides,
            float fraction, int upper, int lower, float opacity)
        {
            if (fraction <= 0 || inner <= 0)
            {
                return;
            }

            Color light = Tint(upper, opacity);
            Color shade = Tint(lower, opacity);
            int first = mesh.currentVertCount;
            int segments = Mathf.CeilToInt(sides * fraction);
            for (int index = 0; index <= segments; index++)
            {
                float turn = Mathf.Min(index / (float)sides, fraction);
                Vector2 direction = Direction(2 * Mathf.PI * turn);
                Color tint = Color.Lerp(shade, light, (direction.y + 1) * 0.5f);
                mesh.AddVert(center + direction * inner, tint, Vector2.zero);
                mesh.AddVert(center + direction * outer, tint, Vector2.zero);
                if (index > 0)
                {
                    int previous = first + (index - 1) * 2;
                    mesh.AddTriangle(previous, previous + 1, previous + 3);
                    mesh.AddTriangle(previous, previous + 3, previous + 2);
                }
            }
        }

        private static void AddTriangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color tint)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
        }

        private static Vector2 Direction(float angle) => new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));

        private static Color32 Tint(int rgb, float opacity) =>
            new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, (byte)Mathf.RoundToInt(opacity * 255));
    }
}
#endif
