#if !UNITY_SERVER || UNITY_EDITOR
using TMPro;
using UnityEngine;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.Construction;

namespace VaticanDefendor.Client.Shell
{
    public sealed class ClientStructureDock : MonoBehaviour
    {
        private RectTransform StructureIcon;
        private StructureKind CurrentKind;
        private TMP_Text StructureName;
        private TMP_Text ActionCaption;
        private ResourceCostView ActionCost;
        private RectTransform Progress;
        private RectTransform ProgressFill;
        private UnityEngine.UI.Button StructureButton;
        public void Initialize(TMP_FontAsset font, UnityEngine.Events.UnityAction select)
        {
            var bounds = (RectTransform)transform;
            bounds.anchorMin = bounds.anchorMax = bounds.pivot = new Vector2(0.5f, 0);
            bounds.anchoredPosition = new Vector2(0, 104);
            bounds.sizeDelta = new Vector2(236, 62);
            bounds.localScale = Vector3.one * 1.4f;
            StructureButton = CombatUIFactory.Button(transform, "StructureDock", "", Vector2.zero,
                Vector2.zero, bounds.sizeDelta, font);
            StructureButton.onClick.AddListener(select);
            CombatHudRelief.StyleButton(StructureButton);
            StructureName = CombatUIFactory.Text(StructureButton.transform, "Structure", "", Vector2.zero, new Vector2(55, 33),
                new Vector2(140, 18), 11, font);
            StructureName.color = SiegeUiTheme.Brass;
            StructureName.fontStyle = FontStyles.Bold;
            StructureName.enableAutoSizing = true;
            StructureName.fontSizeMax = 11;
            StructureName.fontSizeMin = 9;
            StructureName.textWrappingMode = TextWrappingModes.NoWrap;
            ActionCaption = CombatUIFactory.Text(StructureButton.transform, "Action", "", Vector2.zero, new Vector2(55, 9),
                new Vector2(112, 23), 16, font);
            ActionCaption.fontStyle = FontStyles.Bold;
            ActionCaption.color = SiegeUiTheme.Ink;
            ActionCaption.enableAutoSizing = true;
            ActionCaption.fontSizeMax = 16;
            ActionCaption.fontSizeMin = 12;
            ActionCaption.textWrappingMode = TextWrappingModes.NoWrap;

            var Colors = StructureButton.colors;
            Colors.pressedColor = SiegeUiTheme.Brass;
            Colors.disabledColor = new Color32(218, 210, 199, 255);
            StructureButton.colors = Colors;
            ActionCost = ResourceCostView.Create(StructureButton.transform, font, new Vector2(68, -6), new Vector2(62, 24));
            Progress = SiegeUiTheme.Plate(StructureButton.transform, "Progress", SiegeUiTheme.Scrim).rectTransform;
            SiegeUiTheme.Place(Progress, Vector2.zero, Vector2.right, new Vector2(55, 6), new Vector2(-27, 9));
            ProgressFill = SiegeUiTheme.Plate(Progress, "Fill", SiegeUiTheme.Brass).rectTransform;
            CombatUIFactory.Stretch(ProgressFill, Vector2.zero, Vector2.zero);
            gameObject.SetActive(false);
        }

        public void RenderStructure(StructureKind Kind, string Title, string Caption, bool bEnabled,
            ResourceAmounts Price, ResourceAmounts Stock, float UpgradeProgress)
        {
            if (CurrentKind != Kind)
            {
                CurrentKind = Kind;
                if (StructureIcon != null)
                {
                    Destroy(StructureIcon.gameObject);
                }
                StructureIcon = CombatHudRelief.BuildingIcon(StructureButton.transform, Kind);
                SiegeUiTheme.Place(StructureIcon, Vector2.zero, Vector2.zero, new Vector2(9, 10), new Vector2(49, 50));
            }
            StructureButton.interactable = bEnabled;
            StructureName.text = Title;
            ActionCaption.text = Caption;
            ActionCost.gameObject.SetActive(!Price.IsEmpty);
            if (!Price.IsEmpty)
            {
                ActionCost.SetAmounts(Price);
                ActionCost.SetAvailableResources(Stock);
            }
            Progress.gameObject.SetActive(UpgradeProgress >= 0);
            ProgressFill.anchorMax = new Vector2(Mathf.Clamp01(UpgradeProgress), 1);
        }
    }
}
#endif
