#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using VaticanDefendor.Backend;
using VaticanDefendor.Client.Presentation;
using ShopIcon = VaticanDefendor.Client.Accounts.AccountHubIcon.Symbol;

namespace VaticanDefendor.Client.Accounts
{
    public sealed partial class OnlineAccountView
    {
        [SerializeField, Min(0.1f)] private float _caseSpinSeconds = 3.2f;
        private const float CaseSlotWidth = 154f;
        private const int CaseTravel = 18;

        private static string FormatCaseOdds(CurrencyOffer offer)
        {
            static string Name(string rarity) => Enum.TryParse(rarity, true, out WeaponRarity value)
                ? RarityName(value) : rarity;

            decimal total = offer.rarityWeights.Sum(row => (decimal)row.weight);
            string odds = string.Join(", ", offer.rarityWeights.Select(row =>
                Name(row.rarity) + " — " + (100m * row.weight / total).ToString("0.##", ShopCulture) + " %"));
            string guaranteed = Name(offer.guaranteedRarity);
            return odds + $"\n{guaranteed} оружие гарантировано на {offer.pityThreshold}-м открытии, если не выпало раньше.";
        }

        internal void ShowCaseOpening(WeaponConfiguration weapon, int level, WeaponConfiguration[] pool)
        {
            ClearShop("Кейс с оружием", back: () => Run(_presenter.LoadCurrencyShop));
            StartCoroutine(SpinCase(_shopFrame, weapon, level, pool));
        }

        private IEnumerator SpinCase(RectTransform page, WeaponConfiguration weapon, int level, WeaponConfiguration[] pool)
        {
            RectTransform panel = ReliefPanel(page, "Case opening");
            var left = new Vector2(0, 0.5f);
            var right = new Vector2(1, 0.5f);
            var center = new Vector2(0.5f, 0.5f);
            Place(panel, left, right, 0, -235, 0, 153);
            RectTransform viewport = ShopPanel(panel, "Case viewport", SiegeUiTheme.Inset);
            Place(viewport, left, right, 15, -72, -15, 126);
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform strip = ShopPanel(viewport, "Case strip", Color.clear);
            Place(strip, center, center, 0, 0, 0, 0);

            // Only the surrounding cards are decorative. Slot zero is the confirmed instance.
            RectTransform winner = AddCaseSlot(strip, 0, weapon);
            int offset = Array.IndexOf(pool, weapon);
            for (int i = -CaseTravel - 4; i <= 4; i++)
            {
                if (i != 0)
                {
                    AddCaseSlot(strip, i, offset < 0 ? null : pool[(offset + i % pool.Length + pool.Length) % pool.Length]);
                }
            }

            foreach (float y in new[] { -72f, 126f })
            {
                RectTransform rule = ShopPanel(panel, "Rail", SiegeUiTheme.Line);
                Place(rule, left, right, 15, y - 1, -15, y + 1);
                RectTransform marker = ShopPanel(panel, "Pointer", ShopAccentColor);
                Place(marker, center, center, -10, y - 10, 10, y + 10);
                marker.localRotation = Quaternion.Euler(0, 0, 45);
                Place(ShopPanel(marker, "Inlay", SiegeUiTheme.Inset), Vector2.zero, Vector2.one, 5, 5, -5, -5);
            }

            RectTransform chest = AddReliefIcon(panel, ShopIcon.WeaponCase).rectTransform;
            Place(chest, center, center, -109, 136, -61, 184);
            Text label = ShopLabel(panel, "Opening", "Открываем…", 24, SiegeUiTheme.Ink,
                FontStyle.Bold, TextAnchor.MiddleLeft);
            Place(label.rectTransform, center, center, -49, 136, 124, 184);
            FitCardText(label);
            bool skip = false;
            Button button = ShopAction(panel, "Skip opening", "Пропустить", () => skip = true, relief: true);
            Place((RectTransform)button.transform, center, center, -130, -173, 130, -106);

            float duration = Mathf.Max(0.1f, _caseSpinSeconds);
            float elapsed = 0;
            while (page != null && page == _shopFrame && page.gameObject.activeInHierarchy)
            {
                if (skip || elapsed >= duration + 0.65f)
                {
                    ShowWeaponDrop(weapon, level);
                    yield break;
                }

                float remaining = 1 - Mathf.Clamp01(elapsed / duration);
                strip.anchoredPosition = Vector2.right * (CaseTravel * CaseSlotWidth * remaining * remaining * remaining);
                if (remaining == 0 && button.interactable)
                {
                    button.interactable = false;
                    label.text = weapon.Name;
                    label.color = AccountReliefGraphic.RarityColor(weapon.Rarity);
                }
                float settle = Mathf.Clamp01((elapsed - duration) / 0.24f);
                winner.localScale = Vector3.one * (1 + 0.1f * Mathf.Sin(settle * Mathf.PI * 0.75f));
                chest.localRotation = Quaternion.Euler(0, 0, 9 * remaining * Mathf.Sin(24 * elapsed));
                yield return null;
                elapsed += Time.unscaledDeltaTime;
            }
        }

        private RectTransform AddCaseSlot(RectTransform strip, int index, WeaponConfiguration definition)
        {
            float x = index * CaseSlotWidth;
            if (definition == null)
            {
                // Older servers omit the pool. Never advertise unrelated inventory items.
                RectTransform closed = AddReliefIcon(strip, ShopIcon.WeaponCase).rectTransform;
                Place(closed, Vector2.zero, Vector2.zero, x - 60, -60, x + 60, 60);
                return closed;
            }

            AccountReliefGraphic tile = AddReliefGraphic(strip, definition.Id);
            tile.ConfigureWeaponFrame(definition.Rarity);
            Place(tile.rectTransform, Vector2.zero, Vector2.zero, x - 68, -81, x + 68, 81);
            AddWeaponImage(tile.rectTransform, definition, definition.ImageUrl);
            return tile.rectTransform;
        }
    }
}
#endif
