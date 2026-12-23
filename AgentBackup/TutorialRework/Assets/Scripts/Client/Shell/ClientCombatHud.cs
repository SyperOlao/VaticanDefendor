#if !UNITY_SERVER || UNITY_EDITOR
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.Waves;

namespace VaticanDefendor.Client.Shell
{
    public sealed class ClientCombatHud : MonoBehaviour
    {
        private TMP_Text _wave;
        private TMP_Text _countdown;
        private Image _church;
        private RectTransform _shield;
        private RawImage _battle;
        private Material _injury;

        public float Bottom => ((RectTransform)transform).anchoredPosition.y - ((RectTransform)transform).rect.height;

        public void Layout(RectTransform stock)
        {
            var area = (RectTransform)transform;
            area.sizeDelta = new Vector2(stock.rect.width, 72);
            area.anchoredPosition = stock.anchoredPosition - Vector2.up * (stock.rect.height + 2);
            LayoutWave();
        }

        private void LayoutWave()
        {
            bool waiting = _countdown.gameObject.activeSelf;
            bool stacked = waiting && ((RectTransform)transform).rect.width < 230;
            SiegeUiTheme.Place(_wave.rectTransform, Vector2.zero, Vector2.right,
                new Vector2(64, stacked ? 38 : 21), new Vector2(waiting && !stacked ? -80 : -4, stacked ? 60 : 57));
            _countdown.alignment = stacked ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
            SiegeUiTheme.Place(_countdown.rectTransform, stacked ? Vector2.zero : Vector2.right, Vector2.right,
                stacked ? new Vector2(64, 18) : new Vector2(-76, 21), new Vector2(-4, stacked ? 38 : 57));
        }

        public void Initialize(RawImage battle, TMP_FontAsset font)
        {
            _battle = battle;
            var area = (RectTransform)transform;
            area.anchorMin = area.anchorMax = area.pivot = Vector2.one;
            var church = CombatHudRelief.Icon(area, "church");
            SiegeUiTheme.Place(church, Vector2.zero, Vector2.zero, new Vector2(0, 4), new Vector2(58, 62));
            var shadow = church.gameObject.AddComponent<Shadow>();
            shadow.effectDistance = new Vector2(1, -2);
            shadow.effectColor = Color.black;
            _wave = Readout(area, "Wave", 26, font);
            _countdown = Readout(area, "Countdown", 21, font);
            _church = Track(area, "Church integrity", 8, 8);
            _shield = CombatHudRelief.Icon(area, "templar-shield");
            SiegeUiTheme.Place(_shield, Vector2.zero, Vector2.zero, new Vector2(28, 2), new Vector2(62, 36));
        }

        public void Render(ClientShellViewModel model)
        {
            var game = model.Gameplay;
            bool waiting = !model.Tutorial.Active && (game.WavePhase == 0 || game.WavePhase == 3);
            int wave = Mathf.Max(1, game.WaveNumber + (game.WavePhase == 3 ? 1 : 0));
            if (_countdown.gameObject.activeSelf != waiting)
            {
                _countdown.gameObject.SetActive(waiting);
                LayoutWave();
            }
            _shield.gameObject.SetActive(game.Action.Shield > 0);
            if (model.Tutorial.Active)
            {
                _wave.text = "Обучение";
            }
            else if (game.WavePhase == WaveState.Completed)
            {
                _wave.text = "Волны пройдены";
            }
            else if (game.WavePhase == WaveState.SpawningFinalAssault || game.WavePhase == WaveState.ClearingFinalAssault)
            {
                _wave.SetText("Штурм {0}", wave);
            }
            else
            {
                _wave.SetText("Волна {0}", wave);
            }
            if (waiting)
            {
                int seconds = Mathf.CeilToInt(game.WaveCountdown);
                _countdown.SetText("{0:00}:{1:00}", (float)(seconds / 60), (float)(seconds % 60));
            }

            var run = model.Run;
            float integrity = run.ChurchMaximumHealth > 0 ? Mathf.Clamp01(run.ChurchHealth / run.ChurchMaximumHealth) : 0;
            _church.fillAmount = integrity;
            _church.color = integrity < 0.3f ? new Color32(255, 82, 56, 255) : new Color32(212, 76, 67, 255);
            RenderInjury(model);
        }

        private void RenderInjury(ClientShellViewModel model)
        {
            float maximum = model.Combat.HeroMaximumHealth;
            float hp = maximum > 0 ? Mathf.Clamp01(model.Combat.HeroHealth / maximum) : 1;
            float severity = model.HasHero ? Mathf.InverseLerp(0.40f, 0.05f, hp) : 0;
            float hit = ClientCombatDisplaySettings.DamageFlash ? Mathf.Clamp01(model.Gameplay.FlashRemaining / 0.18f) : 0;
            if (severity == 0 && hit == 0)
            {
                if (_injury != null && _battle.material == _injury)
                {
                    _battle.material = null;
                }
                return;
            }
            if (_injury == null)
            {
                _injury = new Material(Resources.Load<Shader>("SiegeUI/WoundedView"));
            }
            _injury.SetFloat("_Severity", severity);
            _injury.SetFloat("_Hit", hit);
            _battle.material = _injury;
        }

        private void OnDestroy()
        {
            Destroy(_injury);
        }

        private static Image Track(RectTransform area, string name, float y, float height)
        {
            var track = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            track.transform.SetParent(area, false);
            track.raycastTarget = false;
            track.color = new Color32(36, 20, 22, 234);
            SiegeUiTheme.Place(track.rectTransform, Vector2.zero, Vector2.right,
                new Vector2(62, y - 2), new Vector2(-2, y + height + 2));
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            fill.transform.SetParent(track.transform, false);
            fill.raycastTarget = false;
            fill.sprite = CombatUIFactory.RoundSprite;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            CombatUIFactory.Stretch(fill.rectTransform, Vector2.one * 2, Vector2.one * -2);
            return fill;
        }

        private static TMP_Text Readout(Transform parent, string name, int size, TMP_FontAsset font)
        {
            TMP_Text text = CombatUIFactory.Text(parent, name, "", Vector2.zero, Vector2.zero, Vector2.zero, size, font);
            text.color = CombatHudRelief.Ivory;
            text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.outlineWidth = 0.22f;
            text.outlineColor = Color.black;
            text.enableAutoSizing = true;
            text.fontSizeMin = 16;
            text.fontSizeMax = size;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            return text;
        }
    }
}
#endif
