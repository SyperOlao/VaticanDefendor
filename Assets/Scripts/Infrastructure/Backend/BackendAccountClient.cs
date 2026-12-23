using System;
using System.Net;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace VaticanDefendor.Backend
{
    [Serializable] public sealed class AccountSession
    {
        public string accountId;
        public string accessToken;
        public string refreshToken;
        public string recoveryCode;
        public int expiresIn;
        public string accessExpiresAt;
    }
    [Serializable] public sealed class AccountCredentials
    {
        public string login;
        public string password;
    }
    [Serializable] public sealed class AccountRecovery
    {
        public string login;
        public string password;
        public string recoveryCode;
    }
    [Serializable] internal sealed class AuthIdentity { public bool isGuest; }
    [Serializable] internal sealed class GuestRegistration { public string login; public string password; public string guestToken; }
    [Serializable] public sealed class AvatarOption { public string assetKey; public string title; public string symbol; public string backgroundColor; public string imageUrl; }
    [Serializable] public sealed class AvatarCatalog { public AvatarOption[] avatars; }
    [Serializable]
    public sealed class PlayerEnergy
    {
        public string accountId;
        public long currentEnergy;
        public long stateVersion;
        public int maxEnergy;
        public int runCost;
        public long nextRegenInMs;
    }
    [Serializable] public sealed class PlayerProgression
    {
        public string accountId;
        public long totalXp;
        public string rulesetId;
        public int currentLevel;
        public long nextLevelTotalXp;
    }
    [Serializable] public sealed class WalletSnapshot
    {
        public string accountId;
        public string currencyId;
        public long balance;
        public long revision;
        public CurrencyBalance[] balances;
    }
    [Serializable] public sealed class CurrencyBalance { public string currencyId; public long balance; public long revision; }
    [Serializable] public sealed class CurrencyShop { public CurrencyOffer[] offers; }
    [Serializable] public sealed class RarityWeight { public string rarity; public long weight; }
    [Serializable] public sealed class CurrencyOffer
    {
        public int testPriceUsd;
        public RarityWeight[] rarityWeights;
        public int pityThreshold;
        public string guaranteedRarity;
        public string caseId;
        public string kind;
        public long price;
        public long quantity;
    }
    [Serializable] public sealed class OpenCaseRequest { public string requestKey; public string paymentMode; }
    [Serializable] public sealed class CaseOpening
    {
        public string requestKey;
        public string openingId;
        public string caseId;
        public string paymentMode;
        public string status;
        public CasePayment paymentReceipt;
        public CaseReward[] lines;
        public CaseDraw result;
    }
    [Serializable] public sealed class CaseDraw { public string[] weaponPool; }
    [Serializable] public sealed class CasePayment { public string code; public string outcome; }
    [Serializable] public sealed class CaseReward
    {
        public string status;
        public string rewardType;
        public string rewardRef;
        public long quantity;
        public CaseGrant receipt;
    }
    [Serializable] public sealed class CaseGrant
    {
        public string[] weaponInstanceIds;
        public int inventoryRevision;
        public string accountId;
        public long currentEnergy;
        public int maxEnergy;
        public int runCost;
        public long stateVersion;
    }
    [Serializable] internal sealed class ProfileNameUpdate { public int expectedVersion; public string displayName; }
    [Serializable] internal sealed class ProfileUpdate { public int expectedVersion; public string displayName; public string avatarAssetKey; }
    [Serializable] internal sealed class RefreshCredential { public string refreshToken; }
    [Serializable] public sealed class ShopOffer
    {
        public string id;
        public string weaponConfigurationId;
        public string title;
        public string imageKey;
        public string imageUrl;
        public long price;
        public string currencyId;
        public bool available;
        public string unavailableReason;
        public int purchaseLimit;
        public int purchasedCount;
    }
    [Serializable] public sealed class ShopCatalog
    {
        public string version;
        public string currencyId;
        public long walletBalance;
        public long walletRevision;
        public ShopOffer[] offers;
        public WeaponConfiguration[] configurations;
    }
    [Serializable] public sealed class InventoryItem { public string itemId; public int quantity; }
    [Serializable] public sealed class AccountInventory { public InventoryItem[] items; }
    [Serializable] public sealed class AccountProfile
    {
        public string accountId;
        public int campaignStage;
        public string displayName;
        public string avatarAssetKey;
        public string displayTimezoneIana;
        public string locale;
        public int version;
    }
    [Serializable] public sealed class PurchaseRequest
    {
        public string operationId;
        public string offerId;
        public string catalogVersion;
    }
    [Serializable] public sealed class PurchaseReceipt
    {
        public string operationId;
        public string status;
        public string offerId;
        public string code;
        public long chargedAmount;
        public string currencyId;
        public long walletBalance;
        public long walletRevision;
        public int inventoryRevision;
        public string[] grantedWeaponInstanceIds;
        public bool replayed;
    }

    public sealed class BackendApiException : Exception
    {
        public int StatusCode { get; }
        public string ErrorCode { get; }
        public PurchaseReceipt PurchaseResult { get; }
        public TimeSpan? RetryAfter { get; }

        public BackendApiException(int code, string detail, PurchaseReceipt Result = null, string errorCode = null,
            TimeSpan? retryAfter = null) : base(detail)
        {
            StatusCode = code;
            ErrorCode = errorCode;
            PurchaseResult = Result;
            RetryAfter = retryAfter;
        }
    }
    
    public sealed class BackendAccountClient : IDisposable
    {
        private readonly HttpClient _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        private readonly SemaphoreSlim _refreshGate = new SemaphoreSlim(1, 1);
        private readonly string _baseUrl;
        private readonly RefreshTokenStore _store;
        private string _refreshToken;
        private int _sessionVersion;
        private DateTime _expiresAt = DateTime.MaxValue;

        public bool CanRestore => string.IsNullOrEmpty(AccessToken) && !string.IsNullOrEmpty(_refreshToken);
        public bool IsGuest => !string.IsNullOrEmpty(AccessToken) && string.IsNullOrEmpty(_refreshToken);
        public bool SessionExpired { get; private set; }
        public string AccessToken { get; private set; }
        public string BaseUrl => _baseUrl;

        public BackendAccountClient(string baseUrl, string existingToken = null, bool rememberSession = false)
        {
            _baseUrl = baseUrl;
            AccessToken = existingToken;
            if (rememberSession)
            {
                _store = new RefreshTokenStore(baseUrl);
                if (string.IsNullOrEmpty(existingToken))
                {
                    _refreshToken = _store.Read();
                    _expiresAt = DateTime.MinValue;
                }
            }
        }

        public async Task<AccountSession> AuthenticateAsync(string action, string body, CancellationToken cancel)
        {
            if (action != "login" && action != "register" && action != "recover")
                throw new ArgumentException("Unsupported account action.");
            if ((action == "login" || action == "register") &&
                _baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                // Establish TLS before sending credentials. A lost POST response is ambiguous.
                using var connection = await GetForEntryAsync("/health/live", null, cancel);
            }
            if (action == "register" && !string.IsNullOrEmpty(AccessToken))
            {
                string identityJson = await RequestAsync(HttpMethod.Get, "/v1/auth/me", null, cancel);
                if (JsonUtility.FromJson<AuthIdentity>(identityJson).isGuest)
                {
                    AccountCredentials credentials = JsonUtility.FromJson<AccountCredentials>(body);
                    body = JsonUtility.ToJson(new GuestRegistration
                    {
                        login = credentials.login, password = credentials.password, guestToken = AccessToken
                    });
                }
            }
            int version = _sessionVersion;
            string json = await SendAsync(HttpMethod.Post, "/v1/auth/" + action, body, null, cancel);
            if (version != _sessionVersion)
            {
                throw new OperationCanceledException();
            }
            _sessionVersion++;
            AccountSession result = JsonUtility.FromJson<AccountSession>(json);
            Adopt(result);
            return result;
        }

        private async Task<HttpResponseMessage> GetForEntryAsync(string path, string token, CancellationToken cancel)
        {
            // A cold connection can stall during TLS. Retry only small, read-only entry requests.
            // Any HTTP response ends the retry loop, including auth errors and rate limits.
            const int maxAttempts = 5;
            for (int attempt = 1; ; attempt++)
            {
                cancel.ThrowIfCancellationRequested();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(TimeSpan.FromSeconds(attempt == maxAttempts ? 6 : 3));
                try
                {
                    return await SendOnceAsync(HttpMethod.Get, path, null, token, timeout.Token);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested && timeout.IsCancellationRequested)
                {
                    if (attempt == maxAttempts)
                    {
                        throw new TimeoutException("Сервер входа не ответил вовремя. Повторите попытку.");
                    }
                }
                catch (HttpRequestException) when (attempt < maxAttempts && !cancel.IsCancellationRequested)
                {
                    // A connection can also close before the handshake finishes.
                }
                await Task.Delay(200 * attempt, cancel);
            }
        }

        public async Task<string> RequestAsync(HttpMethod method, string path, string body,
            CancellationToken cancel)
        {
            int version = _sessionVersion;
            string token = await TokenAsync(cancel);
            try
            {
                return await SendAsync(method, path, body, token, cancel);
            }
            catch (BackendApiException error) when (error.StatusCode == 401 &&
                version == _sessionVersion && !string.IsNullOrEmpty(_refreshToken))
            {
                // A concurrent request may already have rotated the rejected token.
                await RefreshIfNeededAsync(cancel, token);
                if (version != _sessionVersion)
                {
                    throw;
                }
                return await SendAsync(method, path, body, AccessToken, cancel);
            }
        }

        public async Task<AccountProfile> UpdateProfileAsync(int expectedVersion, string displayName,
            string avatarAssetKey, CancellationToken cancel, bool updateAvatar = true)
        {
            string body;
            if (!updateAvatar)
            {
                body = JsonUtility.ToJson(new ProfileNameUpdate { expectedVersion = expectedVersion, displayName = displayName });
            }
            else if (avatarAssetKey == null)
            {
                string nameJson = JsonUtility.ToJson(new ProfileNameUpdate
                { expectedVersion = expectedVersion, displayName = displayName });
                body = nameJson.Substring(0, nameJson.Length - 1) + ",\"avatarAssetKey\":null}";
            }
            else
            {
                body = JsonUtility.ToJson(new ProfileUpdate
                { expectedVersion = expectedVersion, displayName = displayName, avatarAssetKey = avatarAssetKey });
            }
            return JsonUtility.FromJson<AccountProfile>(await RequestAsync(HttpMethod.Put, "/v1/profile", body, cancel));
        }

        public async Task<string> TokenAsync(CancellationToken cancel)
        {
            await RefreshIfNeededAsync(cancel);
            if (SessionExpired)
            {
                throw new BackendApiException(401, "Сеанс истёк. Войдите снова.");
            }
            return AccessToken;
        }

        public async Task LogoutAsync(CancellationToken cancel)
        {
            // Forget locally before the network round trip, even if the app closes during logout.
            string access = AccessToken;
            string refresh = _refreshToken;
            bool expired = DateTime.UtcNow >= _expiresAt;
            ForgetSession();
            if (expired && !string.IsNullOrEmpty(refresh))
            {
                access = (await RefreshAsync(refresh, cancel)).accessToken;
            }
            if (!string.IsNullOrEmpty(access))
            {
                await SendAsync(HttpMethod.Post, "/v1/auth/logout", null, access, cancel);
            }
        }

        private void ForgetSession()
        {
            _sessionVersion++;
            AccessToken = null;
            _refreshToken = null;
            _expiresAt = DateTime.MaxValue;
            SessionExpired = false;
            _store?.Write(null);
        }

        private async Task<AccountSession> RefreshAsync(string token, CancellationToken cancel)
        {
            string json = await SendAsync(HttpMethod.Post, "/v1/auth/refresh",
                JsonUtility.ToJson(new RefreshCredential { refreshToken = token }), null, cancel);
            return JsonUtility.FromJson<AccountSession>(json);
        }

        private async Task RefreshIfNeededAsync(CancellationToken cancel, string rejectedToken = null)
        {
            int version = _sessionVersion;
            await _refreshGate.WaitAsync(cancel);
            try
            {
                if (version != _sessionVersion)
                {
                    throw new OperationCanceledException();
                }
                if (string.IsNullOrEmpty(_refreshToken) ||
                    (DateTime.UtcNow < _expiresAt && (rejectedToken == null || rejectedToken != AccessToken)))
                {
                    return;
                }
                AccountSession next = await RefreshAsync(_refreshToken, cancel);
                if (version != _sessionVersion)
                {
                    throw new OperationCanceledException();
                }
                Adopt(next);
            }
            catch (BackendApiException error) when (version == _sessionVersion &&
                (error.StatusCode == 401 || error.StatusCode == 422))
            {
                ForgetSession();
                SessionExpired = true;
                throw new BackendApiException(401, "Сеанс истёк. Войдите снова.");
            }
            finally
            {
                _refreshGate.Release();
            }
        }

        private void Adopt(AccountSession session)
        {
            if (session == null || string.IsNullOrEmpty(session.accessToken) ||
                string.IsNullOrEmpty(session.refreshToken) ||
                !DateTime.TryParse(session.accessExpiresAt, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime expiresAt) ||
                expiresAt <= DateTime.UtcNow)
                throw new InvalidOperationException("Backend returned an invalid account session.");
            SessionExpired = false;
            AccessToken = session.accessToken;
            _refreshToken = session.refreshToken;
            _expiresAt = expiresAt.AddSeconds(-30);
            _store?.Write(_refreshToken);
        }

        private async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string path, string body,
            string token, CancellationToken cancel)
        {
            using var request = new HttpRequestMessage(method, _baseUrl + path);
            if (!string.IsNullOrEmpty(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return await _http.SendAsync(request, cancel);
        }

        private async Task<string> SendAsync(HttpMethod method, string path, string body,
            string token, CancellationToken cancel)
        {
            // Continuing an existing session starts with the profile itself, without a separate probe.
            bool entryRead = method == HttpMethod.Get && path is "/v1/profile" or "/v1/profile/avatars";
            using HttpResponseMessage response = entryRead
                ? await GetForEntryAsync(path, token, cancel)
                : await SendOnceAsync(method, path, body, token, cancel);
            string json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                string detail = "Backend request failed (HTTP " + (int)response.StatusCode + ").";
                string errorCode = null;
                // Validation errors can contain submitted fields; never show/log the full response.
                if (response.StatusCode != HttpStatusCode.UnprocessableEntity)
                {
                    try
                    {
                        ErrorResponse error = JsonUtility.FromJson<ErrorResponse>(json);
                        detail = error?.detail ?? detail;
                        errorCode = error?.code;
                    }
                    catch (ArgumentException) { }
                }
                PurchaseReceipt Result = null;
                if (path.StartsWith("/v1/purchases", StringComparison.Ordinal))
                {
                    try
                    {
                        Result = JsonUtility.FromJson<PurchaseReceipt>(json);
                    }
                    catch (ArgumentException)
                    {
                    }
                }
                var retryAfter = response.Headers.RetryAfter;
                TimeSpan? retryDelay = retryAfter?.Delta ?? (retryAfter?.Date - DateTimeOffset.UtcNow);
                throw new BackendApiException((int)response.StatusCode, detail, Result, errorCode, retryDelay);
            }
            return json;
        }

        public void Dispose()
        {
            _sessionVersion++;
            _http.Dispose();
            AccessToken = null;
            _refreshToken = null;
        }
    }
}
