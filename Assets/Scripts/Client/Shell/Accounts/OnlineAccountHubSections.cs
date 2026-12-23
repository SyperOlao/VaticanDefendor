#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Client.Presentation;
using HubSymbol = VaticanDefendor.Client.Accounts.AccountHubIcon.Symbol;

namespace VaticanDefendor.Client.Accounts
{
    public sealed partial class OnlineAccountView
    {
        private const float RatingListTop = 231;
        private const float RatingScoreWidth = 184;
        private TMP_FontAsset _ratingPlayerFont;

        internal bool IsShowingRating => _hubPage == HubPage.Rating;
        internal bool IsShowingPrestige => _hubPage == HubPage.Prestige;

        internal void ShowHubRating(RankedPlayer[] players = null, RankedPlayer own = null,
            bool loading = false, bool failed = false)
        {
            RectTransform page = BeginHub(HubPage.Rating);
            AddRatingHeading(page);
            if (_hubAccount == null || loading || failed)
            {
                string title = loading ? "Загружаем рейтинг…" : failed
                    ? "Не удалось загрузить рейтинг"
                    : "Нужен онлайн-профиль";
                string detail = !loading && !failed ? "Рейтинг доступен в онлайн-игре." : null;
                RectTransform state = AddHubSectionState(page, "Rating", title, detail,
                    _hubAccount == null ? HubSymbol.Lock : HubSymbol.Rating, failed ? () => Run(_presenter.LoadRating, "") : null);
                Place(state, TopLeft, TopRight, 0, failed ? -382 : -301, 0, -137);
                return;
            }

            Button refresh = ShopAction(page, "Refresh rating", "Обновить", () => Run(_presenter.LoadRating, ""), relief: true);
            Place((RectTransform)refresh.transform, TopRight, TopRight, -181, -91, -AccountListScrollbarSpace, -22);

            AccountReliefGraphic standing = AddReliefGraphic(page, "Моё место");
            RectTransform personal = standing.rectTransform;
            Place(personal, TopLeft, TopRight, 0, -217, -AccountListScrollbarSpace, -133);
            bool isRanked = own != null;
            standing.ConfigureRatingRow(isRanked);
            AvatarBadge portrait = AddAvatarBadge(personal);
            Place(portrait.Art.rectTransform, Vector2.zero, Vector2.up, 15, 8, 83, -8);
            SetAvatarBadge(portrait, own?.Avatar ?? _hubAccount.Avatar);
            string nickname = IsDefaultRatingName(own?.displayName) ? _hubAccount.Profile.displayName : own.displayName;
            Text caption = ShopLabel(personal, "Standing caption", IsDefaultRatingName(nickname) ? "Вы" : nickname,
                22, SiegeUiTheme.Brass, FontStyle.Bold, TextAnchor.MiddleLeft);
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 10;
            caption.resizeTextMaxSize = 22;
            Place(caption.rectTransform, TopLeft, TopRight, 93, -38, -RatingScoreWidth, -8);
            if (isRanked)
            {
                Text rank = ShopLabel(personal, "Player standing", $"Место #{FormatPrestige(own.position)}", 29,
                    SiegeUiTheme.Ink, FontStyle.Bold, TextAnchor.MiddleLeft);
                Place(rank.rectTransform, Vector2.zero, Vector2.one, 92, 9, -RatingScoreWidth, -34);
                AddRatingScore(personal, own.score);
            }
            else
            {
                Text status = ShopLabel(personal, "Player standing", "Без места", 20, SiegeUiTheme.Muted,
                    FontStyle.Normal, TextAnchor.MiddleRight);
                Place(status.rectTransform, TopRight, TopRight, -RatingScoreWidth, -38, -20, -8);
                string hint = !string.IsNullOrEmpty(_hubAccount.Progression?.rulesetId)
                    ? "Забег зачтён. Обновите рейтинг чуть позже."
                    : "Завершите забег победой или поражением.";
                Text notice = ShopLabel(personal, "Standing hint", hint, 22, SiegeUiTheme.Muted,
                    FontStyle.Normal, TextAnchor.MiddleLeft);
                Place(notice.rectTransform, Vector2.zero, Vector2.one, 93, 8, -20, -37);
            }

            RectTransform content = CreateAccountList(page, "Leaderboard", RatingListTop, 10);
            if (players == null || players.Length == 0)
            {
                RectTransform empty = AddHubSectionState(content, "Rating", "Пока нет участников.", null, HubSymbol.Rating);
                empty.gameObject.AddComponent<LayoutElement>().preferredHeight = 164;
                return;
            }
            foreach (RankedPlayer player in players)
            {
                AddRatingEntry(content, player, player == own);
            }
        }

        private void AddRatingHeading(RectTransform page)
        {
            RectTransform crest = ReliefPanel(page, "Rating crest");
            Place(crest, TopLeft, TopLeft, 1, -104, 80, -15);
            Place(AddReliefIcon(crest, HubSymbol.Rating).rectTransform, Vector2.zero, Vector2.one, 5, 6, -5, -4);

            Text heading = ShopHeading(page, "Rating title", "Рейтинг", 60, relief: true);
            Place(heading.rectTransform, TopLeft, TopRight, 96, -78, -190, -5);
            Text subtitle = ShopLabel(page, "Page subtitle", "Опыт за завершённые забеги", 22, SiegeUiTheme.Muted,
                FontStyle.Normal, TextAnchor.MiddleLeft);
            Place(subtitle.rectTransform, TopLeft, TopRight, 97, -110, -190, -78);
            RectTransform rule = ShopPanel(page, "Rating trim", SiegeUiTheme.Line);
            Place(rule, TopLeft, TopRight, 0, -118, 0, -116);
        }

        private RectTransform AddHubSectionState(Transform parent, string section, string title, string detail, HubSymbol symbol,
            Action retry = null, string retryCaption = "Повторить")
        {
            RectTransform panel = ReliefPanel(parent, section + " status");
            RectTransform badge = ReliefPanel(panel, section + " status badge");
            Place(badge, TopLeft, TopLeft, 17, -128, 113, -24);
            Place(AddReliefIcon(badge, symbol).rectTransform, Vector2.zero, Vector2.one, 7, 8, -7, -6);
            Text heading = ShopHeading(panel, section + " status title", title, 41, relief: true);
            Place(heading.rectTransform, TopLeft, TopRight, 129, detail == null ? -133 : -79, -22, -17);
            if (detail != null)
            {
                Text message = ShopLabel(panel, "Message", detail, 23, SiegeUiTheme.Muted,
                    FontStyle.Normal, TextAnchor.UpperLeft);
                Place(message.rectTransform, TopLeft, TopRight, 129, -150, -22, -83);
            }
            if (retry != null)
            {
                Button button = ShopAction(panel, "Retry", retryCaption, retry, relief: true);
                Place((RectTransform)button.transform, Vector2.zero, BottomRight, 22, 16, -22, 82);
            }
            return panel;
        }

        private void AddRatingEntry(RectTransform content, RankedPlayer player, bool isOwn)
        {
            int medal = player.position <= 3 ? (int)player.position : 0;
            bool medalist = medal != 0;
            AccountReliefGraphic plate = AddReliefGraphic(content, "Leaderboard entry");
            plate.ConfigureRatingRow(isOwn, medal);
            RectTransform row = plate.rectTransform;
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 70;
            if (medalist)
            {
                AccountReliefGraphic badge = AddReliefGraphic(row, "Place badge");
                badge.ConfigureMedal(medal);
                Place(badge.rectTransform, Vector2.zero, Vector2.up, 19, 4, 76, -1);
            }

            Text rank = HubLabel(row, FormatPrestige(player.position), medalist ? 19 : 26,
                medalist ? new Color32(61, 36, 33, 255) : SiegeUiTheme.Muted);
            Place(rank.rectTransform, Vector2.zero, Vector2.up, 19, 4, 76, medalist ? -20 : -1);

            AvatarBadge portrait = AddAvatarBadge(row);
            Place(portrait.Art.rectTransform, Vector2.zero, Vector2.up, 84, 6, 142, -6);
            SetAvatarBadge(portrait, player.Avatar ?? (isOwn ? _hubAccount.Avatar : null));

            string name = player.displayName;
            if (isOwn && IsDefaultRatingName(name))
            {
                name = _hubAccount.Profile.displayName;
            }
            if (IsDefaultRatingName(name))
            {
                name = isOwn ? "Вы" : "Игрок #" + Guid.Parse(player.accountId).ToString("N")[^8..].ToUpperInvariant();
            }

            if (_ratingPlayerFont == null)
            {
                _ratingPlayerFont = TMP_FontAsset.CreateFontAsset(Resources.Load<Font>("SiegeUI/PressStart2P-Regular"));
            }
            TMP_Text title = CombatUIFactory.Text(row, "Player", name, Vector2.zero,
                Vector2.zero, Vector2.zero, 24, _ratingPlayerFont);
            title.color = SiegeUiTheme.Ink;
            title.richText = false;
            title.parseCtrlCharacters = false;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.enableAutoSizing = true;
            title.fontSizeMin = 16;
            title.fontSizeMax = 24;
            Place(title.rectTransform, Vector2.zero, Vector2.one, 154, 5, -RatingScoreWidth - 14, -2);
            AddRatingScore(row, player.score);
        }

        private static bool IsDefaultRatingName(string name) =>
            string.IsNullOrWhiteSpace(name) || string.Equals(name, "Player", StringComparison.OrdinalIgnoreCase);

        private void AddRatingScore(RectTransform panel, long score)
        {
            var middleRight = new Vector2(1, 0.5f);
            RectTransform divider = ShopPanel(panel, "Score divider", SiegeUiTheme.WithAlpha(SiegeUiTheme.Brass, 0.28f));
            Place(divider, middleRight, middleRight, -RatingScoreWidth, -15, -RatingScoreWidth + 2, 17);
            Text points = ShopLabel(panel, "Rating score", FormatPrestige(score), 30, SiegeUiTheme.Ink,
                FontStyle.Bold, TextAnchor.MiddleRight);
            points.resizeTextForBestFit = true;
            points.resizeTextMinSize = 10;
            points.resizeTextMaxSize = 30;
            Place(points.rectTransform, middleRight, middleRight, -RatingScoreWidth + 9, -17, -52, 20);
            Text unit = ShopLabel(panel, "Rating XP", "XP", 17, SiegeUiTheme.Brass, FontStyle.Bold, TextAnchor.MiddleRight);
            Place(unit.rectTransform, middleRight, middleRight, -47, -13, -19, 13);
        }

        internal void ShowHubPrestige(PrestigeUpgradesResponse catalog = null, bool loading = false, bool failed = false,
            bool pending = false, bool resetting = false)
        {
            RectTransform page = BeginHub(HubPage.Prestige);
            RectTransform crest = ReliefPanel(page, "Prestige crest");
            Place(crest, TopLeft, TopLeft, 2, -86, 78, -10);
            Place(AddReliefIcon(crest, HubSymbol.Prestige).rectTransform, Vector2.zero, Vector2.one, 6, 7, -6, -5);
            Text heading = ShopHeading(page, "Prestige title", "Престиж", 65, relief: true);
            Place(heading.rectTransform, TopLeft, TopRight, 92, -91, -10, -4);
            RectTransform rule = ShopPanel(page, "Prestige trim", SiegeUiTheme.Line);
            Place(rule, TopLeft, TopRight, 0, -102, 0, -100);

            if (_hubAccount == null || loading || failed)
            {
                string title = loading ? "Загружаем улучшения…" : failed
                    ? "Не удалось загрузить престиж"
                    : "Нужен онлайн-профиль";
                string detail = !loading && !failed ? "Престиж доступен в онлайн-игре." : null;
                RectTransform state = AddHubSectionState(page, "Prestige", title, detail,
                    _hubAccount == null ? HubSymbol.Lock : HubSymbol.Prestige,
                    failed ? () => Run(_presenter.LoadPrestige, "") : null);
                Place(state, TopLeft, TopRight, 0, failed ? -360 : -279, 0, -115);
                return;
            }

            Text titleLabel = ShopHeading(page, "Upgrades title", "Постоянные улучшения", 39, relief: true);
            Place(titleLabel.rectTransform, TopLeft, TopRight, 5, -164, -10, -110);
            Text note = ShopLabel(page, "Activation", "Действуют со следующего забега", 22,
                SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleLeft);
            Place(note.rectTransform, TopLeft, TopRight, 6, -201, -10, -164);

            RectTransform content = CreateAccountList(page, "Prestige upgrades", 216, 10);
            if (pending)
            {
                string purchaseStatus = catalog.pendingPurchase?.status == "REVIEW"
                    ? "Сервер проверяет покупку улучшения."
                    : "Ожидается подтверждение покупки.";
                RectTransform state = AddHubSectionState(content, "Pending prestige purchase", purchaseStatus,
                    null, HubSymbol.Prestige, () => Run(() => _presenter.ResolvePrestigePurchase(catalog.pendingPurchase), ""),
                    "Проверить покупку");
                state.gameObject.AddComponent<LayoutElement>().preferredHeight = 236;
            }
            if (resetting)
            {
                string title = catalog.pendingReset?.status == "REVIEW"
                    ? "Сервер проверяет возврат престижа."
                    : "Ожидается возврат престижа.";
                RectTransform state = AddHubSectionState(content, "Pending prestige reset", title, null, HubSymbol.Prestige,
                    () => Run(() => _presenter.ResolvePrestigeReset(catalog.pendingReset), ""), "Проверить сброс");
                state.gameObject.AddComponent<LayoutElement>().preferredHeight = 236;
            }
            if (!pending && !resetting && catalog?.resetQuote is { amount: > 0 } quote && quote.revision?.Length == 64)
            {
                Button reset = ShopAction(content, "Reset prestige", "Сбросить все улучшения",
                    () => ShowPrestigeResetConfirmation(catalog), relief: true);
                reset.gameObject.AddComponent<LayoutElement>().preferredHeight = 66;
            }
            if (catalog?.available != true || catalog.upgrades.Length == 0)
            {
                RectTransform state = AddHubSectionState(content, "Prestige empty", "Сейчас нет доступных улучшений.",
                    null, HubSymbol.Prestige);
                state.gameObject.AddComponent<LayoutElement>().preferredHeight = 164;
                return;
            }
            if (catalog.requiresReview)
            {
                RectTransform state = ReliefPanel(content, "Purchase review");
                state.gameObject.AddComponent<LayoutElement>().preferredHeight = 82;
                Place(AddReliefIcon(state, HubSymbol.Lock).rectTransform, Vector2.zero, Vector2.up, 15, 11, 69, -9);
                Text review = ShopLabel(state, "Review", "Сервер проверяет покупку улучшения.", 23, SiegeUiTheme.Ink,
                    FontStyle.Normal, TextAnchor.MiddleLeft);
                Place(review.rectTransform, Vector2.zero, Vector2.one, 83, 7, -18, -6);
            }
            foreach (PrestigeUpgrade upgrade in catalog.upgrades.Where(upgrade => upgrade != null)
                .OrderBy(upgrade => upgrade.target != "HERO"))
            {
                AddPrestigeUpgrade(content, catalog, upgrade, pending || resetting);
            }
        }

        private void ShowPrestigeResetConfirmation(PrestigeUpgradesResponse catalog)
        {
            RectTransform page = BeginHub(HubPage.Prestige, HubScreen.Detail);
            RectTransform panel = ReliefPanel(page, "Confirm prestige reset");
            Place(panel, TopLeft, TopRight, 0, -340, 0, -12);

            Text heading = ShopHeading(panel, "Reset title", "Сбросить все улучшения?", 40, relief: true);
            Place(heading.rectTransform, TopLeft, TopRight, 24, -82, -24, -12);
            string amount = FormatPrestige(catalog.resetQuote.amount);
            RectTransform price = ShopPrice(panel, "Refund amount", $"+{amount} престижа", 35);
            Place(price, TopLeft, TopRight, 24, -145, -24, -91);
            Text detail = ShopLabel(panel, "Reset detail", "Все уровни обнулятся со следующего забега.", 25,
                SiegeUiTheme.Ink, FontStyle.Normal, TextAnchor.MiddleLeft);
            Place(detail.rectTransform, TopLeft, TopRight, 24, -218, -24, -158);

            var middle = new Vector2(0.5f, 0);
            Button cancel = ShopAction(panel, "Cancel prestige reset", "Отмена", () => ShowHubPrestige(catalog), relief: true);
            Place((RectTransform)cancel.transform, Vector2.zero, middle, 24, 20, -8, 91);
            Button confirm = ShopAction(panel, "Confirm prestige reset", "Сбросить",
                () => Run(() => _presenter.ResolvePrestigeReset(null, catalog.resetQuote), "Возвращаем престиж…"),
                primary: true, relief: true);
            Place((RectTransform)confirm.transform, middle, BottomRight, 8, 20, -24, 91);
        }

        private void AddPrestigeUpgrade(RectTransform content, PrestigeUpgradesResponse catalog, PrestigeUpgrade upgrade,
            bool pending)
        {
            RectTransform row = ReliefPanel(content, upgrade.code);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 158;
            var (owner, emblem) = upgrade.target switch
            {
                "HERO" => ("героя", HubSymbol.Profile),
                "ARCHER" => ("башни", HubSymbol.Tower),
                "WALL" => ("стены", HubSymbol.Wall),
                _ => ("", HubSymbol.Level)
            };
            var (stat, icon) = upgrade.stat switch
            {
                "MOVE_SPEED" => ("Скорость", HubSymbol.Energy),
                "ATTACK_SPEED" => ("Скорость атаки", HubSymbol.Hourglass),
                "HEALTH" => ("Здоровье", HubSymbol.Health),
                "ATTACK_DAMAGE" => ("Урон", HubSymbol.Damage),
                _ => ("Бонус", HubSymbol.Level)
            };

            AccountReliefGraphic socket = AddReliefGraphic(row, "Stat frame");
            socket.ConfigureInset();
            Place(socket.rectTransform, TopLeft, TopLeft, 16, -128, 120, -24);
            Place(AddReliefIcon(socket.transform, icon).rectTransform, Vector2.zero, Vector2.one, 11, 12, -11, -11);
            RectTransform badge = ReliefPanel(row, "Target");
            Place(badge, TopLeft, TopLeft, 77, -144, 130, -90);
            Place(AddReliefIcon(badge, emblem).rectTransform, Vector2.zero, Vector2.one, 4, 6, -4, -4);

            Text title = ShopHeading(row, "Upgrade", $"{stat} {owner}", 34, relief: true);
            Place(title.rectTransform, TopLeft, TopRight, 143, -59, -156, -9);
            string current = FormatBonus(catalog.bonuses?.upgrades?.FirstOrDefault(bonus => bonus?.code == upgrade.code)?.modifierValue);
            var next = upgrade.nextLevel;
            bool canBuyLevel = !upgrade.requiresReview && next is { level: > 0, cost: > 0 };
            Text level = ShopLabel(row, "Owned level", $"Ур. {upgrade.currentLevel}/{upgrade.maxLevel}", 20,
                SiegeUiTheme.Muted, FontStyle.Bold, TextAnchor.MiddleLeft);
            Place(level.rectTransform, TopLeft, TopLeft, 144, -94, 247, -60);
            RectTransform progress = ShopPanel(row, "Progress", Color.clear);
            Place(progress, TopLeft, TopRight, 244, -86, -219, -68);
            for (int i = 0; i < upgrade.maxLevel; i++)
            {
                var cell = ShopPanel(progress, "Level", SiegeUiTheme.Inset);
                Place(cell, new Vector2((float)i / upgrade.maxLevel, 0), new Vector2((float)(i + 1) / upgrade.maxLevel, 1),
                    0, 0, -4, 0);
                if (i < upgrade.currentLevel)
                {
                    Place(ShopPanel(cell, "Owned", SiegeUiTheme.Brass), Vector2.zero, Vector2.one, 2, 2, -2, -2);
                }
            }

            string bonus = current ?? "0%";
            if (canBuyLevel)
            {
                bonus += "  →  " + (FormatBonus(next.modifierValue) ?? $"ур. {next.level}");
            }
            Text preview = ShopLabel(row, "Bonus", bonus, 26, new Color32(165, 226, 172, 255),
                FontStyle.Bold, TextAnchor.MiddleLeft);
            FitCardText(preview);
            Place(preview.rectTransform, TopLeft, TopRight, 143, -138, -213, -95);

            if (!canBuyLevel)
            {
                string state = upgrade.requiresReview ? "На проверке" : "Максимум";
                Text caption = ShopLabel(row, "Upgrade state", state, 22, SiegeUiTheme.Brass,
                    FontStyle.Bold, TextAnchor.MiddleRight);
                Place(caption.rectTransform, BottomRight, BottomRight, -208, 16, -21, 86);
                return;
            }

            bool affordable = _hubAccount.Prestige >= next.cost;
            RectTransform price = ShopPrice(row, "Next level cost", FormatPrestige(next.cost), 31);
            Place(price, TopRight, TopRight, -149, -69, -15, -12);
            Button buy = ShopAction(row, "Buy prestige level", affordable ? "Улучшить" : "Не хватает",
                () => Run(() => _presenter.BuyPrestige(catalog.rulesetId, upgrade), "Покупаем улучшение…"),
                primary: affordable && !pending, relief: true);
            buy.interactable = affordable && !pending;
            Place((RectTransform)buy.transform, BottomRight, BottomRight, -205, 16, -17, 81);
        }

        private static string FormatBonus(string value) =>
            decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal modifier)
                && modifier > 0 ? "+" + (100 * modifier).ToString("0.######", ShopCulture) + "%" : null;

    }
}
#endif
