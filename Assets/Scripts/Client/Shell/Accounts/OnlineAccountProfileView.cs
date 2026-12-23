#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Backend;
using VaticanDefendor.Client.Presentation;
using ProfileIcon = VaticanDefendor.Client.Accounts.AccountHubIcon.Symbol;

namespace VaticanDefendor.Client.Accounts
{
    public sealed partial class OnlineAccountView
    {
        private readonly List<(string WeaponId, AccountReliefGraphic Plate, Text Slot)> _loadoutRows = new();
        private Text _loadoutCount;
        private Button _saveLoadout;
        private RectTransform _profileList;

        internal void ShowHubProfile(WeaponInventory inventory, PlayerProgression progression, long? prestige, long? crystals = null)
        {
            if (_hubAccount != null)
            {
                _hubAccount.Progression = progression;
                _hubAccount.Prestige = prestige;
                _hubAccount.HasWeapons = inventory?.Loadout.Length > 0;
            }

            RectTransform page = BeginHub(HubPage.Profile);
            AddProfileHeading(page, "Профиль", crystals);
            if (_hubAccount == null)
            {
                RectTransform state = AddHubSectionState(page, "Profile", "Нужен онлайн-профиль",
                    "Профиль доступен в онлайн-игре.", ProfileIcon.Lock);
                Place(state, TopLeft, TopRight, 0, -279, 0, -115);
                return;
            }

            RectTransform content = CreateAccountList(page, "Profile content", 115, 8);
            _profileList = (RectTransform)content.GetComponentInParent<ScrollRect>().transform;
            AddProfileIdentity(content);
            AddProfileStats(content);

            RectTransform header = ShopPanel(content, "Loadout header", Color.clear);
            header.gameObject.AddComponent<LayoutElement>().preferredHeight = 76;
            Text heading = ShopHeading(header, "Loadout title", "Снаряжение", 46, relief: true);
            Place(heading.rectTransform, Vector2.zero, Vector2.one, 4, 5, -185, -4);
            RectTransform rule = ShopPanel(header, "Loadout trim", SiegeUiTheme.Line);
            Place(rule, Vector2.zero, BottomRight, 0, 0, 0, 2);

            if (inventory == null || inventory.Weapons.Length == 0)
            {
                string message = inventory == null ? "Инвентарь временно недоступен." : "В инвентаре пока нет оружия.";
                Text empty = ShopLabel(content, "Empty inventory", message, 24,
                    SiegeUiTheme.Muted, FontStyle.Normal, TextAnchor.MiddleCenter);
                empty.gameObject.AddComponent<LayoutElement>().preferredHeight = 92;
                return;
            }

            _loadoutCount = ShopLabel(header, "Loadout slots", "", 23,
                SiegeUiTheme.Muted, FontStyle.Bold, TextAnchor.MiddleRight);
            Place(_loadoutCount.rectTransform, BottomRight, TopRight, -185, 0, -6, -4);
            foreach (OwnedWeapon weapon in inventory.Weapons)
            {
                WeaponConfiguration definition = Array.Find(inventory.Configurations, item => item?.Id == weapon.ConfigurationId);
                AddLoadoutRow(content, weapon, definition);
            }

            _saveLoadout = ShopAction(page, "Save loadout", "Сохранить снаряжение",
                () => Run(_presenter.SaveLoadout, "Сохраняем снаряжение…"), primary: true, relief: true);
            Place((RectTransform)_saveLoadout.transform, Vector2.zero, BottomRight, 0, 4, 0, 73);
        }

        private void AddLoadoutRow(RectTransform parent, OwnedWeapon weapon, WeaponConfiguration definition)
        {
            Button button = ReliefButton(parent, definition.Name, () => _presenter.ToggleWeapon(weapon.InstanceId));
            button.gameObject.AddComponent<LayoutElement>().preferredHeight = WeaponSummaryHeight + 10;
            var plate = (AccountReliefGraphic)button.targetGraphic;
            AddWeaponSummary(plate.rectTransform, definition, definition.Name, definition.ImageUrl, weapon.Level);
            Text slot = ShopLabel(plate.transform, "Equipped slot", "", 22, SiegeUiTheme.Brass, FontStyle.Bold, TextAnchor.MiddleRight);
            Place(slot.rectTransform, TopRight, TopRight, -148, -58, -22, -13);
            _loadoutRows.Add((weapon.InstanceId, plate, slot));
        }

        internal void RenderLoadoutSelection(List<string> selection, bool changed)
        {
            _loadoutCount.text = $"Слоты  {selection.Count} / {OnlineAccountPresenter.MaxLoadoutSize}";
            _saveLoadout.gameObject.SetActive(changed);
            _saveLoadout.interactable = selection.Count > 0;
            _profileList.offsetMin = new Vector2(0, changed ? 85 : 8);
            foreach (var (weaponId, plate, label) in _loadoutRows)
            {
                int slot = selection.IndexOf(weaponId);
                plate.ConfigurePlate(active: slot >= 0);
                label.text = slot >= 0 ? $"Слот {slot + 1}" : "Выбрать";
                label.color = slot >= 0 ? SiegeUiTheme.Brass : SiegeUiTheme.Muted;
            }
        }

        internal void ShowSavedLoadout(WeaponInventory inventory)
        {
            _hubAccount.HasWeapons = inventory.Loadout.Length > 0;
            ShowError("Снаряжение сохранено.");
        }

        private void AddProfileHeading(RectTransform page, string title, long? crystals = null)
        {
            RectTransform crest = ReliefPanel(page, "Profile crest");
            Place(crest, TopLeft, TopLeft, 2, -86, 78, -10);
            Place(AddReliefIcon(crest, ProfileIcon.Profile).rectTransform, Vector2.zero, Vector2.one, 6, 7, -6, -5);
            Text heading = ShopHeading(page, "Profile title", title, 65, relief: true);
            Place(heading.rectTransform, TopLeft, TopRight, 92, -91, crystals.HasValue ? -180 : -10, -4);
            if (crystals is long balance)
            {
                AddWalletBadge(page, balance, crystals: true);
            }
            RectTransform rule = ShopPanel(page, "Profile trim", SiegeUiTheme.Line);
            Place(rule, TopLeft, TopRight, 0, -102, 0, -100);
        }

        private void AddProfileIdentity(RectTransform content)
        {
            Button edit = ReliefButton(content, "Profile identity", _presenter.EditProfile, active: true);
            RectTransform identity = (RectTransform)edit.transform;
            identity.gameObject.AddComponent<LayoutElement>().preferredHeight = 215;
            RectTransform art = ShopPanel(identity, "Profile artwork", SiegeUiTheme.Inset);
            Place(art, Vector2.zero, Vector2.one, 9, 12, -9, -9);
            SiegeUiTheme.AddBackdrop(art, new Rect(0, 0.56f, 1, 0.26f));
            Image shade = SiegeUiTheme.Plate(art, "Profile shade", SiegeUiTheme.WithAlpha(SiegeUiTheme.Background, 0.68f));
            Place(shade.rectTransform, Vector2.zero, Vector2.one, 0, 0, 0, 0);

            RectTransform frame = ReliefPanel(identity, "Profile avatar frame");
            Place(frame, Vector2.zero, Vector2.up, 22, 30, 175, -27);
            var badge = AddAvatarBadge(frame);
            Place(badge.Art.rectTransform, Vector2.zero, Vector2.one, 6, 7, -6, -5);
            SetAvatarBadge(badge, _hubAccount.Avatar);
            string name = _hubAccount.Profile.displayName;
            Text nickname = ShopHeading(identity, "Profile nickname", name, 62, relief: true);
            if (nickname.font != _font && !string.IsNullOrEmpty(name) &&
                Array.Exists(name.ToCharArray(), character => !char.IsWhiteSpace(character) && !nickname.font.HasCharacter(character)))
            {
                nickname.font = _font;
            }
            nickname.resizeTextMinSize = 24;
            Place(nickname.rectTransform, Vector2.zero, Vector2.one, 195, 19, -65, -15);
            Text arrow = ShopLabel(identity, "Edit indicator", "›", 52, SiegeUiTheme.Brass, FontStyle.Bold, TextAnchor.MiddleCenter);
            Place(arrow.rectTransform, BottomRight, TopRight, -65, 4, -15, 0);
        }

        private void AddProfileStats(RectTransform content)
        {
            RectTransform row = ShopPanel(content, "Profile stats", Color.clear);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 155;
            var progression = _hubAccount.Progression;
            AddProfileStat(row, 0, ProfileIcon.Level, "Уровень", progression?.currentLevel.ToString() ?? "—",
                progression == null ? null : FormatPrestige(progression.totalXp) + " опыта");
            (_profileEnergyBalance, _profileEnergyCost) = AddProfileStat(row, 1, ProfileIcon.Energy, "Энергия", "", "");
            RenderHubEnergy();
            AddProfileStat(row, 2, ProfileIcon.Prestige, "Престиж",
                _hubAccount.Prestige is long amount ? FormatPrestige(amount) : "—", null);
        }

        private (Text Metric, Text Note) AddProfileStat(RectTransform row, int column, ProfileIcon symbol, string title, string value, string detail)
        {
            RectTransform tile = ReliefPanel(row, title + " stat");
            Place(tile, new Vector2(column / 3f, 0), new Vector2((column + 1) / 3f, 1),
                column == 0 ? 0 : 4, 0, column == 2 ? 0 : -4, 0);
            Place(AddReliefIcon(tile, symbol).rectTransform, TopLeft, TopLeft, 12, -53, 52, -13);
            Text caption = ShopLabel(tile, "Stat caption", title, 23, SiegeUiTheme.Ink, FontStyle.Bold, TextAnchor.MiddleLeft);
            Place(caption.rectTransform, TopLeft, TopRight, 54, -52, -10, -12);
            Text metric = ShopHeading(tile, "Stat value", value, 39, relief: true);
            Place(metric.rectTransform, TopLeft, TopRight, 17, -111, -11, -50);
            Text note = null;
            if (detail != null)
            {
                note = ShopLabel(tile, "Stat detail", detail, 19, SiegeUiTheme.Muted,
                    FontStyle.Normal, TextAnchor.MiddleLeft);
                note.resizeTextForBestFit = true;
                note.resizeTextMinSize = 14;
                note.resizeTextMaxSize = 19;
                Place(note.rectTransform, Vector2.zero, BottomRight, 17, 12, -11, 43);
            }
            return (metric, note);
        }

        public void ShowProfileEditor(AccountProfile profile, AvatarCatalog catalog)
        {
            RectTransform page = BeginHub(HubPage.Profile, HubScreen.ProfileEditor);
            AddProfileHeading(page, "Редактирование профиля");
            Place(_status.rectTransform, Vector2.zero, BottomRight, 30, 18, -30, 94);
            _status.transform.SetAsLastSibling();

            RectTransform content = CreateAccountList(page, "Profile editor content", 115, 8);
            RectTransform form = ReliefPanel(content, "Profile editor");
            form.gameObject.AddComponent<LayoutElement>().preferredHeight = 362;
            InputField name = CredentialInput(form, "Никнейм", ProfileIcon.Profile, 18, false);
            name.characterLimit = 32;
            name.text = profile.displayName;

            RectTransform previewFrame = ReliefPanel(form, "Avatar preview");
            Place(previewFrame, TopLeft, TopLeft, 22, -278, 166, -124);
            var portrait = AddAvatarBadge(previewFrame);
            Place(portrait.Art.rectTransform, Vector2.zero, Vector2.one, 6, 7, -6, -5);
            Text title = ShopHeading(form, "Avatar title", "Аватар", 43, relief: true);
            Place(title.rectTransform, TopLeft, TopRight, 184, -163, -22, -109);
            Text preview = ShopLabel(form, "Avatar name", "", 25, SiegeUiTheme.Ink, FontStyle.Bold, TextAnchor.MiddleLeft);
            Place(preview.rectTransform, TopLeft, TopRight, 185, -199, -20, -163);

            int selected = Array.FindIndex(catalog.avatars, avatar => avatar.assetKey == profile.avatarAssetKey);
            string selectedKey = profile.avatarAssetKey;
            void UpdateAvatar()
            {
                AvatarOption option = selected >= 0 ? catalog.avatars[selected] : null;
                SetAvatarBadge(portrait, option);
                preview.text = option?.title ?? "Без аватара";
            }
            UpdateAvatar();
            Button next = ShopAction(form, "Следующий аватар", "Следующий аватар", () =>
            {
                selected = (selected + 1) % catalog.avatars.Length;
                selectedKey = catalog.avatars[selected].assetKey;
                UpdateAvatar();
            }, relief: true);
            Place((RectTransform)next.transform, TopLeft, TopRight, 184, -273, -22, -207);
            Button remove = ShopAction(form, "Убрать аватар", "Убрать аватар", () =>
            {
                selected = -1;
                selectedKey = null;
                UpdateAvatar();
            }, relief: true);
            Place((RectTransform)remove.transform, TopLeft, TopRight, 184, -347, -22, -281);

            Button save = ShopAction(content, "Сохранить профиль", "Сохранить профиль",
                () => Run(() => _presenter.SaveProfile(name.text, selectedKey)), primary: true, relief: true);
            save.gameObject.AddComponent<LayoutElement>().preferredHeight = 77;
            Button cancel = ShopAction(content, "Отмена", "Отмена", _presenter.ShowProfile, relief: true);
            cancel.gameObject.AddComponent<LayoutElement>().preferredHeight = 70;
            Button logout = ShopAction(content, "Выйти из аккаунта", "Выйти из аккаунта", _logout, relief: true);
            logout.gameObject.AddComponent<LayoutElement>().preferredHeight = 70;
        }
    }
}
#endif
