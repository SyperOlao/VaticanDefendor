#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Backend;
using VaticanDefendor.Client.Presentation;
using HubIcon = VaticanDefendor.Client.Accounts.AccountHubIcon.Symbol;

namespace VaticanDefendor.Client.Accounts
{
    public sealed partial class OnlineAccountView
    {
        // The order also determines which side a page enters from.
        private enum HubPage { None, Shop, Rating, Home, Prestige, Profile, Settings }
        private enum HubScreen { Main, Detail, ProfileEditor }

        private sealed class HubAccount
        {
            public AccountProfile Profile;
            public long? Prestige;
            public PlayerEnergy Energy;
            public PlayerProgression Progression;
            public AvatarOption Avatar;
            public bool HasWeapons;
        }

        private const float DockHeight = 142;
        private const float HubContentBottom = DockHeight + 40;
        private const float HubStatusHeight = 78;
        private static readonly (HubPage Page, HubIcon Icon, string Name)[] HubTabs =
        {
            (HubPage.Shop, HubIcon.Shop, "Магазин"),
            (HubPage.Rating, HubIcon.Rating, "Рейтинг"),
            (HubPage.Home, HubIcon.Home, "Главная"),
            (HubPage.Prestige, HubIcon.Prestige, "Престиж"),
            (HubPage.Profile, HubIcon.Profile, "Профиль")
        };

        private HubAccount _hubAccount;
        private Action _localStart;
        private Action _tutorialStart;
        private HubPage _hubPage;
        private HubScreen _hubScreen;
        private RectTransform _hubViewport;
        private RectTransform _hubContent;
        private RectTransform _outgoingPage;
        private CanvasGroup _incomingGroup;
        private HubPage _queuedPage;
        private float _slideDirection;
        private float _slideProgress;
        private float _initialBackdropAlpha;
        private const float SlideDuration = 0.28f;
        private Text _hubEnergyBalance;
        private Text _hubEnergyTimer;
        private Text _profileEnergyBalance;
        private Text _profileEnergyCost;
        private Button _hubStartButton;
        private double _energyRegenAt;
        private double _nextEnergyRefreshAt;
        private long _displayedEnergySeconds;
        private bool _energyRefreshPending;
        private bool bTutorialHub;
        private RectTransform TutorialHubDock;

        public void ShowTutorialHub(bool bPractice)
        {
            if (!bTutorialHub)
            {
                EndConnectionLoading();
                ActivateAccountCanvas(backgroundCamera: true);
                BeginHub(HubPage.Home);
                bTutorialHub = true;
            }
            _group.interactable = false;
            _group.blocksRaycasts = false;
            if (_accountInput != null)
            {
                _accountInput.SetActive(false);
            }
            _canvas.GetComponent<Image>().color = Color.clear;
            if (!bPractice)
            {
                _canvas.GetComponent<Image>().color = ShopBackgroundColor;
            }
            _accountBackdrop.gameObject.SetActive(!bPractice);
            _accountBackdrop.alpha = 1;
            _backgroundCamera.enabled = !bPractice;
            TutorialHubDock.gameObject.SetActive(!bPractice);
        }

        public void HideTutorialHub()
        {
            if (!bTutorialHub)
            {
                return;
            }
            bTutorialHub = false;
            _group.blocksRaycasts = true;
            _canvas.GetComponent<Image>().color = ShopBackgroundColor;
            Hide();
        }

        private void Update()
        {
            if (_outgoingPage != null)
            {
                UpdateHubSlide(Mathf.Min(Time.unscaledDeltaTime, 0.05f));
            }
            if (bTutorialHub || _hubPage == HubPage.None || _hubAccount == null || !_canvas.enabled ||
                !_body.gameObject.activeInHierarchy || !_presenter.HasSession)
            {
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            UpdateEnergyTimer(now);
            if (!_operationInProgress && !_energyRefreshPending && now >= _nextEnergyRefreshAt && now >= _presenter.EnergyRetryAt(_hubAccount.Profile.accountId))
            {
                _ = RefreshHubEnergy(_hubAccount);
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused)
            {
                _nextShopRefresh = 0;
                _nextEnergyRefreshAt = 0;
            }
        }

        private async Task RefreshHubEnergy(HubAccount account)
        {
            _energyRefreshPending = true;
            try
            {
                var (energy, receivedAt) = await _presenter.ReadEnergy(account.Profile.accountId);
                if (this != null && _hubAccount == account)
                {
                    SetHubEnergy(energy, receivedAt);
                }
            }
            catch (Exception error) when (error is HttpRequestException or BackendApiException or
                InvalidDataException or ArgumentException or OperationCanceledException)
            {
                if (this != null && _hubAccount == account)
                {
                    _nextEnergyRefreshAt = Time.realtimeSinceStartupAsDouble + OnlineAccountPresenter.EnergyRetrySeconds;
                }
            }
            finally
            {
                _energyRefreshPending = false;
            }
        }

        private void SetHubEnergy(PlayerEnergy energy, double receivedAt)
        {
            _hubAccount.Energy = energy;
            bool regenerating = energy != null && energy.currentEnergy < energy.maxEnergy && energy.nextRegenInMs > 0;
            _energyRegenAt = regenerating ? receivedAt + energy.nextRegenInMs / 1000.0 : 0;
            double retryAt = _presenter.EnergyRetryAt(_hubAccount.Profile.accountId);
            if (retryAt > receivedAt)
            {
                _nextEnergyRefreshAt = retryAt;
            }
            else if (energy == null || energy.currentEnergy < energy.maxEnergy && !regenerating)
            {
                _nextEnergyRefreshAt = receivedAt + OnlineAccountPresenter.EnergyRetrySeconds;
            }
            else
            {
                _nextEnergyRefreshAt = regenerating ? Math.Max(receivedAt + 1, _energyRegenAt) : double.PositiveInfinity;
            }
            RenderHubEnergy();
        }

        private void RenderHubEnergy()
        {
            PlayerEnergy energy = _hubAccount?.Energy;
            if (_hubEnergyBalance != null)
            {
                _hubEnergyBalance.text = energy == null ? "—" : $"{energy.currentEnergy}/{energy.maxEnergy}";
                _hubEnergyTimer.enabled = _energyRegenAt > 0 && energy != null;
                Place(_hubEnergyBalance.rectTransform, Vector2.zero, Vector2.one,
                    51, _hubEnergyTimer.enabled ? 23 : 6, -7, -5);
                _displayedEnergySeconds = -1;
                UpdateEnergyTimer(Time.realtimeSinceStartupAsDouble);
            }
            if (_profileEnergyBalance != null)
            {
                _profileEnergyBalance.text = energy == null ? "—" : $"{energy.currentEnergy} / {energy.maxEnergy}";
                _profileEnergyCost.text = energy == null ? "" : $"За забег: {energy.runCost}";
            }
            if (_hubStartButton != null)
            {
                _hubStartButton.interactable = _localStart != null || (_hubAccount?.HasWeapons == true && energy != null);
            }
        }

        private void UpdateEnergyTimer(double now)
        {
            if (_hubEnergyTimer == null || !_hubEnergyTimer.enabled)
            {
                return;
            }

            long seconds = (long)Math.Max(0, Math.Ceiling(_energyRegenAt - now));
            if (_displayedEnergySeconds != seconds)
            {
                _displayedEnergySeconds = seconds;
                _hubEnergyTimer.text = $"{seconds / 60:00}:{seconds % 60:00}";
            }
        }

        private int _localCampaignStage;

        public void ShowLocalLobby(Action startRun, int campaignStage = 1)
        {
            EndConnectionLoading();
            ActivateAccountCanvas(backgroundCamera: true);
            bShopOverlay = false;
            _hubAccount = null;
            _localStart = startRun;
            _localCampaignStage = campaignStage;
            ShowHubHome();
        }

        internal void UpdateHubPrestige(long amount)
        {
            if (_hubAccount != null)
            {
                _hubAccount.Prestige = amount;
            }
        }

        private void NavigateHub(HubPage page)
        {
            if (_outgoingPage != null)
            {
                _queuedPage = page;
                return;
            }
            if (_hubPage == page)
            {
                return;
            }
            switch (page)
            {
                case HubPage.Shop:
                    Run(_presenter.LoadShop, "");
                    break;
                case HubPage.Rating:
                    Run(_presenter.LoadRating, "");
                    break;
                case HubPage.Home:
                    ShowHubHome();
                    break;
                case HubPage.Prestige:
                    Run(_presenter.LoadPrestige, "");
                    break;
                case HubPage.Profile:
                    if (_hubAccount == null)
                    {
                        ShowHubProfile(null, null, null);
                    }
                    else
                    {
                        Run(_presenter.OpenProfile, "");
                    }
                    break;
                case HubPage.Settings:
                    ShowHubSettings();
                    break;
            }
        }

        private void PrepareHubSlide(HubPage page, HubScreen screen)
        {
            if (page == HubPage.None || !_body.gameObject.activeInHierarchy || !_canvas.enabled)
            {
                FinishHubSlide();
                return;
            }
            // A response can replace a loading view while its page is still moving.
            if (_hubContent == null || (_hubPage == page && _hubScreen == screen))
            {
                return;
            }

            FinishHubSlide();
            _outgoingPage = _hubContent;
            _controls.Remove(_outgoingPage.gameObject);
            _incomingGroup.interactable = false;
            _incomingGroup.blocksRaycasts = false;
            _slideDirection = page == _hubPage
                ? Mathf.Sign((int)screen - (int)_hubScreen)
                : Mathf.Sign((int)page - (int)_hubPage);
            _slideProgress = 0;
            _initialBackdropAlpha = _hubPage == HubPage.Home ? 1 : 0;
        }

        private void UpdateHubSlide(float deltaTime)
        {
            _slideProgress += deltaTime / SlideDuration;
            if (_slideProgress < 1)
            {
                PositionHubPages();
                return;
            }

            HubPage queued = _queuedPage;
            FinishHubSlide();
            if (queued != HubPage.None && _group.interactable)
            {
                NavigateHub(queued);
            }
        }

        private void PositionHubPages()
        {
            float t = Mathf.SmoothStep(0, 1, _slideProgress);
            SetPageOffset(_outgoingPage, -_slideDirection * t);
            SetPageOffset(_hubContent, _slideDirection * (1 - t));
            _accountBackdrop.alpha = Mathf.Lerp(_initialBackdropAlpha, _hubPage == HubPage.Home ? 1 : 0, t);
        }

        private void SetPageOffset(RectTransform page, float offset)
        {
            page.anchoredPosition = new Vector2(offset * _hubViewport.rect.width, page.anchoredPosition.y);
        }

        private void FinishHubSlide()
        {
            if (_outgoingPage == null)
            {
                return;
            }
            _outgoingPage.gameObject.SetActive(false);
            Destroy(_outgoingPage.gameObject);
            _outgoingPage = null;
            _queuedPage = HubPage.None;
            SetPageOffset(_hubContent, 0);
            _incomingGroup.blocksRaycasts = true;
            _accountBackdrop.alpha = _hubPage == HubPage.Home ? 1 : 0;
            _accountBackdrop.gameObject.SetActive(_hubPage == HubPage.Home);
        }

        private RectTransform BeginHub(HubPage page, HubScreen screen = HubScreen.Main)
        {
            Clear(page, screen);
            FitAccountToScreen();
            _hubContent = ShopPanel(_hubViewport, "Hub content", Color.clear);
            _controls.Add(_hubContent.gameObject);
            _incomingGroup = _hubContent.gameObject.AddComponent<CanvasGroup>();
            _incomingGroup.blocksRaycasts = _outgoingPage == null;
            bool editor = screen == HubScreen.ProfileEditor;
            Place(_hubContent, Vector2.zero, Vector2.one, 22, editor ? 100 : HubContentBottom, -22, editor ? -30 : -152);
            _accountBackdrop.gameObject.SetActive(page == HubPage.Home || (_outgoingPage != null && _initialBackdropAlpha > 0));
            if (_outgoingPage != null)
            {
                PositionHubPages();
            }
            else
            {
                _accountBackdrop.alpha = page == HubPage.Home ? 1 : 0;
            }
            if (editor)
            {
                return _hubContent;
            }
            BuildHubHeader();
            BuildHubDock();
            Place(_status.rectTransform, Vector2.zero, BottomRight,
                30, HubContentBottom + 4, -30, HubContentBottom + HubStatusHeight - 4);
            _status.transform.SetAsLastSibling();
            return _hubContent;
        }

        private void BuildHubHeader()
        {
            RectTransform header = AddDockFrame("Player stats");
            _controls.Add(header.gameObject);
            Place(header, TopLeft, TopRight, 18, -114, -18, -18);

            Button avatar = ReliefButton(header, "Аватар игрока", () => NavigateHub(HubPage.Profile));
            Place((RectTransform)avatar.transform, Vector2.zero, new Vector2(0.15f, 1), 14, 14, -4, -12);
            var badge = AddAvatarBadge(avatar.transform);
            Place(badge.Art.rectTransform, Vector2.zero, Vector2.one, 2, 3, -2, -3);
            SetAvatarBadge(badge, _hubAccount?.Avatar);

            PlayerProgression progression = _hubAccount?.Progression;
            HubMetric(header, "Уровень", HubIcon.Level, progression?.currentLevel.ToString() ?? "—",
                0.15f, 0.315f, () => NavigateHub(HubPage.Profile));
            HubMetric(header, "Престиж", HubIcon.Prestige, _hubAccount?.Prestige is long prestige ? FormatPrestige(prestige) : "—",
                0.315f, 0.58f, () => NavigateHub(HubPage.Prestige));
            _hubEnergyBalance = HubMetric(header, "Энергия", HubIcon.Energy, "", 0.58f, 0.853f);
            _hubEnergyTimer = HubLabel((RectTransform)_hubEnergyBalance.transform.parent, "", 19, SiegeUiTheme.Muted);
            _hubEnergyTimer.gameObject.name = "Energy countdown";
            Place(_hubEnergyTimer.rectTransform, Vector2.zero, BottomRight, 51, 3, -7, 25);
            RenderHubEnergy();

            Button settings = ReliefButton(header, "Настройки", () => NavigateHub(HubPage.Settings),
                _hubPage == HubPage.Settings);
            Place((RectTransform)settings.transform, new Vector2(0.853f, 0), Vector2.one, 4, 14, -14, -12);
            Place(AddReliefIcon(settings.transform, HubIcon.Settings).rectTransform,
                Vector2.zero, Vector2.one, 6, 5, -6, -5);

            if (progression != null)
            {
                long target = progression.nextLevelTotalXp;
                float fraction = target > 0 ? (float)((double)progression.totalXp / target) : 0;
                AccountReliefGraphic track = AddReliefGraphic(_body, "Experience");
                track.ConfigureExperience(fraction);
                _controls.Add(track.gameObject);
                Place(track.rectTransform, TopLeft, TopRight, 30, -151, -30, -118);
                string value = target > 0 ? $"{FormatPrestige(progression.totalXp)} / {FormatPrestige(target)} XP" : $"{FormatPrestige(progression.totalXp)} XP";
                Text xp = HubLabel(track.rectTransform, value, 18, SiegeUiTheme.Ink);
                Place(xp.rectTransform, Vector2.zero, Vector2.one, 8, 4, -8, -3);
                var outline = xp.gameObject.AddComponent<Outline>();
                outline.effectColor = SiegeUiTheme.Background;
                outline.effectDistance = new Vector2(1.5f, 1.5f);
            }
        }

        private void BuildHubDock()
        {
            RectTransform dock = AddDockFrame("Навигация");
            TutorialHubDock = dock;
            _controls.Add(dock.gameObject);
            Place(dock, Vector2.zero, BottomRight, 18, 12, -18, DockHeight);
            RectTransform slots = ShopPanel(dock, "Tabs", Color.clear);
            Place(slots, Vector2.zero, Vector2.one, 10, 14, -10, -12);
            for (int index = 0; index < HubTabs.Length; index++)
            {
                var tab = HubTabs[index];
                bool home = tab.Page == HubPage.Home;
                AccountReliefGraphic graphic = AddReliefGraphic(slots, tab.Name);
                graphic.ConfigureTab(tab.Icon, _hubPage == tab.Page);
                BindReliefButton(graphic, () => NavigateHub(tab.Page));

                float left = (float)index / HubTabs.Length;
                float right = (float)(index + 1) / HubTabs.Length;
                Place(graphic.rectTransform, new Vector2(left, 0), new Vector2(right, 1),
                    4, 0, -4, home ? 22 : 0);
            }
        }

        private RectTransform AddDockFrame(string name)
        {
            AccountReliefGraphic frame = AddReliefGraphic(_body, name);
            frame.ConfigureDockFrame();
            return frame.rectTransform;
        }

        private Text HubMetric(RectTransform header, string name, HubIcon icon, string value, float left, float right, Action action = null)
        {
            RectTransform tile;
            if (action != null)
            {
                tile = (RectTransform)ReliefButton(header, name, action).transform;
            }
            else
            {
                AccountReliefGraphic plate = AddReliefGraphic(header, name);
                plate.ConfigurePlate();
                tile = plate.rectTransform;
            }
            Place(tile, new Vector2(left, 0), new Vector2(right, 1), 4, 14, -4, -12);
            Place(AddReliefIcon(tile, icon).rectTransform, Vector2.zero, Vector2.up, 5, 8, 49, -8);
            Text metric = HubLabel(tile, value, 28, SiegeUiTheme.Ink);
            Place(metric.rectTransform, Vector2.zero, Vector2.one, 51, 6, -7, -5);
            return metric;
        }

        private static Button ReliefButton(Transform parent, string name, Action action, bool active = false, bool primary = false)
        {
            AccountReliefGraphic plate = AddReliefGraphic(parent, name);
            plate.ConfigurePlate(active, primary);
            return BindReliefButton(plate, action);
        }

        private static Button BindReliefButton(AccountReliefGraphic graphic, Action action)
        {
            var button = graphic.gameObject.AddComponent<Button>();
            SetReliefButtonGraphic(button, graphic);
            button.onClick.AddListener(() => action());
            return button;
        }

        private static void SetReliefButtonGraphic(Button button, AccountReliefGraphic graphic)
        {
            graphic.raycastTarget = true;
            button.targetGraphic = graphic;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color32(255, 240, 218, 255);
            colors.selectedColor = new Color32(255, 234, 202, 255);
            colors.pressedColor = new Color32(188, 157, 141, 255);
            colors.fadeDuration = 0.12f;
            button.colors = colors;
        }

        private static AccountReliefGraphic AddReliefIcon(Transform parent, HubIcon symbol)
        {
            AccountReliefGraphic graphic = AddReliefGraphic(parent, "Icon");
            graphic.ConfigureIcon(symbol);
            return graphic;
        }

        private static AccountReliefGraphic AddReliefGraphic(Transform parent, string name)
        {
            var item = new GameObject(name, typeof(RectTransform), typeof(AccountReliefGraphic));
            item.transform.SetParent(parent, false);
            var graphic = item.GetComponent<AccountReliefGraphic>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private sealed class AvatarBadge
        {
            public AccountReliefGraphic Art;
            public Text Monogram;
            public RawImage Portrait;
            public string ImageUrl;
        }

        private AvatarBadge AddAvatarBadge(Transform parent)
        {
            AccountReliefGraphic art = AddReliefGraphic(parent, "Аватар");
            Text monogram = HubLabel(art.rectTransform, "", 32, SiegeUiTheme.Ink);
            Place(monogram.rectTransform, Vector2.zero, Vector2.one, 14, 12, -14, -8);

            var portraitObject = new GameObject("Портрет", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            portraitObject.transform.SetParent(art.rectTransform, false);
            var portrait = portraitObject.GetComponent<RawImage>();
            portrait.raycastTarget = false;
            portrait.enabled = false;
            var fit = portraitObject.GetComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = 1f;

            return new AvatarBadge { Art = art, Monogram = monogram, Portrait = portrait };
        }

        private void SetAvatarBadge(AvatarBadge badge, AvatarOption avatar)
        {
            string symbol = avatar?.symbol;
            bool monogram = !AccountReliefGraphic.HasAvatarPortrait(avatar?.assetKey) &&
                !string.IsNullOrWhiteSpace(symbol) && Array.TrueForAll(symbol.ToCharArray(), character => character == ' ' || _font.HasCharacter(character));
            Color background = avatar != null && ColorUtility.TryParseHtmlString(avatar.backgroundColor, out Color parsed)
                ? parsed : new Color32(68, 85, 93, 255);
            badge.Art.ConfigureAvatar(avatar?.assetKey, background, monogram);
            badge.Monogram.text = monogram ? symbol : "";
            badge.Monogram.enabled = monogram;
            badge.Art.enabled = true;
            badge.Portrait.enabled = false;

            string url = avatar?.imageUrl;
            badge.ImageUrl = url;
            if (!string.IsNullOrEmpty(url))
            {
                StartCoroutine(LoadMediaImage(url, FilterMode.Point, image =>
                {
                    if (badge.Portrait == null || badge.ImageUrl != url)
                    {
                        return;
                    }
                    badge.Portrait.texture = image;
                    badge.Portrait.enabled = true;
                    badge.Art.enabled = false;
                    badge.Monogram.enabled = false;
                }));
            }
        }

        private Text HubLabel(RectTransform parent, string value, int size, Color tint)
        {
            Text label = ShopLabel(parent, "Label", value, size, tint, FontStyle.Bold, TextAnchor.MiddleCenter);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = Mathf.Max(13, size - 11);
            label.resizeTextMaxSize = size;
            return label;
        }

        private void ShowHubHome()
        {
            RectTransform page = BeginHub(HubPage.Home);
            Text brand = SiegeUiTheme.Wordmark(page);
            Place(brand.rectTransform, TopLeft, TopRight, 12, -138, -12, -34);

            int stage = Math.Max(1, _hubAccount?.Profile?.campaignStage ?? _localCampaignStage);
            int circle = InfernalCircles.Circle(stage);
            int cycle = InfernalCircles.Cycle(stage);
            string campaign = $"Круги ада {circle}/{InfernalCircles.CirclesPerCycle}";
            if (cycle > 1)
            {
                campaign += $"\nПрохождение {cycle}";
            }

            var actions = ShopPanel(page, "Run actions", Color.clear);
            Place(actions, new Vector2(0, 0.05f), new Vector2(1, 0.05f), 0, 0, 0, 280);
            float startBottom = 12;
            if (_tutorialStart != null)
            {
                Button tutorial = ReliefButton(actions, "Tutorial", StartHubTutorial);
                Place((RectTransform)tutorial.transform, new Vector2(0.25f, 0), new Vector2(0.75f, 0), 0, 12, 0, 84);
                Text tutorialLabel = HubLabel((RectTransform)tutorial.transform, "Обучение", 26, SiegeUiTheme.Ink);
                Place(tutorialLabel.rectTransform, Vector2.zero, Vector2.one, 18, 6, -18, -3);
                startBottom = 98;
            }

            Text progress = HubLabel(actions, campaign, 27, SiegeUiTheme.Ink);
            Place(progress.rectTransform, Vector2.zero, BottomRight, 30, startBottom + 110, -30, startBottom + 182);
            Button start = ReliefButton(actions, "Start", StartHubRun, primary: true);
            Place((RectTransform)start.transform, new Vector2(0.14f, 0), new Vector2(0.86f, 0),
                0, startBottom, 0, startBottom + 102);
            Text label = HubLabel((RectTransform)start.transform, "Начать забег", 33, SiegeUiTheme.Ink);
            Place(label.rectTransform, Vector2.zero, Vector2.one, 62, 8, -62, -3);
            Place(AddReliefIcon(start.transform, HubIcon.Play).rectTransform,
                Vector2.right, Vector2.one, -76, 24, -23, -18);
            _hubStartButton = start;
            RenderHubEnergy();
        }

        private void StartHubTutorial()
        {
            _presenter.CancelPendingStart();
            ShowConnectionLoading();
            _tutorialStart();
        }

        private void StartHubRun()
        {
            if (_localStart == null)
            {
                _presenter.StartRun();
                return;
            }
            ShowConnectionLoading();
            _localStart();
        }

    }
}
#endif
