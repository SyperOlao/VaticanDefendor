#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using VaticanDefendor.Backend;

namespace VaticanDefendor.Client.Accounts
{
    internal sealed partial class OnlineAccountPresenter
    {
        private enum AccountOperationKind { Weapon, Prestige, Energy, Exchange, Profile, Loadout }

        [Serializable]
        private sealed class AccountOperation
        {
            public string Identity;
            public AccountOperationKind Kind;
            public string OfferIdentity;
            public string Version;
            public long Price;
            public long Quantity;
            public WeaponConfiguration Weapon;
            public string DisplayName;
            public string Avatar;
            public string[] Selection;
            public int Level;
            public int ExpectedRevision;
            public int MinimumInventoryRevision;
            public int PurchasedCountBefore;
            public bool Sent;
            public bool Prepared;
            public bool Settled;
            public bool Rejected;
            public bool RequiresReview;
            public string GrantedIdentity;
        }

        [Serializable]
        private sealed class AccountOperationJournal
        {
            public string AccountIdentity;
            public AccountProfile Profile;
            public WeaponInventory Weapons;
            public PlayerEnergy Energy;
            public PrestigeUpgradesResponse Prestige;
            public long PrestigeBalance;
            public long CrystalBalance;
            public long PrestigeRevision;
            public long CrystalRevision;
            public bool NeedsFullRefresh;
            public bool ReviewSynchronized;
            public bool ReviewPaused;
            public List<AccountOperation> Operations = new();
        }

        private AccountOperationJournal OperationJournal;
        private PrestigeUpgradesResponse PrestigeCatalog;
        private CancellationTokenSource OperationCancellation;
        private Task OperationWorker;
        private bool StartAfterSynchronization;
        private bool HasAccountOperations => OperationJournal?.Operations.Count > 0;
        private bool HasReviewOperation => HasAccountOperations &&
            (OperationJournal.ReviewPaused || OperationJournal.Operations.Any(Operation => Operation.RequiresReview));
        private int WeaponCatalogRevision;
        private int LoadedWeaponCatalogRevision;
        internal int PendingOfferCount(string OfferIdentity)
        {
            if (!HasAccountOperations)
            {
                return 0;
            }
            return OperationJournal.Operations.Count(Operation => Operation.Kind == AccountOperationKind.Weapon &&
                !Operation.Rejected && !Operation.RequiresReview && Operation.OfferIdentity == OfferIdentity);
        }
        private string OperationPath => Path.Combine(Application.persistentDataPath,
            "account-operations-" + _profile.accountId + ".json");

        private static T CopyAccountValue<T>(T Value) where T : class
        {
            if (Value == null)
            {
                return null;
            }
            return JsonUtility.FromJson<T>(JsonUtility.ToJson(Value));
        }

        private void SaveAccountOperations()
        {
            string Path = OperationPath;
            string TemporaryPath = Path + ".tmp";
            File.WriteAllText(TemporaryPath, JsonUtility.ToJson(OperationJournal));
            if (File.Exists(Path))
            {
                File.Replace(TemporaryPath, Path, Path + ".bak");
            }
            else
            {
                File.Move(TemporaryPath, Path);
            }
        }

        private void RestoreAccountOperations(WalletSnapshot Wallet, PlayerEnergy Energy)
        {
            if (OperationJournal != null || !File.Exists(OperationPath))
            {
                return;
            }
            OperationJournal = JsonUtility.FromJson<AccountOperationJournal>(File.ReadAllText(OperationPath));
            if (OperationJournal?.AccountIdentity != _profile.accountId || OperationJournal.Operations == null)
            {
                throw new InvalidDataException("Invalid account operation journal.");
            }
            if (HasAccountOperations)
            {
                OperationJournal.ReviewPaused = HasReviewOperation;
                AccountOperation Pending = OperationJournal.Operations.FirstOrDefault(Operation => Operation.Sent && !Operation.Rejected);
                bool PreservePending = Pending != null && !HasReviewOperation;
                if (!PreservePending || Pending.Kind != AccountOperationKind.Profile)
                {
                    OperationJournal.Profile = CopyAccountValue(_profile);
                }
                if (_weapons != null && (!PreservePending ||
                    Pending.Kind != AccountOperationKind.Weapon && Pending.Kind != AccountOperationKind.Loadout))
                {
                    OperationJournal.Weapons = CopyAccountValue(_weapons);
                }
                if (Energy != null && (!PreservePending || Pending.Kind != AccountOperationKind.Energy))
                {
                    OperationJournal.Energy = CopyAccountValue(Energy);
                }
                if (Wallet != null)
                {
                    if (!PreservePending || Pending.Kind != AccountOperationKind.Weapon &&
                        Pending.Kind != AccountOperationKind.Prestige && Pending.Kind != AccountOperationKind.Exchange)
                    {
                        OperationJournal.PrestigeBalance = Wallet.balance;
                        OperationJournal.PrestigeRevision = Wallet.revision;
                    }
                    CurrencyBalance Crystals = Wallet.balances?.FirstOrDefault(Balance => Balance.currencyId == "GEMS");
                    if (Crystals != null && (!PreservePending ||
                        Pending.Kind != AccountOperationKind.Energy && Pending.Kind != AccountOperationKind.Exchange))
                    {
                        OperationJournal.CrystalBalance = Crystals.balance;
                        OperationJournal.CrystalRevision = Crystals.revision;
                    }
                }
                OperationJournal.NeedsFullRefresh = true;
                OperationJournal.ReviewSynchronized = false;
                SaveAccountOperations();
                ProjectAccountOperations();
                BeginAccountSynchronization();
            }
        }

        private Task EnqueueAccountOperation(AccountOperation Operation)
        {
            if (HasReviewOperation)
            {
                throw new InvalidOperationException("Покупка требует проверки сервером. Уточните её результат в магазине.");
            }
            if (_pending != null || bPurchasing || _buyingPrestige || File.Exists(PrestigeJournal) ||
                File.Exists(PrestigeResetJournal))
            {
                throw new InvalidOperationException("Сначала завершите предыдущую операцию аккаунта.");
            }
            if (!HasAccountOperations)
            {
                OperationJournal = new AccountOperationJournal
                {
                    AccountIdentity = _profile.accountId, Profile = CopyAccountValue(_profile),
                    Weapons = CopyAccountValue(_weapons), Energy = CopyAccountValue(_lastEnergy.Energy),
                    Prestige = CopyAccountValue(PrestigeCatalog), PrestigeBalance = WalletBalance,
                    CrystalBalance = _gemBalance, PrestigeRevision = WalletRevision, CrystalRevision = _gemRevision
                };
            }
            Operation.Identity = Guid.NewGuid().ToString("D");
            OperationJournal.Operations.Add(Operation);
            try
            {
                SaveAccountOperations();
            }
            catch
            {
                OperationJournal.Operations.Remove(Operation);
                throw;
            }
            ProjectAccountOperations();
            RefreshAccountProjection();
            BeginAccountSynchronization();
            return Task.CompletedTask;
        }

        private List<AccountOperation> ProjectAccountOperations(bool DiscardInvalid = false)
        {
            AccountOperationJournal Journal = OperationJournal;
            bool bHasDraftSelection = _weapons != null && !_selection.SequenceEqual(_weapons.Loadout);
            string[] DraftSelection = _selection.ToArray();
            _profile = CopyAccountValue(Journal.Profile);
            _weapons = CopyAccountValue(Journal.Weapons);
            _lastEnergy = (CopyAccountValue(Journal.Energy), Time.realtimeSinceStartupAsDouble);
            PrestigeCatalog = CopyAccountValue(Journal.Prestige);
            WalletBalance = Journal.PrestigeBalance;
            _gemBalance = Journal.CrystalBalance;
            WalletRevision = Journal.PrestigeRevision;
            _gemRevision = Journal.CrystalRevision;
            List<AccountOperation> InvalidOperations = new();
            foreach (AccountOperation Operation in Journal.Operations)
            {
                if (HasReviewOperation)
                {
                    break;
                }
                if (Operation.Rejected)
                {
                    continue;
                }
                if (!ApplyAccountProjection(Operation) && !Operation.Sent)
                {
                    InvalidOperations.Add(Operation);
                }
            }
            if (DiscardInvalid)
            {
                foreach (AccountOperation Invalid in InvalidOperations)
                {
                    Journal.Operations.Remove(Invalid);
                }
            }
            _selection.Clear();
            if (_weapons != null)
            {
                _selection.AddRange(_weapons.Loadout);
                if (bHasDraftSelection)
                {
                    _selection.Clear();
                    _selection.AddRange(DraftSelection.Where(Identity =>
                        _weapons.Weapons.Any(Weapon => Weapon.InstanceId == Identity)));
                }
            }
            return InvalidOperations;
        }

        private bool ApplyAccountProjection(AccountOperation Operation)
        {
            switch (Operation.Kind)
            {
                case AccountOperationKind.Weapon:
                    if (WalletBalance < Operation.Price || _weapons == null)
                    {
                        return false;
                    }
                    WalletBalance -= Operation.Price;
                    _weapons.Configurations = _weapons.Configurations.Where(Definition => Definition.Id != Operation.Weapon.Id)
                        .Append(CopyAccountValue(Operation.Weapon)).ToArray();
                    string WeaponIdentity = Operation.GrantedIdentity;
                    if (string.IsNullOrEmpty(WeaponIdentity))
                    {
                        WeaponIdentity = "pending-" + Operation.Identity;
                    }
                    _weapons.Weapons = _weapons.Weapons.Append(new OwnedWeapon
                    {
                        InstanceId = WeaponIdentity, ConfigurationId = Operation.Weapon.Id, Level = 1
                    }).ToArray();
                    break;
                case AccountOperationKind.Prestige:
                    PrestigeUpgrade Upgrade = PrestigeCatalog?.upgrades.FirstOrDefault(Item => Item.code == Operation.OfferIdentity);
                    if (WalletBalance < Operation.Price || Upgrade == null || Upgrade.currentLevel != Operation.Level ||
                        Upgrade.nextLevel?.cost != Operation.Price)
                    {
                        return false;
                    }
                    WalletBalance -= Operation.Price;
                    string Bonus = Upgrade.nextLevel.modifierValue;
                    Upgrade.currentLevel++;
                    Upgrade.nextLevel = Upgrade.levels.FirstOrDefault(Item => Item.level == Upgrade.currentLevel + 1);
                    PrestigeCatalog.bonuses.upgrades = PrestigeCatalog.bonuses.upgrades
                        .Where(Item => Item.code != Upgrade.code).Append(new PurchasedPrestigeBonus
                        { code = Upgrade.code, modifierValue = Bonus }).ToArray();
                    break;
                case AccountOperationKind.Energy:
                case AccountOperationKind.Exchange:
                    if (_gemBalance < Operation.Price || Operation.Kind == AccountOperationKind.Energy && _lastEnergy.Energy == null)
                    {
                        return false;
                    }
                    _gemBalance -= Operation.Price;
                    if (Operation.Kind == AccountOperationKind.Energy)
                    {
                        _lastEnergy.Energy.currentEnergy = checked(_lastEnergy.Energy.currentEnergy + Operation.Quantity);
                    }
                    else
                    {
                        WalletBalance = checked(WalletBalance + Operation.Quantity);
                    }
                    break;
                case AccountOperationKind.Profile:
                    _profile.displayName = Operation.DisplayName;
                    _profile.avatarAssetKey = Operation.Avatar;
                    break;
                case AccountOperationKind.Loadout:
                    if (_weapons == null || !Operation.Selection.All(Identity =>
                        _weapons.Weapons.Any(Weapon => Weapon.InstanceId == Identity)))
                    {
                        return false;
                    }
                    _weapons.Loadout = Operation.Selection.ToArray();
                    break;
            }
            return true;
        }

        private void RefreshAccountProjection()
        {
            _view.UpdateHubProfile(_profile, Array.Find(_avatars.avatars, Avatar => Avatar.assetKey == _profile.avatarAssetKey));
            _view.UpdateHubPrestige(WalletBalance);
            if (_lastEnergy.Energy != null)
            {
                _view.UpdateShopEnergy(_lastEnergy.Energy, _lastEnergy.ReceivedAt);
            }
            _view.RefreshOptimisticAccount(_weapons, _progression, WalletBalance, _gemBalance,
                PrestigeCatalog, _catalog, _currencyShop);
        }

        private void BeginAccountSynchronization()
        {
            if (OperationWorker != null && !OperationWorker.IsCompleted)
            {
                return;
            }
            if (HasReviewOperation)
            {
                OperationJournal.ReviewSynchronized = false;
            }
            OperationCancellation?.Dispose();
            OperationCancellation = CancellationTokenSource.CreateLinkedTokenSource(_cancel);
            OperationWorker = SynchronizeAccountOperations(OperationJournal, OperationCancellation.Token);
        }

        private async Task SynchronizeAccountOperations(AccountOperationJournal Journal, CancellationToken Cancel)
        {
            while (OperationJournal == Journal && Journal.Operations.Count > 0 && !Cancel.IsCancellationRequested)
            {
                AccountOperation Operation = Journal.Operations[0];
                try
                {
                    if (!Operation.Sent)
                    {
                        ProjectAccountOperations();
                        Operation.ExpectedRevision = Journal.Weapons?.Revision ?? 0;
                        Operation.Sent = true;
                        SaveAccountOperations();
                    }
                    if (!Operation.Settled)
                    {
                        await ExecuteAccountOperation(Operation, Journal, Cancel);
                        Cancel.ThrowIfCancellationRequested();
                        if (Operation.RequiresReview)
                        {
                            CancelPendingStart();
                            Journal.ReviewPaused = true;
                            Journal.ReviewSynchronized = false;
                            SaveAccountOperations();
                            ProjectAccountOperations();
                            RefreshAccountProjection();
                            _view.ShowError("Покупка требует проверки сервером. Результат можно уточнить в магазине.");
                            await RefreshReviewedAccount(Operation, Journal, Cancel);
                            return;
                        }
                        if (!Operation.Settled)
                        {
                            await Task.Delay(1500, Cancel);
                            continue;
                        }
                        SaveAccountOperations();
                    }
                    AccountOperationJournal Confirmed = CopyAccountValue(Journal);
                    await RefreshConfirmedAccount(Operation, Confirmed, Cancel);
                    Cancel.ThrowIfCancellationRequested();
                    MergeConfirmedAccount(Operation, Confirmed, Journal, Journal.NeedsFullRefresh || Journal.ReviewPaused);
                    Journal.NeedsFullRefresh = false;
                    Journal.ReviewSynchronized = false;
                    Journal.ReviewPaused = false;
                    Cancel.ThrowIfCancellationRequested();
                    Journal.Operations.RemoveAt(0);
                    List<AccountOperation> InvalidOperations = ProjectAccountOperations(true);
                    SaveAccountOperations();
                    if (Operation.Kind == AccountOperationKind.Weapon)
                    {
                        if (!Operation.Rejected && _catalog != null)
                        {
                            ShopOffer Offer = _catalog.offers.FirstOrDefault(Item => Item.id == Operation.OfferIdentity);
                            if (Offer != null)
                            {
                                Offer.purchasedCount = Math.Max(Offer.purchasedCount, Operation.PurchasedCountBefore + 1);
                            }
                        }
                        WeaponCatalogRevision++;
                        _displayedCatalog = null;
                        _view.InvalidateWeaponCatalog();
                    }
                    RefreshAccountProjection();
                    if (Operation.Rejected || InvalidOperations.Count > 0)
                    {
                        StartAfterSynchronization = false;
                        _view.ShowError("Операция отклонена. Данные аккаунта обновлены.");
                    }
                }
                catch (OperationCanceledException) when (Cancel.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception Error)
                {
                    Debug.LogWarning("Account synchronization deferred: " + Error.GetType().Name);
                    try
                    {
                        double RetrySeconds = 5;
                        if (Error is BackendApiException Failure && Failure.RetryAfter.HasValue)
                        {
                            RetrySeconds = Math.Max(RetrySeconds, Failure.RetryAfter.Value.TotalSeconds);
                        }
                        await Task.Delay(TimeSpan.FromSeconds(RetrySeconds), Cancel);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }
            if (OperationJournal == Journal && StartAfterSynchronization && !Cancel.IsCancellationRequested)
            {
                StartAfterSynchronization = false;
                StartRun();
            }
        }

        public void CancelPendingStart()
        {
            StartAfterSynchronization = false;
        }

        private async Task RefreshReviewedAccount(AccountOperation Operation, AccountOperationJournal Journal, CancellationToken Cancel)
        {
            while (OperationJournal == Journal && !Cancel.IsCancellationRequested)
            {
                try
                {
                    AccountOperationJournal Confirmed = CopyAccountValue(Journal);
                    Confirmed.NeedsFullRefresh = true;
                    await RefreshConfirmedAccount(Operation, Confirmed, Cancel);
                    Cancel.ThrowIfCancellationRequested();
                    MergeConfirmedAccount(Operation, Confirmed, Journal, true);
                    Journal.NeedsFullRefresh = false;
                    Journal.ReviewSynchronized = true;
                    SaveAccountOperations();
                    ProjectAccountOperations();
                    RefreshAccountProjection();
                    return;
                }
                catch (OperationCanceledException) when (Cancel.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception Error)
                {
                    Debug.LogWarning("Reviewed account refresh deferred: " + Error.GetType().Name);
                    await Task.Delay(5000, Cancel);
                }
            }
        }

        private static void MergeConfirmedAccount(AccountOperation Operation, AccountOperationJournal Confirmed,
            AccountOperationJournal Journal, bool RefreshAll)
        {
            if (RefreshAll || Operation.Kind == AccountOperationKind.Profile)
            {
                Journal.Profile = Confirmed.Profile;
            }
            if (RefreshAll || Operation.Kind == AccountOperationKind.Weapon || Operation.Kind == AccountOperationKind.Loadout)
            {
                Journal.Weapons = Confirmed.Weapons;
            }
            if (RefreshAll || Operation.Kind == AccountOperationKind.Energy)
            {
                Journal.Energy = Confirmed.Energy;
            }
            if (Operation.Kind == AccountOperationKind.Prestige || RefreshAll && Confirmed.Prestige?.upgrades != null)
            {
                Journal.Prestige = Confirmed.Prestige;
            }
            if (RefreshAll || Operation.Kind != AccountOperationKind.Profile && Operation.Kind != AccountOperationKind.Loadout)
            {
                Journal.PrestigeBalance = Confirmed.PrestigeBalance;
                Journal.CrystalBalance = Confirmed.CrystalBalance;
                Journal.PrestigeRevision = Confirmed.PrestigeRevision;
                Journal.CrystalRevision = Confirmed.CrystalRevision;
            }
        }

        private async Task ExecuteAccountOperation(AccountOperation Operation, AccountOperationJournal Journal, CancellationToken Cancel)
        {
            switch (Operation.Kind)
            {
                case AccountOperationKind.Weapon:
                    PurchaseReceipt Purchase;
                    try
                    {
                        Purchase = await AccountRequest<PurchaseReceipt>(HttpMethod.Post, "/v1/purchases",
                            new PurchaseRequest { operationId = Operation.Identity, offerId = Operation.OfferIdentity,
                                catalogVersion = Operation.Version }, Cancel);
                    }
                    catch (BackendApiException Error) when (Error.PurchaseResult?.status == "Rejected")
                    {
                        Purchase = Error.PurchaseResult;
                    }
                    if (Purchase.operationId != Operation.Identity || Purchase.offerId != Operation.OfferIdentity)
                    {
                        throw new InvalidDataException("Purchase identity mismatch.");
                    }
                    if (Purchase.status == "Completed")
                    {
                        if (Purchase.grantedWeaponInstanceIds?.Length != 1 || Purchase.chargedAmount != Operation.Price ||
                            Purchase.currencyId != "PRESTIGE")
                        {
                            throw new InvalidDataException("Invalid weapon purchase receipt.");
                        }
                        Operation.GrantedIdentity = Purchase.grantedWeaponInstanceIds[0];
                        Operation.MinimumInventoryRevision = Purchase.inventoryRevision;
                        foreach (AccountOperation Pending in Journal.Operations.Where(Item => Item.Selection != null))
                        {
                            Pending.Selection = Pending.Selection.Select(Identity => ReplaceWeaponIdentity(Identity, Operation)).ToArray();
                        }
                        for (int SelectionIndex = 0; SelectionIndex < _selection.Count; SelectionIndex++)
                        {
                            _selection[SelectionIndex] = ReplaceWeaponIdentity(_selection[SelectionIndex], Operation);
                        }
                    }
                    Operation.Rejected = Purchase.status == "Rejected";
                    Operation.RequiresReview = Purchase.status == "Review";
                    Operation.Settled = Operation.Rejected || Purchase.status == "Completed";
                    break;
                case AccountOperationKind.Prestige:
                    PrestigePurchase Upgrade;
                    try
                    {
                        Upgrade = await AccountRequest<PrestigePurchase>(HttpMethod.Post, PrestigePurchasesPath,
                            new PrestigePurchaseRequest { requestKey = Operation.Identity, rulesetId = Operation.Version,
                                code = Operation.OfferIdentity, expectedLevel = Operation.Level }, Cancel);
                    }
                    catch (BackendApiException Error) when (Error.ErrorCode == "PrestigePurchaseNotCreated")
                    {
                        Operation.Rejected = Operation.Settled = true;
                        return;
                    }
                    if (Upgrade.requestKey != Operation.Identity || Upgrade.code != Operation.OfferIdentity ||
                        Upgrade.rulesetId != Operation.Version || Upgrade.fromLevel != Operation.Level)
                    {
                        throw new InvalidDataException("Prestige purchase identity mismatch.");
                    }
                    Operation.Rejected = Upgrade.status == "REJECTED";
                    Operation.RequiresReview = Upgrade.status == "REVIEW";
                    Operation.Settled = Operation.Rejected || Upgrade.status == "COMPLETED";
                    break;
                case AccountOperationKind.Energy:
                case AccountOperationKind.Exchange:
                    CaseOpening Opening = await AccountRequest<CaseOpening>(HttpMethod.Post,
                        "/v1/cases/" + Operation.OfferIdentity + "/open",
                        new OpenCaseRequest { requestKey = Operation.Identity, paymentMode = "WALLET" }, Cancel);
                    if (Opening.requestKey != Operation.Identity || Opening.caseId != Operation.OfferIdentity || Opening.paymentMode != "WALLET")
                    {
                        throw new InvalidDataException("Currency purchase identity mismatch.");
                    }
                    if (Opening.status == "COMPLETED" && (Opening.lines?.Length != 1 ||
                        Opening.lines[0].quantity != Operation.Quantity || Opening.lines[0].status != "COMPLETED" ||
                        Opening.paymentReceipt?.outcome != "APPLIED"))
                    {
                        throw new InvalidDataException("Invalid currency purchase receipt.");
                    }
                    if (Opening.status == "COMPLETED" &&
                        (Operation.Kind == AccountOperationKind.Energy && Opening.lines[0].rewardType != "ENERGY" ||
                        Operation.Kind == AccountOperationKind.Exchange &&
                        (Opening.lines[0].rewardType != "CURRENCY" || Opening.lines[0].rewardRef != "PRESTIGE")))
                    {
                        throw new InvalidDataException("Currency reward mismatch.");
                    }
                    Operation.Rejected = Opening.status == "REJECTED";
                    Operation.RequiresReview = Opening.status == "REVIEW";
                    Operation.Settled = Operation.Rejected || Opening.status == "COMPLETED";
                    break;
                case AccountOperationKind.Profile:
                    AccountProfile Profile = await AccountRequest<AccountProfile>(HttpMethod.Get, "/v1/profile", null, Cancel);
                    if (Profile.displayName == Operation.DisplayName && Profile.avatarAssetKey == Operation.Avatar)
                    {
                        Operation.Settled = true;
                        return;
                    }
                    if (!Operation.Prepared)
                    {
                        Operation.ExpectedRevision = Profile.version;
                        Operation.Prepared = true;
                        SaveAccountOperations();
                    }
                    try
                    {
                        await _account.UpdateProfileAsync(Operation.ExpectedRevision, Operation.DisplayName, Operation.Avatar, Cancel);
                        Operation.Settled = true;
                    }
                    catch (BackendApiException Error) when (Error.StatusCode == 409 || Error.StatusCode == 422 || Error.StatusCode == 400)
                    {
                        Operation.Rejected = Operation.Settled = true;
                    }
                    break;
                case AccountOperationKind.Loadout:
                    try
                    {
                        await AccountRequest<WeaponInventory>(HttpMethod.Put, "/v1/weapons/loadout",
                            new LoadoutSelection { InstanceIds = Operation.Selection, expectedRevision = Operation.ExpectedRevision,
                                requestKey = Operation.Identity }, Cancel);
                        Operation.Settled = true;
                    }
                    catch (BackendApiException Error) when (Error.StatusCode == 409 || Error.StatusCode == 403 || Error.StatusCode == 422)
                    {
                        Operation.Rejected = Operation.Settled = true;
                    }
                    break;
            }
        }

        private static string ReplaceWeaponIdentity(string Identity, AccountOperation Operation)
        {
            if (Identity == "pending-" + Operation.Identity)
            {
                return Operation.GrantedIdentity;
            }
            return Identity;
        }

        private async Task<T> AccountRequest<T>(HttpMethod Method, string Path, object Body, CancellationToken Cancel) where T : class
        {
            string Json = null;
            if (Body != null)
            {
                Json = JsonUtility.ToJson(Body);
            }
            string Response = await _account.RequestAsync(Method, Path, Json, Cancel);
            Cancel.ThrowIfCancellationRequested();
            T Result = JsonUtility.FromJson<T>(Response);
            if (Result == null)
            {
                throw new InvalidDataException("Invalid account response.");
            }
            return Result;
        }

        private async Task RefreshConfirmedAccount(AccountOperation Operation, AccountOperationJournal Journal, CancellationToken Cancel)
        {
            bool RefreshAll = Journal.NeedsFullRefresh || Journal.ReviewPaused;
            if (RefreshAll || Operation.Kind == AccountOperationKind.Weapon || Operation.Kind == AccountOperationKind.Loadout)
            {
                WeaponInventory Weapons = await AccountRequest<WeaponInventory>(HttpMethod.Get, "/v1/weapons", null, Cancel);
                int PreviousRevision = 0;
                if (Journal.Weapons != null)
                {
                    PreviousRevision = Journal.Weapons.Revision;
                }
                if (Weapons.Revision < Math.Max(PreviousRevision, Operation.MinimumInventoryRevision) || Operation.Kind == AccountOperationKind.Weapon &&
                    !Operation.RequiresReview &&
                    !Operation.Rejected && !Weapons.Weapons.Any(Item => Item.InstanceId == Operation.GrantedIdentity))
                {
                    throw new InvalidDataException("Inventory has not confirmed the operation.");
                }
                Journal.Weapons = Weapons;
            }
            if (RefreshAll || Operation.Kind == AccountOperationKind.Profile)
            {
                Journal.Profile = await AccountRequest<AccountProfile>(HttpMethod.Get, "/v1/profile", null, Cancel);
                if (Journal.Profile.accountId != Journal.AccountIdentity)
                {
                    throw new InvalidDataException("Profile account mismatch.");
                }
            }
            if (Operation.Kind == AccountOperationKind.Prestige || RefreshAll &&
                (Journal.Prestige?.upgrades != null || Journal.Operations.Any(Item => Item.Kind == AccountOperationKind.Prestige)))
            {
                Journal.Prestige = await AccountRequest<PrestigeUpgradesResponse>(HttpMethod.Get, PrestigePath, null, Cancel);
            }
            if (RefreshAll || Operation.Kind == AccountOperationKind.Energy)
            {
                Journal.Energy = await AccountRequest<PlayerEnergy>(HttpMethod.Get, "/v1/energy", null, Cancel);
                if (Journal.Energy.accountId != Journal.AccountIdentity)
                {
                    throw new InvalidDataException("Energy account mismatch.");
                }
            }
            if (RefreshAll || Operation.Kind != AccountOperationKind.Profile && Operation.Kind != AccountOperationKind.Loadout)
            {
                WalletSnapshot Wallet = await AccountRequest<WalletSnapshot>(HttpMethod.Get, "/v1/wallet", null, Cancel);
                if (Wallet.accountId != Journal.AccountIdentity || Wallet.revision < Journal.PrestigeRevision)
                {
                    throw new InvalidDataException("Wallet has not confirmed the operation.");
                }
                Journal.PrestigeBalance = Wallet.balance;
                Journal.PrestigeRevision = Wallet.revision;
                CurrencyBalance Crystals = Wallet.balances?.FirstOrDefault(Item => Item.currencyId == "GEMS");
                if (Crystals != null)
                {
                    Journal.CrystalBalance = Crystals.balance;
                    Journal.CrystalRevision = Crystals.revision;
                }
            }
        }
    }
}
#endif
