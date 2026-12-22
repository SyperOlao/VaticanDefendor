#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Construction;

namespace VaticanDefendor.Client.Accounts
{
    public static class CombatHudRelief
    {
        public static readonly Color32 Brass = new(239, 185, 111, 255);
        public static readonly Color32 Ivory = new(255, 242, 216, 255);

        public static RectTransform Plate(Transform parent, string name)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(AccountReliefGraphic));
            obj.transform.SetParent(parent, false);
            var face = obj.GetComponent<AccountReliefGraphic>();
            face.ConfigurePlate();
            face.raycastTarget = false;
            return face.rectTransform;
        }

        public static RectTransform MapFrame(Transform parent)
        {
            var obj = new GameObject("Map frame", typeof(RectTransform), typeof(CanvasRenderer), typeof(FieldPlateGraphic));
            obj.transform.SetParent(parent, false);
            var frame = obj.GetComponent<FieldPlateGraphic>();
            frame.raycastTarget = false;
            return frame.rectTransform;
        }

        public static void AddPauseIcon(Transform parent)
        {
            var obj = new GameObject("Pause", typeof(RectTransform), typeof(CanvasRenderer), typeof(AccountReliefGraphic));
            obj.transform.SetParent(parent, false);
            var icon = obj.GetComponent<AccountReliefGraphic>();
            icon.ConfigureIcon(AccountHubIcon.Symbol.Pause);
            icon.raycastTarget = false;
            CombatUIFactory.Stretch(icon.rectTransform, Vector2.one * 6, Vector2.one * -6);
        }

        public static RectTransform AddPanelFace(RectTransform panel)
        {
            var plate = Plate(panel, "Bevel");
            plate.SetAsFirstSibling();
            CombatUIFactory.Stretch(plate, Vector2.zero, Vector2.zero);
            return plate;
        }

        public static void StyleButton(Button button, bool primary = false)
        {
            button.image.enabled = false;
            var surface = AddPanelFace((RectTransform)button.transform).GetComponent<AccountReliefGraphic>();
            surface.raycastTarget = true;
            surface.ConfigurePlate(active: primary);
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = ColorBlock.defaultColorBlock;
            colors.highlightedColor = new Color32(255, 249, 235, 255);
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color32(186, 174, 151, 255);
            colors.disabledColor = new Color32(138, 138, 138, 200);
            colors.fadeDuration = 0.12f;
            button.colors = colors;
        }

        public static void SetSelected(Button button, bool selected)
        {
            ((AccountReliefGraphic)button.targetGraphic).ConfigurePlate(active: selected);
        }

        public static Texture2D Texture(string name) => Resources.Load<Texture2D>("SiegeUI/FieldIcons/" + name);

        public static RectTransform Icon(Transform parent, string name)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            obj.transform.SetParent(parent, false);
            var icon = obj.GetComponent<RawImage>();
            icon.texture = Texture(name);
            icon.raycastTarget = false;
            return icon.rectTransform;
        }

        public static RectTransform BuildingIcon(Transform parent, StructureKind kind)
        {
            return Icon(parent, kind switch
            {
                StructureKind.Wall => "stone-wall",
                StructureKind.Tower => "stone-tower",
                StructureKind.Sawmill => "axe-in-log",
                StructureKind.Quarry => "stone-crafting",
                StructureKind.IronMine => "gold-mine",
                StructureKind.Forge => "anvil",
                StructureKind.HealingShrine => "healing",
                StructureKind.Artillery => "trebuchet",
                _ => "church"
            });
        }
    }
}
#endif
