#if !UNITY_SERVER || UNITY_EDITOR
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Bootstrap;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;

namespace VaticanDefendor.Client.Shell
{
    public sealed partial class ClientShellView
    {
        private static readonly Vector2 TopCenter = new Vector2(0.5f, 1);
        private RectTransform _stock;
        private ResourceAmounts _displayedStock;
        private readonly float[] _amountWidths = new float[3];
        private static readonly Vector2 PauseWindowSize = new Vector2(538, 509);
        private RectTransform _pauseWindow;
        private Action<float> _highlightMapPreset;
        private RectTransform _settingsWindow;

        private void UpdateResourceStock(ResourceAmounts stock)
        {
            if (_amountWidths[0] > 0 && stock.Wood == _displayedStock.Wood &&
                stock.Stone == _displayedStock.Stone && stock.Iron == _displayedStock.Iron)
            {
                return;
            }
            _displayedStock = stock;
            for (int i = 0; i < ResourceCounts.Length; i++)
            {
                TMP_Text amount = ResourceCounts[i];
                amount.text = stock.Get((ResourceKind)(i + 1)).ToString();
                _amountWidths[i] = Mathf.Ceil(amount.GetPreferredValues(amount.text).x) + 2;
            }
            if (_mapFraction > 0)
            {
                LayoutResourceStock();
            }
        }

        private void LayoutResourceStock()
        {
            const float iconSize = 38;
            const float inset = 2;
            const float minGap = 6;
            int count = ResourceCounts.Length;
            float width = MapExpanded ? Mathf.Min(320, _mapControls.rect.width - 144) : _mapArea.rect.width;
            float available = width - 2 * inset;
            float rowWidth = count * (iconSize + 2);
            foreach (float amountWidth in _amountWidths)
            {
                rowWidth += amountWidth;
            }
            // Keep each icon with its number and share the remaining space between the pairs.
            float scale = Mathf.Min(1, (available - (count - 1) * minGap) / rowWidth);
            bool stacked = width < 210 || scale < 0.78f;
            float gap = stacked ? 0 : (available - rowWidth * scale) / (count - 1);
            float size = stacked ? Mathf.Min(iconSize, available / count) : iconSize * scale;
            _stock.sizeDelta = new Vector2(width, stacked ? 66 : 44);
            _stock.anchorMin = _stock.anchorMax = _stock.pivot = MapExpanded ? Vector2.up : Vector2.one;
            _stock.anchoredPosition = MapExpanded ? new Vector2(20, -39) :
                _mapArea.anchoredPosition - Vector2.up * (_mapArea.rect.height + 4);
            float x = inset;
            for (int i = 0; i < count; i++)
            {
                RectTransform icon = _resourceIcons[i];
                float cell = stacked ? available / count : (iconSize + 2 + _amountWidths[i]) * scale;
                SiegeUiTheme.Place((RectTransform)icon.parent, Vector2.zero, Vector2.up,
                    new Vector2(x, 0), new Vector2(x + cell, 0));
                icon.anchorMin = icon.anchorMax = stacked ? TopCenter : new Vector2(0, 0.5f);
                icon.sizeDelta = Vector2.one * size;
                icon.anchoredPosition = stacked ? Vector2.down * (size * 0.5f) : Vector2.right * (size * 0.5f);
                TMP_Text amount = ResourceCounts[i];
                amount.alignment = TextAlignmentOptions.Midline;
                SiegeUiTheme.Place(amount.rectTransform, Vector2.zero, Vector2.one,
                    stacked ? Vector2.zero : new Vector2(size + 2 * scale, 0), stacked ? new Vector2(0, -size) : Vector2.zero);
                x += cell + gap;
            }
            if (!MapExpanded)
            {
                _combatHud.Layout(_stock);
                _tutorialPanel.anchoredPosition = new Vector2(0, _combatHud.Bottom - 122);
            }
        }

        private void StyleMenus()
        {
            _connectionScreen = ConnectionLoadingScreen.Create((RectTransform)transform);
            CreateConnectionRecovery();

            StylePauseMenu();

            _settings.GetComponent<Image>().color = SiegeUiTheme.Scrim;
            var window = (RectTransform)_settings.Find("SettingsWindow");
            _settingsWindow = window;
            window.Find("Title").gameObject.SetActive(false);
            Text heading = SiegeUiTheme.ReliefHeading(window, "Настройки", 65, TextAnchor.MiddleLeft);
            SiegeUiTheme.Place(heading.rectTransform, Vector2.up, Vector2.one, new Vector2(30, -102), new Vector2(-98, -20));
            Button close = window.Find("Close").GetComponent<Button>();
            StyleButtonLabel(close, SiegeUiTheme.Ink, 34, bold: true);
            SiegeUiTheme.Place((RectTransform)close.transform, Vector2.one, Vector2.one,
                new Vector2(-84, -84), new Vector2(-27, -27));
            Button done = window.Find("Done").GetComponent<Button>();
            StyleButtonLabel(done, SiegeUiTheme.Ink, 29, bold: true);
            SiegeUiTheme.Place((RectTransform)done.transform, Vector2.zero, Vector2.right,
                new Vector2(25, 20), new Vector2(-25, 87));
            OnlineAccountView.StyleSettingsDialog(window, close, done);
            var settingsScroll = window.Find("ScrollView").GetComponent<ScrollRect>();
            settingsScroll.movementType = ScrollRect.MovementType.Clamped;
            settingsScroll.scrollSensitivity = 45;
            SiegeUiTheme.Place((RectTransform)settingsScroll.transform, Vector2.zero, Vector2.one,
                new Vector2(25, 105), new Vector2(-25, -106));

            _battleSurface.transform.SetAsFirstSibling();
            Button pauseButton = _battleArea.Find("Menu").GetComponent<Button>();
            pauseButton.transform.SetAsLastSibling();
            StyleCombatButton(pauseButton).text = string.Empty;
            CombatHudRelief.AddPauseIcon(pauseButton.transform);
        }

        private void CreateConnectionRecovery()
        {
            _connectionRecovery = SiegeUiTheme.Plate(_split.parent, "Connection recovery", SiegeUiTheme.Background).rectTransform;
            SiegeUiTheme.Place(_connectionRecovery, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            SiegeUiTheme.AddBackdrop(_connectionRecovery, resourcePath: "SiegeUI/AbbeyPassage");

            var panel = SiegeUiTheme.Plate(_connectionRecovery, "Connection panel", SiegeUiTheme.Panel).rectTransform;
            SiegeUiTheme.Place(panel, new Vector2(0.06f, 0.5f), new Vector2(0.94f, 0.5f),
                new Vector2(0, -167), new Vector2(0, 167));
            SiegeUiTheme.Rule(panel, SiegeUiTheme.Brass, 24);
            Text title = SiegeUiTheme.Heading(panel, "Связь с сервером", 61, TextAnchor.MiddleCenter);
            TopBand(title.rectTransform, 24, 17, 102);

            _connectionStatus = CombatUIFactory.Text(panel, "Connection status", "", TopCenter, Vector2.zero, Vector2.zero, 23, _font);
            _connectionStatus.color = SiegeUiTheme.Muted;
            _connectionStatus.alignment = TextAlignmentOptions.Center;
            _connectionStatus.enableAutoSizing = true;
            _connectionStatus.fontSizeMin = 16;
            _connectionStatus.fontSizeMax = 23;
            TopBand(_connectionStatus.rectTransform, 24, 107, 154);

            _connectButton = MakeButton(panel, "Retry connection", "Повторить подключение", TopCenter,
                Vector2.zero, Vector2.zero, () => StartRequested?.Invoke(), primary: true);
            TopBand((RectTransform)_connectButton.transform, 24, 170, 241);
            string backLabel = FindAnyObjectByType<OnlineStartup>() != null ? "В главное меню" : "Выход";
            Button back = MakeButton(panel, "Leave connection", backLabel, TopCenter,
                Vector2.zero, Vector2.zero, ReturnToMainMenu);
            TopBand((RectTransform)back.transform, 24, 252, 312);
            _connectionRecovery.gameObject.SetActive(false);
        }

        private void ReturnToMainMenu()
        {
            var startup = FindAnyObjectByType<OnlineStartup>();
            if (startup == null)
            {
                ExitRequested?.Invoke();
                return;
            }

            LeaveRequested?.Invoke();
            startup.ReturnToLobby(showLocalMenu: true);
        }

        private void StylePauseMenu()
        {
            _pause.GetComponent<Image>().color = SiegeUiTheme.WithAlpha(SiegeUiTheme.Scrim, 0.76f);
            _pauseWindow = (RectTransform)_pause.Find("Paused");
            _pauseWindow.sizeDelta = PauseWindowSize;
            PauseMenuRelief.AddPanel(_pauseWindow);
            _pauseWindow.Find("PauseCaption").gameObject.SetActive(false);
            Text title = SiegeUiTheme.ReliefHeading(_pauseWindow, "Пауза", 79, TextAnchor.MiddleCenter);
            TopBand(title.rectTransform, 34, 69, 154);

            Button resume = _pauseWindow.Find("Resume").GetComponent<Button>();
            Button settings = _pauseWindow.Find("Settings").GetComponent<Button>();
            Button mainMenu = _pauseWindow.Find("MainMenu").GetComponent<Button>();
            Button shop = MakeButton(_pauseWindow, "WeaponShop", "Магазин оружия", TopCenter, Vector2.zero,
                Vector2.zero, OpenWeaponShop);
            shop.transform.SetSiblingIndex(mainMenu.transform.GetSiblingIndex());
            _pauseShopButton = shop;
            _pauseMainMenuButton = mainMenu;
            StylePauseButton(resume, PauseMenuRelief.Command.Resume, 179, 251);
            StylePauseButton(settings, PauseMenuRelief.Command.Settings, 263, 326);
            StylePauseButton(shop, PauseMenuRelief.Command.Shop, 337, 400);
            StylePauseButton(mainMenu, PauseMenuRelief.Command.MainMenu, 411, 474);
        }

        private static void StylePauseButton(Button button, PauseMenuRelief.Command command, float top, float bottom)
        {
            bool primary = command == PauseMenuRelief.Command.Resume;
            PauseMenuRelief.AddButtonFace(button, command);
            TMP_Text label = StyleButtonLabel(button, SiegeUiTheme.Ink, primary ? 30 : 26, bold: primary);
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            CombatUIFactory.Stretch(label.rectTransform, new Vector2(67, 7), new Vector2(-67, -2));
            TopBand((RectTransform)button.transform, 33, top, bottom);
        }

        private void FitPauseWindow(Rect available)
        {
            const float margin = 32;
            float scale = Mathf.Clamp01(Mathf.Min((available.width - margin) / PauseWindowSize.x,
                (available.height - margin) / PauseWindowSize.y));
            _pauseWindow.localScale = new Vector3(scale, scale, 1);
        }

        private void BindSettingsControls()
        {
            RectTransform content = _settingsWindow.Find("ScrollView").GetComponent<ScrollRect>().content;
            content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, OnlineAccountView.SettingsControlsHeight);
            _highlightMapPreset = OnlineAccountView.AddSettingsControls(content, ClientMapSettings.InitialFraction,
                inRun: true, applyMapFraction: ratio => MapRatioRequested?.Invoke(ratio));
        }

        private void FitSettingsWindow(Rect available)
        {
            _settingsWindow.sizeDelta = new Vector2(
                Mathf.Clamp(available.width - 32, 0, 640),
                Mathf.Clamp(available.height - 44, 0, OnlineAccountView.SettingsControlsHeight + 211));
        }

        private void UpdateMapSizeStyle()
        {
            _highlightMapPreset(_mapFraction);
        }

        private static void StyleButton(Button button, bool primary = false, int fontSize = 23)
        {
            SiegeUiTheme.TintSelectable(button, primary ? SiegeUiTheme.Brass : SiegeUiTheme.Surface,
                primary ? SiegeUiTheme.MutedBrass : null);
            StyleButtonLabel(button, primary ? SiegeUiTheme.Background : SiegeUiTheme.Ink, fontSize, bold: primary);
        }

        private static TMP_Text StyleCombatButton(Button button, bool primary = false)
        {
            CombatHudRelief.StyleButton(button, primary);
            return StyleButtonLabel(button, CombatHudRelief.Ivory, 22, bold: true);
        }

        private static TMP_Text StyleButtonLabel(Button button, Color tint, int fontSize, bool bold)
        {
            TMP_Text label = button.transform.Find("Label").GetComponent<TMP_Text>();
            label.color = tint;
            label.fontSize = fontSize;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = 15;
            label.fontSizeMax = fontSize;
            CombatUIFactory.Stretch(label.rectTransform, new Vector2(4, 2), new Vector2(-4, -2));
            return label;
        }

        private static void TopBand(RectTransform rect, float inset, float top, float bottom)
        {
            SiegeUiTheme.Place(rect, Vector2.up, Vector2.one, new Vector2(inset, -bottom), new Vector2(-inset, -top));
        }

        private static void OpenWeaponShop()
        {
            FindAnyObjectByType<OnlineStartup>().OpenWeaponShop();
        }
    }
}
#endif
