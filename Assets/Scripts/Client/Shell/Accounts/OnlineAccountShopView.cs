#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Backend;
using VaticanDefendor.Client.Presentation;
using ShopIcon = VaticanDefendor.Client.Accounts.AccountHubIcon.Symbol;
using Screen = UnityEngine.Device.Screen;

namespace VaticanDefendor.Client.Accounts
{
    public sealed partial class OnlineAccountView
    {
        private static readonly Vector2 AccountReferenceResolution = new Vector2(720, 1280);
        private static readonly Vector2 ShopReferenceResolution = new Vector2(640, 640);
        private static readonly Vector2 TopLeft = new Vector2(0, 1);
        private static readonly Vector2 TopRight = Vector2.one;
        private static readonly Vector2 BottomRight = new Vector2(1, 0);
        private static readonly CultureInfo ShopCulture = CultureInfo.GetCultureInfo("ru-RU");
        private const float ShopMaxWidth = 1040f;
        private const float ShopColumnWidth = 440f;
        private const float WeaponSummaryHeight = 212f;
        private const float ShopCardHeight = WeaponSummaryHeight + 88f;
        private const float ShopCardGap = 14f;
        private const double ShopRetrySeconds = 5;
        private const float AccountListScrollbarSpace = 22f;

        private readonly WeaponArtwork _weaponArtwork = new();
        private RectTransform _shopFrame;
        private GridLayoutGroup _shopGrid;
        private Button _purchaseButton;
        [SerializeField, Min(5)] private float _shopRefreshSeconds = 30;
        [SerializeField, Min(1)] private float _shopEdgeHeight = 42;
        private ShopScrollRect _shopList;
        private bool _currencyTab;
        private bool bPurchaseConfirmation;

        internal void InvalidateWeaponCatalog()
        {
            _nextShopRefresh = 0;
        }
        private double _nextShopRefresh;
        private CancellationTokenSource _shopRefresh;
        private Rect _shopRegion;
        private Vector2Int _shopScreen;
        private float _shopScale;

        private void ResetShopLayout()
        {
            bPurchaseConfirmation = false;
            _shopRefresh?.Cancel();
            _shopList = null;
            _shopFrame = null;
            _shopGrid = null;
            _purchaseButton = null;
            _shopScreen = Vector2Int.zero;
            _scaler.referenceResolution = AccountReferenceResolution;
            _body.anchorMin = _body.anchorMax = new Vector2(0.5f, 0.5f);
            _body.anchoredPosition = Vector2.zero;
            _body.sizeDelta = new Vector2(660, 1100);
            _status.rectTransform.anchorMin = _status.rectTransform.anchorMax = new Vector2(0.5f, 1);
            _status.rectTransform.pivot = new Vector2(0.5f, 1);
            _status.rectTransform.anchoredPosition = new Vector2(0, -980);
            _status.rectTransform.sizeDelta = new Vector2(600, 110);
            _status.color = ShopAccentColor;
            _status.alignment = TextAnchor.MiddleLeft;
            _status.resizeTextForBestFit = true;
            _status.resizeTextMinSize = 17;
            _status.resizeTextMaxSize = 22;
        }

        private void LateUpdate()
        {
            if (_body.gameObject.activeInHierarchy && (_hubPage != HubPage.None || _shopFrame != null || _loginPage != null))
            {
                FitAccountToScreen();
                if (_shopList != null && _shopList.isActiveAndEnabled && !_operationInProgress &&
                    _shopRefresh == null && !_shopList.Moving && Time.realtimeSinceStartupAsDouble >= _nextShopRefresh)
                {
                    _ = RefreshVisibleShop();
                }
            }
        }

        private async Task RefreshVisibleShop()
        {
            using var refresh = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _shopRefresh = refresh;
            try
            {
                await _presenter.LoadCatalog(_currencyTab, refresh.Token, background: true);
                if (!refresh.IsCancellationRequested)
                {
                    _nextShopRefresh = Time.realtimeSinceStartupAsDouble + _shopRefreshSeconds;
                }
            }
            catch (Exception error)
            {
                if (!refresh.IsCancellationRequested)
                {
                    var delay = (error as BackendApiException)?.RetryAfter;
                    _nextShopRefresh = Time.realtimeSinceStartupAsDouble + Math.Max(ShopRetrySeconds, delay?.TotalSeconds ?? 0);
                    Debug.LogWarning("Shop refresh failed: " + error.Message);
                }
            }
            finally
            {
                _shopRefresh = null;
            }
        }

        private void FitAccountToScreen()
        {
            var screen = new Vector2Int(Screen.width, Screen.height);
            if (screen.x <= 0 || screen.y <= 0)
            {
                return;
            }

            Rect safeArea = Screen.safeArea;
            float scale = _canvas.scaleFactor;
            if (screen == _shopScreen && safeArea == _shopRegion && Mathf.Approximately(scale, _shopScale))
            {
                return;
            }

            _shopScreen = screen;
            _shopRegion = safeArea;
            _shopScale = scale;

            bool portraitPage = _hubPage != HubPage.None || _loginPage != null;
            float width = Mathf.Min(safeArea.width, (portraitPage ? AccountReferenceResolution.x : ShopMaxWidth) * scale);
            var min = new Vector2((safeArea.center.x - width * 0.5f) / screen.x, safeArea.yMin / screen.y);
            var max = new Vector2((safeArea.center.x + width * 0.5f) / screen.x, safeArea.yMax / screen.y);
            if (portraitPage)
            {
                Place(_body, min, max, 0, 0, 0, 0);
            }
            else
            {
                Place(_body, min, max, 22, 14, -22, -14);
            }
            FitShopGrid();
        }

        private void FitShopGrid()
        {
            if (_shopGrid == null)
            {
                return;
            }

            float width = ((RectTransform)_shopGrid.transform.parent).rect.width;
            int columns = width >= 2 * ShopColumnWidth + ShopCardGap ? 2 : 1;
            _shopGrid.constraintCount = columns;
            _shopGrid.cellSize = new Vector2((width - (columns - 1) * ShopCardGap) / columns, ShopCardHeight);
        }

        private void ClearShop(string title, long? balance = null, Action back = null, bool crystals = false)
        {
            bool inHub = !bShopOverlay && (_hubAccount != null || _localStart != null);
            RectTransform page = _body;
            if (inHub)
            {
                page = BeginHub(HubPage.Shop, back == null ? HubScreen.Main : HubScreen.Detail);
            }
            else
            {
                Clear();
            }
            // Draw the status last so long backend messages stay above the shop surfaces.
            _shopFrame = ShopPanel(page, "WeaponShop", ShopBackgroundColor);
            if (!inHub)
            {
                _controls.Add(_shopFrame.gameObject);
                _scaler.referenceResolution = ShopReferenceResolution;
                FitAccountToScreen();
            }
            Place(_shopFrame, Vector2.zero, Vector2.one, 0, 0, 0, 0);
            _status.transform.SetAsLastSibling();
            Place(_status.rectTransform, Vector2.zero, BottomRight,
                inHub ? 32 : 0, inHub ? HubContentBottom + 1 : 2, inHub ? -32 : 0, inHub ? HubContentBottom + 65 : 65);
            _status.color = ShopAccentColor;

            AddShopHeader(title, balance, back, crystals);
        }

        private void AddShopHeader(string title, long? balance, Action back, bool crystals)
        {
            bool inHub = _hubPage == HubPage.Shop;
            RectTransform header = ShopPanel(_shopFrame, "ShopHeader", ShopBackgroundColor);
            Place(header, TopLeft, TopRight, 0, -94, 0, 0);
            bool showBack = !inHub || back != null;
            if (showBack)
            {
                RectTransform backButton = ShopAction(header, "Back", "‹", back ?? ReturnFromShop,
                    relief: true).GetComponent<RectTransform>();
                Text backLabel = backButton.GetComponentInChildren<Text>();
                backLabel.fontSize = backLabel.resizeTextMaxSize = 46;
                Place(backButton, Vector2.zero, TopLeft, 0, 14, 72, -10);
            }

            bool showWallet = (!inHub || crystals) && balance.HasValue;
            float badgeLeft = showBack ? 84 : 2;
            AccountReliefGraphic badge = AddReliefGraphic(header, "Shop crest");
            badge.ConfigurePlate();
            Place(badge.rectTransform, Vector2.zero, TopLeft, badgeLeft, 14, badgeLeft + 72, -10);
            Place(AddReliefIcon(badge.transform, ShopIcon.Shop).rectTransform, Vector2.zero, Vector2.one,
                5, 5, -5, -3);

            Text heading = ShopHeading(header, "Title", title, 53, relief: true);
            Place(heading.rectTransform, Vector2.zero, Vector2.one, badgeLeft + 85, 10, showWallet ? -180 : -8, -10);
            if (showWallet && balance is long amount)
            {
                AddWalletBadge(header, amount, crystals);
            }

            RectTransform rule = ShopPanel(header, "HeaderRule", SiegeUiTheme.Line);
            Place(rule, Vector2.zero, BottomRight, 0, 0, 0, 2);
        }

        private void AddWalletBadge(RectTransform header, long amount, bool crystals)
        {
            RectTransform wallet = ReliefPanel(header, crystals ? "CrystalBalance" : "PrestigeBalance");
            Place(wallet, TopRight, TopRight, -164, -80, 0, -10);
            Text label = ShopLabel(wallet, "Currency", crystals ? "Кристаллы" : "Престиж", 17,
                SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleCenter);
            Place(label.rectTransform, TopLeft, TopRight, 37, -29, -8, -7);
            RectTransform value = ShopPrice(wallet, "Balance", FormatPrestige(amount), 30, crystals ? ShopIcon.Crystal : ShopIcon.Prestige);
            Place(value, Vector2.zero, TopRight, 10, 8, -10, -24);
        }

        public void ShowShopUnavailable()
        {
            ClearShop("Магазин");
            ShopState("Нужен онлайн-профиль", "Войдите в аккаунт, чтобы покупать валюту и оружие.", icon: ShopIcon.Lock);
        }

        public void ShowShopLoading(bool currency = false)
        {
            ClearShop("Магазин");
            RectTransform content = ShopTabs(currency);
            Text loading = ShopLabel(content, "Loading", "Загрузка каталога…", 26, SiegeUiTheme.Muted,
                FontStyle.Normal, TextAnchor.MiddleCenter);
            loading.gameObject.AddComponent<LayoutElement>().preferredHeight = 94;
            _nextShopRefresh = Time.realtimeSinceStartupAsDouble + ShopRetrySeconds;
        }

        public void ShowPurchasePending()
        {
            ClearShop("Проверка покупки");
            ShopState("Покупка ещё проверяется", "Уточните результат предыдущей покупки.",
                "Уточнить покупку", () => Run(_presenter.RetryPurchase));
        }

        private Button PurchaseButton(RectTransform card, string name, string caption, Action select, bool available)
        {
            Button button = null;
            button = ShopAction(card, name, caption, () =>
            {
                _purchaseButton = button;
                select();
            }, available, relief: true);
            button.interactable = available;
            return button;
        }

        private Action BeginPurchaseConfirmation(string title, long balance, bool crystals)
        {
            // Keep the original cards, artwork and scroll position while the player confirms.
            _shopRefresh?.Cancel();
            bPurchaseConfirmation = true;
            RectTransform catalog = _shopFrame;
            catalog.gameObject.SetActive(false);
            RectTransform confirmation = ShopPanel(catalog.parent, "Purchase confirmation", ShopBackgroundColor);
            _shopFrame = confirmation;
            if (_hubPage != HubPage.Shop)
            {
                _controls.Add(confirmation.gameObject);
            }
            Place(confirmation, Vector2.zero, Vector2.one, 0, 0, 0, 0);
            SetStatus("");
            AddShopHeader(title, balance, Close, crystals);
            return Close;

            void Close()
            {
                bPurchaseConfirmation = false;
                confirmation.gameObject.SetActive(false);
                _controls.Remove(confirmation.gameObject);
                Destroy(confirmation.gameObject);
                _shopFrame = catalog;
                catalog.gameObject.SetActive(true);
            }
        }

        private Vector2 ShopPosition(bool currency) => _shopList != null && _currencyTab == currency
            ? _shopList.content.anchoredPosition
            : Vector2.zero;

        private void RunPurchase(Func<Task> purchase)
        {
            Run(() =>
            {
                Task task = purchase();
                if (!task.IsCompleted && _purchaseButton != null)
                {
                    StartCoroutine(AnimatePurchase(_purchaseButton, task));
                }
                return task;
            }, "");
        }

        private static IEnumerator AnimatePurchase(Button button, Task task)
        {
            Text caption = button.GetComponentInChildren<Text>();
            caption.enabled = false;
            var center = new Vector2(0.5f, 0.5f);
            RectTransform hourglass = AddReliefIcon(button.transform, ShopIcon.Hourglass).rectTransform;
            Place(hourglass, center, center, -23, -22, 23, 24);
            float elapsed = 0;
            while (!task.IsCompleted && button != null && button.gameObject.activeInHierarchy)
            {
                float phase = elapsed / 1.2f;
                float turn = Mathf.Floor(phase) + Mathf.SmoothStep(0, 1, Mathf.Repeat(phase, 1) * 2);
                hourglass.localRotation = Quaternion.Euler(0, 0, -180 * turn);
                hourglass.localScale = Vector3.one * (1 - 0.1f * Mathf.Abs(Mathf.Sin(Mathf.PI * turn)));
                yield return null;
                elapsed += Time.unscaledDeltaTime;
            }
            if (caption != null)
            {
                caption.enabled = true;
                Destroy(hourglass.gameObject);
            }
        }

        public void ShowPurchaseConfirmation(ShopOffer offer, string version, long balance)
        {
            Action close = BeginPurchaseConfirmation("Подтверждение", balance, crystals: false);
            RectTransform content = CreateShopList();
            RectTransform summary = ReliefPanel(content, "PurchaseSummary");
            summary.gameObject.AddComponent<LayoutElement>().preferredHeight = 298;
            Text title = ShopHeading(summary, "OfferTitle", offer.title, 46, relief: true);
            Place(title.rectTransform, TopLeft, TopRight, 24, -106, -24, -12);
            RectTransform cost = ShopPrice(summary, "Cost", FormatPrestige(offer.price) + " престижа", 35);
            Place(cost, TopLeft, TopRight, 22, -154, -24, -106);
            Text remaining = ShopLabel(summary, "Remaining", "После покупки: " + FormatPrestige(balance - offer.price), 23, SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleLeft);
            Place(remaining.rectTransform, TopLeft, TopRight, 24, -199, -24, -154);
            var confirm = ShopAction(summary, "ConfirmPurchase", "Подтвердить покупку",
                () =>
                {
                    close();
                    RunPurchase(() => _presenter.Buy(offer.id, version));
                }, primary: true, relief: true);
            Place(confirm.GetComponent<RectTransform>(), Vector2.zero, BottomRight, 24, 18, -24, 88);
        }

        public void ShowShop(ShopCatalog catalog, long balance)
        {
            if (_presenter.HasPendingPurchase)
            {
                ShowPurchasePending();
                return;
            }

            Vector2 scrollPosition = ShopPosition(false);
            ClearShop("Магазин", balance);
            RectTransform content = ShopTabs(currency: false);
            content.anchoredPosition = scrollPosition;
            if (catalog.offers.Length == 0)
            {
                ShopLabel(content, "Empty", "Оружия в продаже пока нет", 25, SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleCenter);
            }
            else
            {
                foreach (ShopOffer offer in catalog.offers.OrderBy(item => item.price))
                {
                    WeaponConfiguration definition = Array.Find(catalog.configurations, entry => entry.Id == offer.weaponConfigurationId);
                    AddShopOffer(content, offer, definition, balance);
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            }
        }

        private RectTransform ShopTabs(bool currency)
        {
            var middle = new Vector2(0.5f, 1);
            Button weapons = ShopAction(_shopFrame, "WeaponTab", "Оружие", () => Run(_presenter.LoadShop),
                primary: !currency, relief: true);
            Button exchange = ShopAction(_shopFrame, "CurrencyTab", "Валюта", () => Run(_presenter.LoadCurrencyShop),
                primary: currency, relief: true);
            (currency ? exchange : weapons).targetGraphic.raycastTarget = false;
            Place((RectTransform)weapons.transform, TopLeft, middle, 0, -160, -6, -101);
            Place((RectTransform)exchange.transform, middle, TopRight, 6, -160, 0, -101);
            _currencyTab = currency;
            _nextShopRefresh = Time.realtimeSinceStartupAsDouble + _shopRefreshSeconds;
            return CreateAccountList(_shopFrame, currency ? "CurrencyShopList" : "WeaponShopList", 174, 8, !currency, catalog: true);
        }

        internal void ShowCurrencyUnavailable()
        {
            ClearShop("Магазин");
            RectTransform content = ShopTabs(currency: true);
            Text message = ShopLabel(content, "Unavailable", "На этом сервере раздел валюты пока недоступен.",
                24, SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleCenter);
            message.gameObject.AddComponent<LayoutElement>().preferredHeight = 120;
        }

        internal void ShowCurrencyShop(CurrencyShop catalog, long balance)
        {
            Vector2 scrollPosition = ShopPosition(true);
            ClearShop("Магазин", balance, crystals: true);
            RectTransform content = ShopTabs(currency: true);
            content.anchoredPosition = scrollPosition;
            foreach (CurrencyOffer offer in catalog.offers)
            {
                bool topUp = offer.kind == "gems";
                bool available = balance >= offer.price;
                RectTransform card = ReliefPanel(content, "Offer " + offer.kind, topUp);
                card.gameObject.AddComponent<LayoutElement>().preferredHeight = 154;
                ShopIcon icon = offer.kind switch
                {
                    "gems" => ShopIcon.Crystal,
                    "prestige" => ShopIcon.Prestige,
                    "energy" => ShopIcon.Energy,
                    "weapon" => ShopIcon.WeaponCase,
                    _ => ShopIcon.Shop
                };
                AccountReliefGraphic frame = AddReliefGraphic(card, "Artwork");
                frame.ConfigureInset();
                Place(frame.rectTransform, Vector2.zero, TopLeft, 16, 20, 130, -20);
                Place(AddReliefIcon(frame.transform, icon).rectTransform, Vector2.zero, Vector2.one, 8, 8, -8, -8);
                Text title = ShopHeading(card, "OfferTitle", CurrencyTitle(offer), 36, relief: true);
                Place(title.rectTransform, Vector2.zero, Vector2.one, 148, 77, -192, -13);
                if (topUp)
                {
                    Text note = ShopLabel(card, "Test purchase", "Тестовая покупка без списания", 21,
                        SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleLeft);
                    FitCardText(note);
                    Place(note.rectTransform, Vector2.zero, BottomRight, 149, 22, -190, 75);
                }
                else
                {
                    RectTransform price = ShopPrice(card, "Price", FormatPrestige(offer.price), 31, ShopIcon.Crystal);
                    Place(price, Vector2.zero, BottomRight, 148, 22, -190, 75);
                }
                string action = topUp
                    ? offer.testPriceUsd > 0 ? $"Купить за {offer.testPriceUsd} $" : "Получить"
                    : offer.kind == "weapon" ? "Открыть" : "Купить";
                Button buy = PurchaseButton(card, "Buy " + offer.kind, available ? action : "Мало кристаллов",
                    topUp ? () => RunPurchase(() => _presenter.BuyCurrency(offer))
                          : () => _presenter.ConfirmCurrency(offer), available);
                Place((RectTransform)buy.transform, BottomRight, TopRight, -182, 38, -16, -38);
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        }

        private static string CurrencyTitle(CurrencyOffer offer) => offer.kind switch
        {
            "gems" => FormatPrestige(offer.quantity) + " кристаллов",
            "prestige" => FormatPrestige(offer.quantity) + " престижа",
            "energy" => FormatPrestige(offer.quantity) + " энергии",
            _ => "Кейс с оружием"
        };

        internal void ShowCurrencyConfirmation(CurrencyOffer offer, long balance)
        {
            Action close = BeginPurchaseConfirmation("Покупка", balance, crystals: true);
            string note = offer.kind switch
            {
                "weapon" when offer.rarityWeights is { Length: > 0 } => FormatCaseOdds(offer),
                "weapon" => "Редкое оружие выпадает с шансом 80 %,\nэпическое — с шансом 20 %.\n" +
                    "После 4 редких подряд выпадет эпическое.",
                _ => $"Цена в кристаллах — {FormatPrestige(offer.price)}. Останется {FormatPrestige(balance - offer.price)}."
            };
            ShopState(CurrencyTitle(offer), note, offer.kind == "weapon" ? "Купить и открыть" : "Подтвердить",
                () =>
                {
                    close();
                    RunPurchase(() => _presenter.BuyCurrency(offer));
                }, offer.kind == "weapon" ? ShopIcon.WeaponCase : ShopIcon.Crystal);
        }

        internal void UpdateShopEnergy(PlayerEnergy energy, double receivedAt)
        {
            if (_hubAccount != null)
            {
                SetHubEnergy(energy, receivedAt);
            }
        }

        internal void ShowCurrencyGrant(CaseReward reward)
        {
            string label = reward.rewardRef switch
            {
                "PRESTIGE" => "Престиж",
                "ENERGY" => "Энергия",
                _ => "Кристаллы"
            };
            SetStatus($"{label} +{FormatPrestige(reward.quantity)}");
        }

        private void ShowWeaponDrop(WeaponConfiguration weapon, int level)
        {
            ClearShop("Кейс открыт", back: () => Run(_presenter.LoadCurrencyShop));
            RectTransform card = ReliefPanel(CreateShopList(), "Weapon reward", true);
            card.gameObject.AddComponent<LayoutElement>().preferredHeight = WeaponSummaryHeight + 146;
            AddWeaponSummary(card, weapon, weapon.Name, weapon.ImageUrl, level);
            Text note = ShopLabel(card, "Inventory", "Оружие добавлено в инвентарь", 24,
                SiegeUiTheme.Ink, FontStyle.Bold, TextAnchor.MiddleCenter);
            FitCardText(note);
            Place(note.rectTransform, Vector2.zero, BottomRight, 16, 89, -16, 143);
            Button done = ShopAction(card, "ReturnToCurrency", "В магазин", () => Run(_presenter.LoadCurrencyShop),
                primary: true, relief: true);
            Place((RectTransform)done.transform, Vector2.zero, BottomRight, 18, 16, -18, 83);
        }

        private static string ArtworkUrl(ShopOffer offer, WeaponConfiguration definition) =>
            string.IsNullOrWhiteSpace(offer.imageUrl) ? definition.ImageUrl : offer.imageUrl;

        internal void PreloadShopImages(ShopCatalog catalog)
        {
            // Start the first screen while the wallet and inventory are still in flight.
            foreach (ShopOffer offer in catalog.offers.OrderBy(item => item.price).Take(4))
            {
                WeaponConfiguration definition = Array.Find(catalog.configurations, item => item.Id == offer.weaponConfigurationId);
                StartCoroutine(LoadMediaImage(ArtworkUrl(offer, definition), FilterMode.Bilinear, null));
            }
        }

        private void AddShopOffer(RectTransform content, ShopOffer offer, WeaponConfiguration definition, long balance)
        {
            RectTransform card = ReliefPanel(content, "WeaponShopCard");
            AddWeaponSummary(card, definition, offer.title, ArtworkUrl(offer, definition));
            RectTransform rule = ShopPanel(card, "PurchaseRule", SiegeUiTheme.Line);
            Place(rule, TopLeft, TopRight, 14, -WeaponSummaryHeight, -14, 1 - WeaponSummaryHeight);
            RectTransform price = ShopPrice(card, "Price", FormatPrestige(offer.price), 38);
            Place(price, Vector2.zero, new Vector2(0.52f, 0), 17, 13, -8, 77);

            bool limit = offer.purchaseLimit > 0 && offer.purchasedCount + _presenter.PendingOfferCount(offer.id) >= offer.purchaseLimit;
            bool canBuy = offer.available && !limit && balance >= offer.price;
            string action = "Купить";
            if (limit || (!offer.available && offer.unavailableReason == "PurchaseLimitReached"))
            {
                action = "Лимит покупок";
            }
            else if (!offer.available)
            {
                action = "Недоступно";
            }
            else if (balance < offer.price)
            {
                action = "Не хватает престижа";
            }
            Button buy = PurchaseButton(card, "BuyWeapon", action, () => _presenter.ConfirmPurchase(offer), canBuy);
            Place(buy.GetComponent<RectTransform>(), new Vector2(0.52f, 0), BottomRight, 0, 13, -14, 77);
        }

        private void AddWeaponImage(RectTransform artwork, WeaponConfiguration definition, string imageUrl)
        {
            var frame = new GameObject("Artwork frame", typeof(RectTransform));
            frame.transform.SetParent(artwork, false);
            Place((RectTransform)frame.transform, Vector2.zero, Vector2.one, 10, 32, -10, -9);
            var imageObject = new GameObject("Weapon image", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            imageObject.transform.SetParent(frame.transform, false);
            var fit = imageObject.GetComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            var image = imageObject.GetComponent<RawImage>();
            image.raycastTarget = false;
            image.enabled = false;
            WeaponPreviewGraphic preview = null;
            StartCoroutine(LoadMediaImage(imageUrl, FilterMode.Bilinear, Show, image));
            if (image.enabled)
            {
                // A cache hit completes synchronously. Never flash the placeholder.
                return;
            }

            // Keep the correct skin visible while the server illustration downloads.
            image.texture = _weaponArtwork.Get(definition.ModelIndex, definition.Rarity);
            if (image.texture != null)
            {
                image.enabled = true;
                return;
            }

            var fallback = new GameObject("WeaponFallback", typeof(RectTransform), typeof(WeaponPreviewGraphic));
            fallback.transform.SetParent(frame.transform, false);
            preview = fallback.GetComponent<WeaponPreviewGraphic>();
            Place(preview.rectTransform, Vector2.zero, Vector2.one, 0, 0, 0, 0);
            preview.rectTransform.localRotation = Quaternion.Euler(0, 0, -40);
            preview.Configure(definition.ModelIndex, AccountReliefGraphic.RarityColor(definition.Rarity));

            void Show(Texture2D texture)
            {
                if (image == null)
                {
                    return;
                }
                fit.aspectRatio = (float)texture.width / texture.height;
                image.texture = texture;
                image.enabled = true;
                if (preview != null)
                {
                    StartCoroutine(RevealWeapon(image, preview));
                }
            }
        }

        private static IEnumerator RevealWeapon(RawImage image, WeaponPreviewGraphic preview)
        {
            const float duration = 0.16f;
            for (float elapsed = 0; elapsed < duration && image != null; elapsed += Time.unscaledDeltaTime)
            {
                float alpha = Mathf.SmoothStep(0, 1, elapsed / duration);
                image.canvasRenderer.SetAlpha(alpha);
                preview.canvasRenderer.SetAlpha(1 - alpha);
                yield return null;
            }
            if (image != null)
            {
                image.canvasRenderer.SetAlpha(1);
                Destroy(preview.gameObject);
            }
        }

        private void AddWeaponSummary(RectTransform card, WeaponConfiguration definition, string title,
            string imageUrl, int? level = null)
        {
            var split = new Vector2(0.30f, 1);
            AccountReliefGraphic artwork = AddReliefGraphic(card, "Weapon artwork");
            artwork.ConfigureWeaponFrame(definition.Rarity);
            Place(artwork.rectTransform, TopLeft, split, 16, 10 - WeaponSummaryHeight, -2, -15);

            AddWeaponImage(artwork.rectTransform, definition, imageUrl);

            RectTransform details = ShopPanel(card, "Weapon details", Color.clear);
            Place(details, split, TopRight, 13, -WeaponSummaryHeight, -18, 0);
            Text heading = ShopHeading(details, "Weapon title", title, 41, relief: true);
            Place(heading.rectTransform, TopLeft, TopRight, 0, level.HasValue ? -61 : -86, level.HasValue ? -135 : 0, -7);
            if (level.HasValue)
            {
                Text tier = ShopLabel(details, "Rarity", RarityName(definition.Rarity), 22,
                    AccountReliefGraphic.RarityColor(definition.Rarity), FontStyle.Bold, TextAnchor.MiddleLeft);
                Place(tier.rectTransform, TopLeft, TopRight, 1, -89, -118, -57);
                Text levelLabel = ShopLabel(details, "Level", $"Ур. {level}", 21, SiegeUiTheme.Ink,
                    FontStyle.Bold, TextAnchor.MiddleRight);
                Place(levelLabel.rectTransform, TopRight, TopRight, -118, -89, -4, -57);
            }

            float damage = level.HasValue ? definition.CalculateDamage(level.Value) : definition.Damage;
            float interval = level.HasValue ? definition.CalculateAttackInterval(level.Value) : definition.AttackInterval;
            AddWeaponStat(details, ShopIcon.Damage, "Урон", damage.ToString("0.#", ShopCulture), 0);
            AddWeaponStat(details, ShopIcon.Hourglass, "Интервал", interval.ToString("0.##", ShopCulture) + " с", 1);

            Text abilities = ShopLabel(details, "Weapon abilities",
                $"{OffensiveAbilityName(definition)} / {DefensiveAbilityName(definition)}",
                20, SiegeUiTheme.Ink, FontStyle.Normal, TextAnchor.MiddleLeft);
            FitCardText(abilities);
            Place(abilities.rectTransform, TopLeft, TopRight, 2, -207, 0, -166);
        }

        private void AddWeaponStat(RectTransform details, ShopIcon icon, string label, string value, int column)
        {
            AccountReliefGraphic inset = AddReliefGraphic(details, label);
            inset.ConfigureInset();
            RectTransform tile = inset.rectTransform;
            Place(tile, new Vector2(column * 0.5f, 1), new Vector2((column + 1) * 0.5f, 1),
                column == 0 ? 0 : 4, -165, column == 0 ? -4 : 0, -93);
            Place(AddReliefIcon(tile, icon).rectTransform, Vector2.zero, TopLeft, 9, 10, 53, -11);
            Text caption = ShopLabel(tile, "Stat label", label, 18, SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleLeft);
            FitCardText(caption);
            Place(caption.rectTransform, TopLeft, TopRight, 57, -32, -8, -8);
            Text number = ShopLabel(tile, "Stat value", value, 28, SiegeUiTheme.Ink, FontStyle.Bold, TextAnchor.MiddleLeft);
            FitCardText(number);
            AddTextReliefShadow(number);
            Place(number.rectTransform, Vector2.zero, BottomRight, 56, 6, -8, 42);
        }

        private static void FitCardText(Text text)
        {
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 14;
            text.resizeTextMaxSize = text.fontSize;
        }

        private RectTransform CreateShopList(bool grid = false) => CreateAccountList(_shopFrame, "WeaponShopList", 108, 78, grid);

        private RectTransform CreateAccountList(RectTransform parent, string name, float top, float bottom, bool grid = false, bool catalog = false)
        {
            RectTransform area = ShopPanel(parent, name, Color.clear);
            Place(area, Vector2.zero, Vector2.one, 0, bottom, 0, -top);
            ScrollRect scroll = catalog ? area.gameObject.AddComponent<ShopScrollRect>() : area.gameObject.AddComponent<ScrollRect>();
            RectTransform viewport = ShopPanel(area, "Viewport", ShopBackgroundColor);
            viewport.GetComponent<Image>().raycastTarget = true;
            Place(viewport, Vector2.zero, Vector2.one, 0, 0, -AccountListScrollbarSpace, 0);
            viewport.gameObject.AddComponent<RectMask2D>();

            var list = new GameObject("Content", typeof(RectTransform), typeof(ContentSizeFitter));
            list.transform.SetParent(viewport, false);
            var content = list.GetComponent<RectTransform>();
            content.pivot = new Vector2(0.5f, 1);
            Place(content, TopLeft, TopRight, 0, 0, 0, 0);
            if (grid)
            {
                _shopGrid = list.AddComponent<GridLayoutGroup>();
                _shopGrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                _shopGrid.spacing = new Vector2(ShopCardGap, ShopCardGap);
                _shopGrid.padding.bottom = 4;
                FitShopGrid();
            }
            else
            {
                var layout = list.AddComponent<VerticalLayoutGroup>();
                layout.spacing = 8;
                layout.childControlWidth = true;
                layout.childControlHeight = true;
                layout.childForceExpandWidth = true;
                layout.childForceExpandHeight = false;
            }
            list.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            RectTransform track = ShopPanel(area, "Scrollbar", SiegeUiTheme.Surface);
            Place(track, BottomRight, TopRight, -11, 0, 0, 0);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            track.GetComponent<Image>().raycastTarget = true;
            bar.direction = Scrollbar.Direction.BottomToTop;
            RectTransform thumb = ShopPanel(track, "Thumb", ShopAccentColor);
            Place(thumb, Vector2.zero, Vector2.one, 0, 0, 0, 0);
            thumb.GetComponent<Image>().raycastTarget = true;
            bar.targetGraphic = thumb.GetComponent<Image>();
            bar.handleRect = thumb;
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 50;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            if (catalog)
            {
                _shopList = (ShopScrollRect)scroll;
                scroll.movementType = ScrollRect.MovementType.Elastic;
                scroll.elasticity = 0.11f;
                scroll.decelerationRate = 0.055f;
                StyleShopScroll(scroll, track, thumb);
            }
            scroll.verticalNormalizedPosition = 1;
            return content;
        }

        private void ShopState(string title, string description, string action = null, Action callback = null,
            ShopIcon icon = ShopIcon.Shop)
        {
            RectTransform state = ReliefPanel(CreateShopList(), "ShopState");
            float extraHeight = icon == ShopIcon.WeaponCase ? 34 : 0;
            state.gameObject.AddComponent<LayoutElement>().preferredHeight = (callback != null ? 250 : 164) + extraHeight;
            RectTransform badge = ReliefPanel(state, "State badge");
            Place(badge, TopLeft, TopLeft, 17, -122, 113, -24);
            Place(AddReliefIcon(badge, icon).rectTransform, Vector2.zero, Vector2.one, 7, 8, -7, -6);
            Text heading = ShopHeading(state, "StateTitle", title, 42, relief: true);
            Place(heading.rectTransform, TopLeft, TopRight, 129, -79, -22, -16);
            if (!string.IsNullOrEmpty(description))
            {
                Text detail = ShopLabel(state, "StateDescription", description, 23, SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.UpperLeft);
                FitCardText(detail);
                Place(detail.rectTransform, TopLeft, TopRight, 129, -151 - extraHeight, -22, -82);
            }
            if (callback != null)
            {
                Button button = ShopAction(state, "ShopAction", action, callback, primary: true, relief: true);
                Place(button.GetComponent<RectTransform>(), Vector2.zero, BottomRight, 24, 14, -24, 82);
            }
        }

        private void StyleShopScroll(ScrollRect scroll, RectTransform track, RectTransform thumb)
        {
            // Keep the entire gutter draggable, with a slim brass inlay over a recessed rail.
            Place(track, BottomRight, TopRight, -AccountListScrollbarSpace, 5, 0, -5);
            track.GetComponent<Image>().color = Color.clear;
            RectTransform rail = ShopPanel(track, "Rail", SiegeUiTheme.Line);
            rail.SetAsFirstSibling();
            Place(rail, Vector2.zero, Vector2.one, 10, 0, -10, 0);
            Place(thumb, Vector2.zero, Vector2.one, 7, 0, -7, 0);
            Place(ShopPanel(thumb, "Inlay", SiegeUiTheme.Ink), Vector2.zero, Vector2.one, 3, 5, -3, -5);

            ShopEdgeFade top = Edge(true);
            ShopEdgeFade bottom = Edge(false);
            scroll.onValueChanged.AddListener(UpdateEdges);
            UpdateEdges(Vector2.zero);

            ShopEdgeFade Edge(bool upper)
            {
                var edge = new GameObject(upper ? "Top fade" : "Bottom fade", typeof(RectTransform), typeof(ShopEdgeFade));
                edge.transform.SetParent(scroll.viewport, false);
                var fade = edge.GetComponent<ShopEdgeFade>();
                fade.raycastTarget = false;
                fade.color = ShopBackgroundColor;
                if (upper)
                {
                    Place(fade.rectTransform, TopLeft, TopRight, 0, -_shopEdgeHeight, 0, 0);
                }
                else
                {
                    Place(fade.rectTransform, Vector2.zero, BottomRight, 0, 0, 0, _shopEdgeHeight);
                    fade.rectTransform.localRotation = Quaternion.Euler(0, 0, 180);
                }
                return fade;
            }

            void UpdateEdges(Vector2 position)
            {
                float range = Mathf.Max(0, scroll.content.rect.height - scroll.viewport.rect.height);
                float y = Mathf.Clamp(scroll.content.anchoredPosition.y, 0, range);
                top.canvasRenderer.SetAlpha(Mathf.Clamp01(y / _shopEdgeHeight));
                bottom.canvasRenderer.SetAlpha(Mathf.Clamp01((range - y) / _shopEdgeHeight));
            }
        }

        private static RectTransform ShopPanel(Transform parent, string name, Color color)
        {
            var panel = new GameObject(name, typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(parent, false);
            Image image = panel.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return panel.GetComponent<RectTransform>();
        }

        private Text ShopLabel(Transform parent, string name, string title, int size, Color color,
            FontStyle style, TextAnchor alignment)
        {
            Text text = TextObject(parent, title, Vector2.zero, Vector2.zero, size);
            text.gameObject.name = name;
            text.color = color;
            text.fontStyle = style;
            text.alignment = alignment;
            return text;
        }

        private static RectTransform ReliefPanel(Transform parent, string name, bool highlighted = false)
        {
            AccountReliefGraphic surface = AddReliefGraphic(parent, name);
            surface.ConfigurePlate(active: highlighted);
            return surface.rectTransform;
        }

        private static RectTransform ShopPrice(Transform parent, string name, string value, int size, ShopIcon icon = ShopIcon.Prestige)
        {
            var readout = new GameObject(name + " readout", typeof(RectTransform));
            readout.transform.SetParent(parent, false);
            var rect = (RectTransform)readout.transform;
            var middleLeft = new Vector2(0, 0.5f);
            Place(AddReliefIcon(rect, icon).rectTransform, middleLeft, middleLeft, 0, -19, 38, 19);
            Text amount = ShopHeading(rect, name, value, size, relief: true);
            Place(amount.rectTransform, Vector2.zero, Vector2.one, 44, 0, 0, 0);
            return rect;
        }

        private static Text ShopHeading(Transform parent, string name, string title, int size, bool relief = false)
        {
            Text heading = relief
                ? SiegeUiTheme.ReliefHeading(parent, title, size, TextAnchor.MiddleLeft)
                : SiegeUiTheme.Heading(parent, title, size, TextAnchor.MiddleLeft);
            heading.gameObject.name = name;
            return heading;
        }

        private static void AddTextReliefShadow(Text text)
        {
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color32(25, 12, 13, 220);
            shadow.effectDistance = new Vector2(1, -2);
        }

        private Button ShopAction(Transform parent, string name, string caption, Action action, bool primary = false,
            bool relief = false)
        {
            Button button;
            if (relief)
            {
                button = ReliefButton(parent, name, action, primary: primary);
            }
            else
            {
                RectTransform panel = ShopPanel(parent, name, Color.white);
                button = panel.gameObject.AddComponent<Button>();
                var surface = panel.GetComponent<Image>();
                surface.raycastTarget = true;
                button.targetGraphic = surface;
                SiegeUiTheme.TintSelectable(button, primary ? ShopAccentColor : SiegeUiTheme.Surface,
                    primary ? SiegeUiTheme.MutedBrass : null);
                button.onClick.AddListener(() => action());
            }

            Text text = ShopLabel(button.transform, "Caption", caption, 23, primary && !relief ? ShopBackgroundColor : SiegeUiTheme.Ink,
                FontStyle.Bold, TextAnchor.MiddleCenter);
            if (relief)
            {
                AddTextReliefShadow(text);
            }
            Place(text.rectTransform, Vector2.zero, Vector2.one, 10, 4, -10, -4);
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 17;
            text.resizeTextMaxSize = 23;
            return button;
        }

        private static void Place(RectTransform rect, Vector2 min, Vector2 max,
            float left, float bottom, float right, float top)
        {
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(right, top);
        }

        internal static string FormatPrestige(long amount) => amount.ToString("N0", ShopCulture);
    }
}
#endif
