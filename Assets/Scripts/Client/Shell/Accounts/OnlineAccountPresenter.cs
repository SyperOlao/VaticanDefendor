#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using VaticanDefendor.Backend;

namespace VaticanDefendor.Client.Accounts
{
    internal sealed partial class OnlineAccountPresenter
    {
        internal const double EnergyRetrySeconds = 5;
        internal const int MaxLoadoutSize = 3;

        private readonly OnlineAccountView _view;
        private readonly BackendAccountClient _account;
        private readonly Action _startRun;
        private readonly CancellationToken _cancel;
        private ShopCatalog _catalog;
        private AccountProfile _profile;
        private AvatarCatalog _avatars;
        private PlayerProgression _progression;
        private (PlayerEnergy Energy, double ReceivedAt) _lastEnergy;
        private (string AccountId, double RetryAt) _energyCooldown;
        // Keep the original journal field names so pending weapon purchases survive upgrades.
        [Serializable]
        private sealed class PendingOrder
        {
            public string operationId;
            public string offerId;
            public string catalogVersion;
            public string caseId;
        }

        private PendingOrder _pending;
        private WeaponInventory _weapons;
        private readonly List<string> _selection = new();
        public string MediaBaseUrl => _account?.BaseUrl;
        private long WalletRevision = -1;
        private long WalletBalance;
        private bool _walletAvailable;
        private string _displayedCatalog;
        private int RequiredInventoryRevision;
        private bool bPurchasing;
        private string GrantedWeaponInstanceId;
        private string PendingPath => Path.Combine(Application.persistentDataPath, "purchase-" + _profile.accountId + ".json");
        public bool HasPendingPurchase => _pending != null;
        public Task RetryPurchase() => ResolvePendingPurchase();

        private void ClearPending()
        {
            if (File.Exists(PendingPath))
            {
                File.Delete(PendingPath);
            }
            _pending = null;
            _displayedCatalog = null;
        }
        public bool IsGuest => _account != null && _account.IsGuest;
        public bool HasSession => _account != null && (_account.CanRestore || !string.IsNullOrEmpty(_account.AccessToken));

        public void ClearSession()
        {
            _profile = null;
            _avatars = null;
            _progression = null;
            _lastEnergy = default;
            _catalog = null;
            _gemBalance = _gemRevision = 0;
            _currencyShop = null;
            _pending = null;
            WalletRevision = -1;
            WalletBalance = 0;
            _displayedCatalog = null;
            _walletAvailable = false;
            RequiredInventoryRevision = 0;
            GrantedWeaponInstanceId = null;
            _weapons = null;
            _selection.Clear();
        }

        public OnlineAccountPresenter(OnlineAccountView view, BackendAccountClient account, Action startRun, CancellationToken cancel)
        {
            _view = view; _account = account; _startRun = startRun; _cancel = cancel;
        }

        public async Task Authenticate(string action, string login, string password)
        {
            if (password.Length < 8 || password.Length > 128 ||
                !System.Text.RegularExpressions.Regex.IsMatch(login, "^[A-Za-z0-9_.-]{3,64}$"))
                throw new InvalidOperationException("Логин: 3–64 символа (латиница, цифры, _.-). Пароль: 8–128 символов.");
            string body = JsonUtility.ToJson(new AccountCredentials { login = login, password = password });
            try
            {
                await _account.AuthenticateAsync(action, body, _cancel);
            }
            catch (BackendApiException error) when (action == "login" && error.StatusCode == 401)
            {
                throw new InvalidOperationException("Неверный логин или пароль.", error);
            }
            catch (BackendApiException error) when (error.ErrorCode == "LoginUnavailable")
            {
                throw new InvalidOperationException("Этот логин уже занят.", error);
            }
            catch (Exception error) when (TemporaryFailure(error))
            {
                throw new InvalidOperationException("Сервер входа недоступен. Повторите попытку.", error);
            }
            _cancel.ThrowIfCancellationRequested();
            ClearSession();
            await LoadLobby();
        }

        public async Task LoadLobby()
        {
            _profile = JsonUtility.FromJson<AccountProfile>(await _account.RequestAsync(HttpMethod.Get, "/v1/profile", null, _cancel));
            if (_profile == null || _profile.version < 1 || !Guid.TryParse(_profile.accountId, out _)) throw new InvalidDataException("Invalid account profile.");
            if (_pending == null && File.Exists(PendingPath))
            {
                _pending = JsonUtility.FromJson<PendingOrder>(File.ReadAllText(PendingPath));
                if (_pending == null || !Guid.TryParse(_pending.operationId, out _))
                    throw new InvalidDataException("Invalid pending purchase journal.");
            }
            if (_avatars == null || !string.IsNullOrEmpty(_profile.avatarAssetKey) &&
                !Array.Exists(_avatars.avatars, avatar => avatar.assetKey == _profile.avatarAssetKey))
            {
                var catalog = JsonUtility.FromJson<AvatarCatalog>(
                    await _account.RequestAsync(HttpMethod.Get, "/v1/profile/avatars", null, _cancel));
                if (catalog?.avatars == null || catalog.avatars.Length == 0)
                {
                    throw new InvalidDataException("Каталог аватаров недоступен.");
                }
                _avatars = catalog;
            }
            var unavailable = new List<string>();
            // Reuse the authenticated connection on return too. Parallel TLS handshakes
            // can time out independently and force retries for otherwise healthy endpoints.
            await LoadOptionalWeapons(unavailable);
            var wallet = await ReadOptional<WalletSnapshot>("/v1/wallet", "Кошелёк", unavailable);
            var (energy, energyReceivedAt) = await ReadEnergy(_profile.accountId, unavailable);
            var progression = await ReadOptional<PlayerProgression>("/v1/progression", "Прогрессия", unavailable);
            _cancel.ThrowIfCancellationRequested();
            _walletAvailable = false;
            ApplyProfileStats(wallet, progression);
            _view.ShowLobby(_profile, _walletAvailable ? WalletBalance : (long?)null, energy, energyReceivedAt, _progression,
                Array.Find(_avatars.avatars, avatar => avatar.assetKey == _profile.avatarAssetKey), _weapons?.Loadout.Length > 0);
            ReportUnavailable(unavailable);
        }

        private void ApplyProfileStats(WalletSnapshot wallet, PlayerProgression progression)
        {
            if (wallet != null && (wallet.accountId != _profile.accountId || wallet.currencyId != "PRESTIGE" || wallet.balance < 0 || wallet.revision < 1) ||
                progression != null && (progression.accountId != _profile.accountId || progression.currentLevel < 1))
            {
                throw new InvalidDataException("Сервер вернул некорректные данные профиля.");
            }
            _progression = progression;
            if (wallet != null)
            {
                AcceptWallet(wallet);
            }
        }

        private void ReportUnavailable(List<string> unavailable)
        {
            if (unavailable.Count > 0)
            {
                _view.ShowError("Временно недоступны: " + string.Join(", ", unavailable) + ".");
            }
        }

        private bool TemporaryFailure(Exception error)
        {
            return error is HttpRequestException || error is BackendApiException api && api.StatusCode >= 500 ||
                error is TaskCanceledException && !_cancel.IsCancellationRequested;
        }

        internal double EnergyRetryAt(string accountId) => _energyCooldown.AccountId == accountId ? _energyCooldown.RetryAt : 0;

        internal async Task<(PlayerEnergy Energy, double ReceivedAt)> ReadEnergy(string accountId,
            List<string> unavailable = null)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now >= EnergyRetryAt(accountId))
            {
                try
                {
                    PlayerEnergy energy = await ReadOptional<PlayerEnergy>("/v1/energy", "Энергия", unavailable);
                    double receivedAt = Time.realtimeSinceStartupAsDouble;
                    if (energy != null)
                    {
                        if (energy.accountId != accountId || energy.currentEnergy < 0 || energy.maxEnergy < 1 ||
                            energy.runCost < 0 || energy.runCost > energy.maxEnergy || energy.nextRegenInMs < 0)
                        {
                            throw new InvalidDataException("Сервер вернул некорректные данные энергии.");
                        }
                        if (_lastEnergy.Energy?.accountId == accountId && _lastEnergy.Energy.stateVersion > energy.stateVersion)
                        {
                            return _lastEnergy;
                        }
                        _lastEnergy = (energy, receivedAt);
                    }
                    return (energy, receivedAt);
                }
                catch (BackendApiException error) when (error.StatusCode == 429)
                {
                    now = Time.realtimeSinceStartupAsDouble;
                    double delay = Math.Max(1, error.RetryAfter?.TotalSeconds ?? EnergyRetrySeconds);
                    _energyCooldown = (accountId, Math.Max(EnergyRetryAt(accountId), now + delay));
                }
            }

            return _lastEnergy.Energy?.accountId == accountId ? _lastEnergy : (null, now);
        }

        private async Task<T> ReadOptional<T>(string path, string title, List<string> unavailable) where T : class
        {
            try
            {
                T value = JsonUtility.FromJson<T>(await _account.RequestAsync(HttpMethod.Get, path, null, _cancel));
                if (value == null)
                {
                    throw new InvalidDataException("Некорректный ответ: " + title);
                }
                return value;
            }
            catch (Exception error) when (unavailable != null && TemporaryFailure(error))
            {
                unavailable.Add(title);
                return null;
            }
        }

        private async Task LoadOptionalWeapons(List<string> unavailable)
        {
            try
            {
                await LoadWeapons(_cancel);
            }
            catch (Exception error) when (TemporaryFailure(error))
            {
                _weapons = null;
                _selection.Clear();
                unavailable.Add("Инвентарь");
            }
        }

        public void EditProfile()
        {
            _view.ShowProfileEditor(_profile, _avatars);
        }

        public async Task SaveProfile(string displayName, string avatarAssetKey)
        {
            if (displayName == _profile.displayName && avatarAssetKey == _profile.avatarAssetKey)
            {
                ShowProfile();
                return;
            }

            AccountProfile saved;
            try
            {
                saved = await _account.UpdateProfileAsync(_profile.version, displayName, avatarAssetKey, _cancel,
                    avatarAssetKey != _profile.avatarAssetKey);
            }
            catch (BackendApiException error) when (error.StatusCode == 409 && error.ErrorCode == "DisplayNameTaken")
            {
                throw new InvalidOperationException("Этот ник уже занят. Выберите другой.", error);
            }
            catch (BackendApiException error) when (error.StatusCode == 409)
            {
                saved = JsonUtility.FromJson<AccountProfile>(await _account.RequestAsync(HttpMethod.Get, "/v1/profile", null, _cancel));
                ApplyProfile(saved);
                _view.ShowError("Версия профиля изменилась. Проверьте данные и повторите изменение.");
                return;
            }
            ApplyProfile(saved);
        }

        private void ApplyProfile(AccountProfile saved)
        {
            _cancel.ThrowIfCancellationRequested();
            if (saved == null || saved.accountId != _profile.accountId || saved.version <= _profile.version)
            {
                throw new InvalidDataException("Сервер не подтвердил изменение профиля. Повторите попытку.");
            }
            _profile = saved;
            _view.UpdateHubProfile(saved, Array.Find(_avatars.avatars, avatar => avatar.assetKey == saved.avatarAssetKey));
            ShowProfile();
        }

        // Older purchase receipts may omit the inventory revision. Verify the granted ID too.
        private bool NeedsWeaponRefresh => _weapons == null || _weapons.Revision < RequiredInventoryRevision ||
            GrantedWeaponInstanceId != null && !Array.Exists(_weapons.Weapons, weapon => weapon.InstanceId == GrantedWeaponInstanceId);

        private async Task LoadWeapons(CancellationToken cancel)
        {
            string json = await _account.RequestAsync(HttpMethod.Get, "/v1/weapons", null, cancel);
            cancel.ThrowIfCancellationRequested();
            AcceptWeapons(JsonUtility.FromJson<WeaponInventory>(json));
        }

        private void AcceptWeapons(WeaponInventory inventory, string[] expectedSelection = null)
        {
            if (inventory?.Weapons == null || inventory.Configurations == null || inventory.Loadout == null ||
                inventory.Revision < Math.Max(1, RequiredInventoryRevision) ||
                _weapons != null && inventory.Revision < _weapons.Revision ||
                inventory.Loadout.Length > MaxLoadoutSize ||
                expectedSelection != null && !expectedSelection.SequenceEqual(inventory.Loadout))
            {
                throw new InvalidDataException("Не удалось подтвердить снаряжение. Обновите инвентарь.");
            }

            var definitions = new HashSet<string>(inventory.Configurations.Where(definition => definition != null)
                .Select(definition => definition.Id), StringComparer.Ordinal);
            var ownedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (OwnedWeapon weapon in inventory.Weapons)
            {
                if (weapon == null || string.IsNullOrEmpty(weapon.InstanceId) || !ownedIds.Add(weapon.InstanceId) ||
                    !definitions.Contains(weapon.ConfigurationId))
                {
                    throw new InvalidDataException("Сервер вернул некорректный инвентарь.");
                }
            }
            if (inventory.Loadout.Distinct().Count() != inventory.Loadout.Length || !inventory.Loadout.All(ownedIds.Contains))
            {
                throw new InvalidDataException("Сервер вернул некорректное снаряжение.");
            }
            if (!string.IsNullOrEmpty(GrantedWeaponInstanceId) && !ownedIds.Contains(GrantedWeaponInstanceId))
            {
                throw new InvalidDataException("Купленное оружие ещё не появилось в инвентаре. Повторите загрузку.");
            }
            _weapons = inventory;
            _selection.Clear();
            _selection.AddRange(inventory.Loadout);
        }

        public Task LoadShop() => LoadCatalog(false, _cancel);
        public Task LoadCurrencyShop() => LoadCatalog(true, _cancel);

        internal async Task LoadCatalog(bool currency, CancellationToken cancel, bool background = false)
        {
            if (!HasSession || currency && _profile == null)
            {
                _view.ShowShopUnavailable();
                return;
            }
            if (_profile == null)
            {
                await LoadLobby();
            }
            if (_pending != null)
            {
                _view.ShowPurchasePending();
                return;
            }
            if (!background)
            {
                _displayedCatalog = null;
                if (!bPurchasing)
                {
                    _view.ShowShopLoading(currency);
                }
            }

            string json;
            try
            {
                json = await _account.RequestAsync(HttpMethod.Get, currency ? "/v1/currency-shop" : "/v1/shop", null, cancel);
            }
            catch (BackendApiException error) when (currency && error.StatusCode == 404)
            {
                cancel.ThrowIfCancellationRequested();
                _displayedCatalog = null;
                _currencyShop = null;
                _view.ShowCurrencyUnavailable();
                return;
            }
            cancel.ThrowIfCancellationRequested();
            // The version alone excludes per-account purchase limits.
            bool unchanged = background && json == _displayedCatalog;
            ShopCatalog weapons = _catalog;
            CurrencyShop exchange = _currencyShop;
            if (!unchanged)
            {
                if (currency)
                {
                    exchange = ReadCurrencyCatalog(json);
                }
                else
                {
                    weapons = ReadWeaponCatalog(json);
                    _view.PreloadShopImages(weapons);
                }
            }

            if (NeedsWeaponRefresh && (!currency || GrantedWeaponInstanceId != null))
            {
                await LoadWeapons(cancel);
            }
            long prestige = WalletBalance;
            long gems = _gemBalance;
            await LoadShopWallet(cancel);

            if (unchanged && prestige == WalletBalance && (!currency || gems == _gemBalance))
            {
                return;
            }
            _displayedCatalog = json;
            if (currency)
            {
                _currencyShop = exchange;
                _view.ShowCurrencyShop(exchange, _gemBalance);
            }
            else
            {
                weapons.walletBalance = WalletBalance;
                _catalog = weapons;
                _view.ShowShop(weapons, WalletBalance);
            }
        }

        private static ShopCatalog ReadWeaponCatalog(string json)
        {
            var catalog = JsonUtility.FromJson<ShopCatalog>(json);
            if (catalog == null || catalog.currencyId != "prestige" || string.IsNullOrEmpty(catalog.version) ||
                catalog.configurations == null || catalog.configurations.Any(definition => definition == null) ||
                catalog.offers == null || catalog.walletBalance < 0 || catalog.walletRevision < 0)
            {
                throw new InvalidDataException("Сервер магазина ещё не поддерживает каталог оружия.");
            }
            foreach (ShopOffer offer in catalog.offers)
            {
                if (offer == null || string.IsNullOrEmpty(offer.id) || offer.price < 0 || offer.currencyId != "prestige" ||
                    Array.Find(catalog.configurations, definition => definition.Id == offer.weaponConfigurationId) == null)
                {
                    throw new InvalidDataException("Сервер вернул некорректное предложение оружия.");
                }
            }
            return catalog;
        }

        private async Task LoadShopWallet(CancellationToken cancel)
        {
            var wallet = JsonUtility.FromJson<WalletSnapshot>(await _account.RequestAsync(HttpMethod.Get, "/v1/wallet", null, cancel));
            cancel.ThrowIfCancellationRequested();
            if (wallet == null || wallet.accountId != _profile.accountId || wallet.currencyId != "PRESTIGE" ||
                wallet.balance < 0 || wallet.revision < 1)
            {
                throw new InvalidDataException("Не удалось подтвердить баланс кошелька.");
            }
            AcceptWallet(wallet);
            if (!_walletAvailable)
            {
                throw new InvalidDataException("Не удалось подтвердить баланс кошелька.");
            }
            _view.UpdateHubPrestige(WalletBalance);
        }

        private void AcceptWallet(WalletSnapshot wallet)
        {
            if (wallet.revision >= WalletRevision)
            {
                WalletRevision = wallet.revision;
                WalletBalance = wallet.balance;
                _walletAvailable = true;
            }
            // Wallet creates a GEMS balance on the first transaction.
            CurrencyBalance gems = wallet.balances?.FirstOrDefault(row => row?.currencyId == "GEMS");
            if (gems != null && gems.revision >= _gemRevision && gems.balance >= 0)
            {
                _gemBalance = gems.balance;
                _gemRevision = gems.revision;
            }
        }

        public void ConfirmPurchase(ShopOffer Offer)
        {
            if (_pending != null || bPurchasing || NeedsWeaponRefresh)
            {
                _view.ShowError("Сначала уточните предыдущую покупку и обновите инвентарь.");
                return;
            }
            _view.ShowPurchaseConfirmation(Offer, _catalog.version, WalletBalance);
        }

        public async Task Buy(string OfferId, string Version)
        {
            if (bPurchasing)
            {
                return;
            }
            if (_pending != null)
            {
                throw new InvalidOperationException("Сначала уточните предыдущую покупку.");
            }
            await StartPurchase(new PendingOrder { offerId = OfferId, catalogVersion = Version });
        }

        private async Task StartPurchase(PendingOrder order)
        {
            order.operationId = Guid.NewGuid().ToString("D");
            string temporary = PendingPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(order));
            File.Move(temporary, PendingPath);
            _pending = order;
            bPurchasing = true;
            try
            {
                if (string.IsNullOrEmpty(order.caseId))
                {
                    await SendPendingPurchase();
                }
                else
                {
                    await SendCurrencyPurchase();
                }
            }
            finally
            {
                bPurchasing = false;
            }
        }

        private async Task SendPendingPurchase()
        {
            PurchaseReceipt Result;
            try
            {
                Result = JsonUtility.FromJson<PurchaseReceipt>(await _account.RequestAsync(HttpMethod.Post,
                    "/v1/purchases", JsonUtility.ToJson(new PurchaseRequest
                    {
                        operationId = _pending.operationId, offerId = _pending.offerId, catalogVersion = _pending.catalogVersion
                    }), _cancel));
            }
            catch (BackendApiException Error)
            {
                Result = Error.PurchaseResult;
                if (Result == null || Result.status != "Rejected" || Result.operationId != _pending.operationId)
                {
                    _view.ShowPurchasePending();
                    throw new InvalidOperationException("Результат покупки не подтверждён. Уточните его перед следующей покупкой.", Error);
                }
            }
            catch (Exception Error) when (!(Error is OperationCanceledException))
            {
                _view.ShowPurchasePending();
                throw new InvalidOperationException("Результат покупки неизвестен. Используйте «Уточнить покупку».", Error);
            }
            await WaitForPurchase(Result);
        }

        private async Task WaitForPurchase(PurchaseReceipt result)
        {
            result = await PollPurchase(result, "/v1/purchases/" + _pending.operationId,
                receipt => MatchesPendingPurchase(receipt) && receipt.status == "Pending");
            await ApplyPurchase(result);
        }

        private async Task<T> PollPurchase<T>(T result, string path, Func<T, bool> waiting) where T : class
        {
            if (!waiting(result))
            {
                return result;
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_cancel);
            const int timeoutMs = 45000;
            deadline.CancelAfter(timeoutMs);
            int delayMs = 1500;
            try
            {
                while (true)
                {
                    await Task.Delay(delayMs, deadline.Token);
                    delayMs = Math.Min(8000, delayMs * 2);
                    try
                    {
                        result = JsonUtility.FromJson<T>(
                            await _account.RequestAsync(HttpMethod.Get, path, null, deadline.Token));
                    }
                    catch (BackendApiException error) when (error.StatusCode == 429 || error.StatusCode >= 500)
                    {
                        if (error.RetryAfter is TimeSpan retryAfter && retryAfter.TotalMilliseconds > delayMs)
                        {
                            delayMs = (int)Math.Min(timeoutMs, Math.Ceiling(retryAfter.TotalMilliseconds));
                        }
                        continue;
                    }
                    catch (Exception error) when (!deadline.IsCancellationRequested && TemporaryFailure(error))
                    {
                        continue;
                    }
                    if (!waiting(result))
                    {
                        return result;
                    }
                }
            }
            catch (OperationCanceledException) when (!_cancel.IsCancellationRequested)
            {
                _view.ShowPurchasePending();
                throw new TimeoutException("Проверка заняла больше времени. Уточните покупку позже.");
            }
            catch (Exception error) when (!(error is OperationCanceledException))
            {
                _view.ShowPurchasePending();
                throw;
            }
        }

        private bool MatchesPendingPurchase(PurchaseReceipt result) =>
            result != null && _pending != null && result.operationId == _pending.operationId && result.offerId == _pending.offerId;

        private async Task ApplyPurchase(PurchaseReceipt Result)
        {
            if (!MatchesPendingPurchase(Result) ||
                Result.status != "Completed" && Result.status != "Rejected")
            {
                _view.ShowPurchasePending();
                throw new InvalidDataException("Сервер не подтвердил результат покупки.");
            }
            if (Result.status == "Completed")
            {
                if (Result.currencyId != "PRESTIGE" ||
                    Result.grantedWeaponInstanceIds?.Length != 1 || string.IsNullOrEmpty(Result.grantedWeaponInstanceIds[0]))
                {
                    _view.ShowPurchasePending();
                    throw new InvalidDataException("Некорректное подтверждение покупки.");
                }
                RequiredInventoryRevision = Math.Max(RequiredInventoryRevision, Result.inventoryRevision);
                GrantedWeaponInstanceId = Result.grantedWeaponInstanceIds[0];
            }
            ClearPending();
            _walletAvailable = false;
            try
            {
                await LoadShop();
            }
            catch (Exception) when (!_cancel.IsCancellationRequested)
            {
                _view.ShowShopLoading();
                _view.ShowError(Result.status == "Completed"
                    ? "Покупка подтверждена. Повторим загрузку инвентаря автоматически."
                    : "Покупка отклонена. Повторим загрузку магазина автоматически.");
                return;
            }
            if (Result.status == "Rejected")
            {
                _view.ShowError(PurchaseError(Result.code));
            }
            else
            {
                _view.ShowError("Оружие куплено. Экипировать его можно в профиле.");
            }
        }

        private async Task ResolvePendingPurchase()
        {
            if (bPurchasing || _pending == null)
            {
                return;
            }
            bPurchasing = true;
            try
            {
                if (!string.IsNullOrEmpty(_pending.caseId))
                {
                    await SendCurrencyPurchase();
                    return;
                }
                PurchaseReceipt Result;
                try
                {
                    Result = JsonUtility.FromJson<PurchaseReceipt>(await _account.RequestAsync(HttpMethod.Get,
                        "/v1/purchases/" + _pending.operationId, null, _cancel));
                }
                catch (BackendApiException Error) when (Error.StatusCode == 404 && Error.PurchaseResult?.code == "OperationNotFound")
                {
                    await SendPendingPurchase();
                    return;
                }
                await WaitForPurchase(Result);
            }
            finally
            {
                bPurchasing = false;
            }
        }

        private static string PurchaseError(string Code)
        {
            switch (Code)
            {
                case "InsufficientFunds": return "Недостаточно престижа.";
                case "CatalogChanged": return "Каталог изменился. Проверьте новую цену.";
                case "PurchaseLimitReached": return "Достигнут лимит покупок этого оружия.";
                case "OfferUnavailable": return "Оружие сейчас недоступно.";
                default: return "Покупка отклонена сервером: " + Code;
            }
        }

        public void StartRun()
        {
            if (_weapons?.Loadout.Length > 0)
            {
                _startRun();
                return;
            }
            _view.ShowError("Выберите оружие в профиле.");
        }

        public async Task OpenProfile()
        {
            var unavailable = new List<string>();
            if (NeedsWeaponRefresh)
            {
                await LoadOptionalWeapons(unavailable);
            }
            if (!_walletAvailable || _progression == null)
            {
                WalletSnapshot wallet = _walletAvailable ? null : await ReadOptional<WalletSnapshot>("/v1/wallet", "Кошелёк", unavailable);
                PlayerProgression progression = _progression ?? await ReadOptional<PlayerProgression>("/v1/progression", "Прогрессия", unavailable);
                ApplyProfileStats(wallet, progression);
            }
            _cancel.ThrowIfCancellationRequested();
            ShowProfile();
            ReportUnavailable(unavailable);
        }

        public void ShowProfile()
        {
            _view.ShowHubProfile(_weapons, _progression, _walletAvailable ? WalletBalance : (long?)null,
                _walletAvailable ? _gemBalance : (long?)null);
            if (_weapons?.Weapons.Length > 0)
            {
                RenderLoadoutSelection();
            }
        }

        public void ToggleWeapon(string instanceId)
        {
            if (!_selection.Remove(instanceId))
            {
                if (_selection.Count == MaxLoadoutSize)
                {
                    _view.ShowError("Освободите один из трёх слотов.");
                    return;
                }
                _selection.Add(instanceId);
            }

            _view.ShowError("");
            RenderLoadoutSelection();
        }

        private void RenderLoadoutSelection()
        {
            _view.RenderLoadoutSelection(_selection, !_selection.SequenceEqual(_weapons.Loadout));
        }

        public async Task SaveLoadout()
        {
            if (_selection.Count < 1 || _selection.Count > MaxLoadoutSize)
            {
                throw new InvalidOperationException("Выберите от одного до трёх предметов.");
            }

            string[] requested = _selection.ToArray();
            string json;
            try
            {
                json = await _account.RequestAsync(HttpMethod.Put, "/v1/weapons/loadout",
                    JsonUtility.ToJson(new LoadoutSelection { InstanceIds = requested, expectedRevision = _weapons.Revision }), _cancel);
            }
            catch (BackendApiException error) when (error.StatusCode == 409)
            {
                await LoadWeapons(_cancel);
                ShowProfile();
                _view.ShowError("Инвентарь обновился. Проверьте снаряжение и повторите выбор.");
                return;
            }
            _cancel.ThrowIfCancellationRequested();
            AcceptWeapons(JsonUtility.FromJson<WeaponInventory>(json), requested);
            RenderLoadoutSelection();
            _view.ShowSavedLoadout(_weapons);
        }

        [Serializable]
        private sealed class LoadoutSelection
        {
            public string[] InstanceIds;
            public int expectedRevision;
        }
    }
}
#endif
