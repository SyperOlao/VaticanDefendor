#if !UNITY_SERVER || UNITY_EDITOR
using TMPro;
using UnityEngine;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.RunRules;
using VaticanDefendor.Waves;
using Emblem = VaticanDefendor.Client.Accounts.CombatHudRelief.Emblem;
using Tone = VaticanDefendor.Client.Accounts.CombatMeterGraphic.Tone;

namespace VaticanDefendor.Client.Shell
{
    public sealed class ClientCombatHud : MonoBehaviour
    {
        private const float WaveAnnouncementSeconds = 3f;
        private readonly CombatMeterGraphic[] _meters = new CombatMeterGraphic[3];
        private CombatMeterGraphic _shieldMeter;
        private CombatMeterGraphic _comboTimer;
        private CombatMeterGraphic _churchMeter;
        private TMP_Text _wave;
        private CombatMeterGraphic _waveMeter;
        private RectTransform _waveAnnouncement;
        private TMP_Text _waveAnnouncementCaption;
        private string _waveAnnouncementRun;
        private int _announcedWave;
        private float _waveAnnouncementEndsAt;
        private float _stockHeight;

        public void SetStockHeight(float Height)
        {
            Vector2 Offset = Vector2.down * (Height - _stockHeight);
            ((RectTransform)transform).anchoredPosition += Offset;
            _waveAnnouncement.anchoredPosition += Offset;
            _stockHeight = Height;
        }

        public void Initialize(Transform battleArea, TMP_FontAsset font)
        {
            var Area = (RectTransform)transform;
            Place(Area, Vector2.up, Vector2.up, 16, -208, 228, -24);
            _meters[0] = AddMeter(Area, "Health", Emblem.Health, 0);
            _shieldMeter = CombatMeterGraphic.Create(Area, "Shield");
            Place(_shieldMeter.rectTransform, Vector2.up, Vector2.one, 40, -32, 0, -27);
            _meters[1] = AddMeter(Area, "Stamina", Emblem.Stamina, 34);
            _meters[2] = AddMeter(Area, "Special", Emblem.Special, 68);
            _comboTimer = CombatMeterGraphic.Create(Area, "ComboTimer");
            Place(_comboTimer.rectTransform, Vector2.up, Vector2.one, 40, -100, 0, -95);
            _churchMeter = AddMeter(Area, "ChurchStatus", Emblem.Church, 113);
            Place(CombatHudRelief.Icon(Area, Emblem.Wave), Vector2.up, Vector2.up, 0, -182, 36, -146);
            _wave = Readout(Area, "Wave", 23, font);
            _wave.color = SiegeUiTheme.Ink;
            _wave.outlineWidth = 0.18f;
            _wave.outlineColor = SiegeUiTheme.Background;
            Place(_wave.rectTransform, Vector2.up, Vector2.one, 40, -182, 0, -146);
            _waveMeter = CombatMeterGraphic.Create(Area, "First wave progress");
            Place(_waveMeter.rectTransform, Vector2.up, Vector2.one, 40, -187, 0, -182);
            _waveMeter.gameObject.SetActive(false);

            _waveAnnouncement = CombatHudRelief.Plate(battleArea, "WaveAnnouncement");
            Place(_waveAnnouncement, Vector2.up, Vector2.one, 242, -98, -94, -39);
            _waveAnnouncementCaption = Readout(_waveAnnouncement, "Caption", 26, font);
            _waveAnnouncementCaption.alignment = TextAlignmentOptions.Center;
            _waveAnnouncementCaption.color = SiegeUiTheme.Brass;
            Place(_waveAnnouncementCaption.rectTransform, Vector2.zero, Vector2.one, 12, 4, -12, -4);
            _waveAnnouncement.gameObject.SetActive(false);
        }

        private static CombatMeterGraphic AddMeter(RectTransform Area, string Name, Emblem Icon, float Top)
        {
            Place(CombatHudRelief.Icon(Area, Icon), Vector2.up, Vector2.up, 0, -Top - 34, 36, -Top + 2);
            CombatMeterGraphic Meter = CombatMeterGraphic.Create(Area, Name);
            Place(Meter.rectTransform, Vector2.up, Vector2.one, 40, -Top - 25, 0, -Top - 7);
            return Meter;
        }

        public void Render(ClientShellViewModel model)
        {
            ClientGameplaySnapshot gameplay = model.Gameplay;
            float health = Fraction(model.Combat.HeroHealth, model.Combat.HeroMaximumHealth);
            float stamina = Fraction(gameplay.Stamina, gameplay.MaximumStamina);
            float combo = Fraction(gameplay.Action.Combo, gameplay.Action.ComboRequired);

            bool specialReady = combo >= 1 && gameplay.Action.SpecialRemaining <= 0;
            _meters[0].SetLevel(health, HealthTone(health));
            _shieldMeter.SetLevel(Fraction(gameplay.Action.Shield, model.Combat.HeroMaximumHealth), Tone.Shield);
            _meters[1].SetLevel(stamina, stamina < 0.25f ? Tone.Gold : Tone.Stamina);
            _meters[2].SetLevel(combo, specialReady ? Tone.Ready : Tone.Gold);
            float timer = gameplay.ComboIdleSeconds > 0 ? 1 - Fraction(gameplay.Action.ComboIdle, gameplay.ComboIdleSeconds) : 0;
            _comboTimer.SetLevel(combo > 0 ? timer : 0, Tone.Timer);

            float churchHealth = Fraction(model.Run.ChurchHealth, model.Run.ChurchMaximumHealth);
            _churchMeter.SetLevel(churchHealth, HealthTone(churchHealth));
            if (model.Tutorial.Active)
            {
                _wave.text = "Обучение";
            }
            else if (gameplay.WavePhase == 0 || gameplay.WavePhase == 3)
            {
                int Seconds = Mathf.CeilToInt(gameplay.WaveCountdown);
                _wave.SetText("{0:00}:{1:00}", (float)(Seconds / 60), Seconds % 60);
            }
            else if (gameplay.WavePhase == WaveState.Completed)
            {
                _wave.text = "Волны пройдены";
            }
            else
            {
                _wave.SetText("Волна {0}", gameplay.WaveNumber);
            }
            bool showWaveProgress = !model.Tutorial.Active && gameplay.WavePhase == 0 && gameplay.WaveNumber > 0 &&
                gameplay.InitialWaveDelaySeconds > 0;
            if (_waveMeter.gameObject.activeSelf != showWaveProgress)
            {
                _waveMeter.gameObject.SetActive(showWaveProgress);
            }
            if (showWaveProgress)
            {
                _waveMeter.SetLevel(1 - Fraction(gameplay.WaveCountdown, gameplay.InitialWaveDelaySeconds), Tone.Gold);
            }
            RenderWaveAnnouncement(model);
        }

        private void RenderWaveAnnouncement(ClientShellViewModel Model)
        {
            if (_waveAnnouncementRun != Model.RunId)
            {
                _waveAnnouncementRun = Model.RunId;
                _announcedWave = 0;
                _waveAnnouncementEndsAt = 0;
            }
            ClientGameplaySnapshot Gameplay = Model.Gameplay;
            bool bFinalAssault = Gameplay.WavePhase == WaveState.SpawningFinalAssault ||
                Gameplay.WavePhase == WaveState.ClearingFinalAssault;
            bool bInCombat = Model.HasHero && Model.Screen == ClientShellScreen.Game &&
                Model.Run.Phase == RunPhase.Active && Model.Run.Paused == 0;
            if (bInCombat && Gameplay.WaveNumber > _announcedWave &&
                (Gameplay.WavePhase == 1 || Gameplay.WavePhase == 2 || bFinalAssault))
            {
                _announcedWave = Gameplay.WaveNumber;
                _waveAnnouncementEndsAt = Time.unscaledTime + WaveAnnouncementSeconds;
                _waveAnnouncementCaption.text = $"Волна {Gameplay.WaveNumber} началась";
                if (bFinalAssault)
                {
                    _waveAnnouncementCaption.text = "Финальный штурм начался";
                }
            }
            _waveAnnouncement.gameObject.SetActive(bInCombat && Time.unscaledTime < _waveAnnouncementEndsAt);
        }

        private static float Fraction(float value, float max) => max > 0 ? Mathf.Clamp01(value / max) : 0;

        private static Tone HealthTone(float fraction) => fraction < 0.3f ? Tone.LowHealth : Tone.Health;

        private static TMP_Text Readout(Transform parent, string name, int size, TMP_FontAsset font)
        {
            TMP_Text text = CombatUIFactory.Text(parent, name, "", Vector2.zero, Vector2.zero, Vector2.zero, size, font);
            text.color = SiegeUiTheme.Ink;
            text.fontStyle = FontStyles.Bold;
            text.enableAutoSizing = true;
            text.fontSizeMin = 15;
            text.fontSizeMax = size;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            return text;
        }

        private static void Place(RectTransform rect, Vector2 min, Vector2 max, float left, float bottom, float right, float top)
            => SiegeUiTheme.Place(rect, min, max, new Vector2(left, bottom), new Vector2(right, top));
    }
}
#endif
