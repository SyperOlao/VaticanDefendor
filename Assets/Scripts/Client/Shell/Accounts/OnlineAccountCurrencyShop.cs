#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEngine;
using VaticanDefendor.Backend;

namespace VaticanDefendor.Client.Accounts
{
    internal sealed partial class OnlineAccountPresenter
    {
        private CurrencyShop _currencyShop;
        private long _gemBalance;
        private long _gemRevision;

        private static CurrencyShop ReadCurrencyCatalog(string json)
        {
            var catalog = JsonUtility.FromJson<CurrencyShop>(json);
            if (catalog?.offers == null || catalog.offers.Any(offer => offer == null ||
                !Guid.TryParse(offer.caseId, out _) || offer.quantity <= 0 ||
                offer.kind is not ("gems" or "energy" or "prestige" or "weapon") ||
                (offer.kind == "gems" ? offer.price != 0 : offer.price <= 0)))
            {
                throw new InvalidDataException("Сервер вернул некорректный каталог валюты.");
            }
            return catalog;
        }

        public void ConfirmCurrency(CurrencyOffer offer)
        {
            if (!bPurchasing && _pending == null && _currencyShop.offers.Contains(offer) && _gemBalance >= offer.price)
            {
                _view.ShowCurrencyConfirmation(offer, _gemBalance);
            }
        }

        public Task BuyCurrency(CurrencyOffer offer)
        {
            if (offer.kind == "energy" || offer.kind == "prestige")
            {
                if (_currencyShop?.offers.Contains(offer) != true || _gemBalance < offer.price ||
                    offer.kind == "energy" && _lastEnergy.Energy == null)
                {
                    throw new InvalidOperationException("Недостаточно кристаллов.");
                }
                AccountOperationKind Kind = AccountOperationKind.Exchange;
                if (offer.kind == "energy")
                {
                    Kind = AccountOperationKind.Energy;
                }
                return EnqueueAccountOperation(new AccountOperation
                {
                    Kind = Kind, OfferIdentity = offer.caseId, Price = offer.price, Quantity = offer.quantity
                });
            }
            if (HasAccountOperations || bPurchasing || _pending != null || _currencyShop?.offers.Contains(offer) != true || _gemBalance < offer.price)
            {
                throw new InvalidOperationException("Данные магазина изменились. Проверьте предложение.");
            }
            return StartPurchase(new PendingOrder { caseId = offer.caseId });
        }

        private async Task SendCurrencyPurchase()
        {
            // Replaying the same POST also recovers the opening ID after a lost response.
            PendingOrder order = _pending;
            CaseOpening result;
            try
            {
                if (!Guid.TryParse(order.caseId, out Guid caseId))
                {
                    throw new InvalidDataException("Не удалось прочитать журнал покупки.");
                }
                var request = new OpenCaseRequest { requestKey = order.operationId, paymentMode = "WALLET" };
                result = JsonUtility.FromJson<CaseOpening>(await _account.RequestAsync(HttpMethod.Post,
                    $"/v1/cases/{caseId:D}/open", JsonUtility.ToJson(request), _cancel));
                if (!Guid.TryParse(result?.openingId, out Guid openingId))
                {
                    throw new InvalidDataException("Не удалось подтвердить номер покупки.");
                }
                bool Matches(CaseOpening receipt) => receipt != null && receipt.requestKey == order.operationId &&
                    receipt.caseId == order.caseId && receipt.paymentMode == "WALLET" &&
                    receipt.openingId == openingId.ToString("D");
                result = await PollPurchase(result, $"/v1/case-openings/{openingId:D}",
                    receipt => Matches(receipt) && receipt.status is "FUNDING" or "PENDING");
                _cancel.ThrowIfCancellationRequested();
                if (_pending != order || !Matches(result) || result.status is not ("COMPLETED" or "REJECTED"))
                {
                    throw new InvalidDataException("Сервер ещё не подтвердил покупку.");
                }
                if (result.status == "COMPLETED" && (result.paymentReceipt?.outcome != "APPLIED" ||
                    result.lines?.Length != 1 || result.lines[0]?.status != "COMPLETED" || result.lines[0].receipt == null))
                {
                    throw new InvalidDataException("Не удалось подтвердить награду.");
                }
            }
            catch (Exception) when (!_cancel.IsCancellationRequested)
            {
                _view.ShowPurchasePending();
                _view.ShowError("При повторной проверке второго списания не будет.");
                return;
            }

            ClearPending();
            _walletAvailable = false;
            if (result.status == "REJECTED")
            {
                try
                {
                    await LoadCurrencyShop();
                }
                catch (Exception) when (!_cancel.IsCancellationRequested)
                {
                    _view.ShowShopLoading(currency: true);
                    _view.ShowError("Покупка отклонена. Повторим загрузку магазина автоматически.");
                    return;
                }
                _view.ShowError(result.paymentReceipt?.code switch
                {
                    "InsufficientFunds" => "Недостаточно кристаллов.",
                    "PurchasePending" => "Предыдущая покупка ещё обрабатывается.",
                    "EnergyRulesUnavailable" => "Покупка энергии временно недоступна.",
                    _ => "Предложение больше недоступно."
                });
                return;
            }

            CaseReward reward = result.lines[0];
            try
            {
                if (reward.rewardType == "WEAPON")
                {
                    RequiredInventoryRevision = Math.Max(RequiredInventoryRevision, reward.receipt.inventoryRevision);
                    GrantedWeaponInstanceId = reward.receipt.weaponInstanceIds.Single();
                    await LoadWeapons(_cancel);
                    await LoadShopWallet(_cancel);
                    OwnedWeapon weapon = _weapons.Weapons.Single(item => item.InstanceId == GrantedWeaponInstanceId);
                    WeaponConfiguration granted = _weapons.Configurations.Single(w => w.Id == weapon.ConfigurationId);
                    string[] ids = result.result?.weaponPool ?? Array.Empty<string>();
                    WeaponConfiguration[] pool = _weapons.Configurations
                        .Where(item => item != null && ids.Contains(item.Id)).ToArray();
                    _view.ShowCaseOpening(granted, weapon.Level, pool);
                }
                else
                {
                    if (reward.rewardType == "ENERGY")
                    {
                        ApplyEnergyGrant(reward.receipt);
                    }
                    await LoadCurrencyShop();
                    _view.ShowCurrencyGrant(reward);
                }
            }
            catch (Exception) when (!_cancel.IsCancellationRequested)
            {
                _view.ShowShopLoading(currency: true);
                _view.ShowError("Покупка подтверждена. Повторим загрузку данных автоматически.");
            }
        }

        private void ApplyEnergyGrant(CaseGrant receipt)
        {
            if (receipt.accountId != _profile.accountId || receipt.maxEnergy < 1 || receipt.stateVersion < 1)
            {
                throw new InvalidDataException("Сервер не подтвердил энергию.");
            }
            if (_lastEnergy.Energy == null || receipt.stateVersion >= _lastEnergy.Energy.stateVersion)
            {
                var energy = new PlayerEnergy
                {
                    accountId = receipt.accountId, currentEnergy = receipt.currentEnergy,
                    maxEnergy = receipt.maxEnergy, runCost = receipt.runCost, stateVersion = receipt.stateVersion
                };
                _lastEnergy = (energy, Time.realtimeSinceStartupAsDouble);
                _view.UpdateShopEnergy(energy, _lastEnergy.ReceivedAt);
            }
        }
    }
}
#endif
