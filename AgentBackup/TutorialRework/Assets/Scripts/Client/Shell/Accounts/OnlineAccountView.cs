#if !UNITY_SERVER || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using VaticanDefendor.Backend;
using VaticanDefendor.Client.Presentation;

namespace VaticanDefendor.Client.Accounts
{
    public sealed partial class OnlineAccountView : MonoBehaviour
    {
        private Canvas _canvas;
        private CanvasScaler _scaler;
        private Camera _backgroundCamera;
        private RectTransform _body;
        private CanvasGroup _accountBackdrop;
        private ConnectionLoadingScreen _connectionScreen;
        private Text _status;
        private CanvasGroup _group;
        private Font _font;
        private OnlineAccountPresenter _presenter;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly List<GameObject> _controls = new List<GameObject>();
        private bool _operationInProgress;
        private readonly Dictionary<(string Url, FilterMode Filter), Texture2D> _mediaImages = new();
        private readonly HttpClient _localMedia = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 8 * 1024 * 1024
        };
        private Action _logout;
        private GameObject _accountInput;
        private Action CloseShop;
        private bool bShopOverlay;
        [SerializeField] private Color ShopBackgroundColor = SiegeUiTheme.Background;
        [SerializeField] private Color ShopAccentColor = SiegeUiTheme.Brass;

        public void Initialize(BackendAccountClient account, Action startRun, Action logout, bool localLobby = false,
            int localCampaignStage = 1,
            Action startTutorial = null)
        {
            _logout = logout;
            _tutorialStart = startTutorial;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var root = new GameObject("Account", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            root.transform.SetParent(transform, false);
            _canvas = root.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;
            var Backdrop = root.AddComponent<UnityEngine.UI.Image>();
            Backdrop.color = ShopBackgroundColor;
            var cameraObject = new GameObject("Account background", typeof(Camera));
            cameraObject.transform.SetParent(root.transform, false);
            _backgroundCamera = cameraObject.GetComponent<Camera>();
            _backgroundCamera.clearFlags = CameraClearFlags.SolidColor;
            _backgroundCamera.backgroundColor = SiegeUiTheme.Background;
            _backgroundCamera.cullingMask = 0;
            _backgroundCamera.depth = -100;
            _scaler = root.GetComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _scaler.referenceResolution = AccountReferenceResolution;
            _scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _group = root.GetComponent<CanvasGroup>();
            var artwork = new GameObject("Account artwork", typeof(RectTransform), typeof(RawImage));
            artwork.SetActive(false);
            artwork.transform.SetParent(root.transform, false);
            _accountBackdrop = artwork.AddComponent<CanvasGroup>();
            var backdropRect = (RectTransform)artwork.transform;
            SiegeUiTheme.Place(backdropRect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            artwork.AddComponent<MenuAbbeyView>();
            var panel = new GameObject("Panel", typeof(RectTransform));
            panel.transform.SetParent(root.transform, false);
            _body = panel.GetComponent<RectTransform>();
            _body.anchorMin = _body.anchorMax = new Vector2(0.5f, 0.5f);
            _body.sizeDelta = new Vector2(660, 1100);
            _hubViewport = ShopPanel(_body, "Page viewport", Color.clear);
            Place(_hubViewport, Vector2.zero, Vector2.one, 0, 0, 0, 0);
            _hubViewport.gameObject.AddComponent<RectMask2D>();
            _status = TextObject(_body, "", new Vector2(0, -980), new Vector2(600, 100), 22);
            if (EventSystem.current == null)
            {
                _accountInput = new GameObject("Account input", typeof(EventSystem), typeof(InputSystemUIInputModule));
                _accountInput.transform.SetParent(root.transform, false);
            }
            _presenter = new OnlineAccountPresenter(this, account, startRun, _stop.Token);
            if (localLobby)
            {
                ShowLocalLobby(startRun, localCampaignStage);
            }
            else
            {
                ShowLogin();
            }
        }

        private void Clear(HubPage nextPage = HubPage.None, HubScreen screen = HubScreen.Main)
        {
            PrepareHubSlide(nextPage, screen);
            foreach (GameObject item in _controls)
            {
                item.SetActive(false);
                Destroy(item);
            }
            ResetShopLayout();
            _controls.Clear();
            _hubContent = null;
            _incomingGroup = null;
            _hubEnergyBalance = _hubEnergyTimer = _profileEnergyBalance = _profileEnergyCost = null;
            _hubStartButton = null;
            _loadoutRows.Clear();
            _loadoutCount = null;
            _saveLoadout = null;
            _loginPage = null;
            _hubPage = nextPage;
            _hubScreen = screen;
            if (nextPage == HubPage.None)
            {
                _accountBackdrop.gameObject.SetActive(false);
            }
            SetStatus("");
        }

        internal void ShowLobby(AccountProfile profile, long? prestige, PlayerEnergy energy, double energyReceivedAt,
            PlayerProgression progression, AvatarOption avatar, bool hasWeapons, bool openProfile)
        {
            _localStart = null;
            _hubAccount = new HubAccount
            {
                Profile = profile, Prestige = prestige, Progression = progression, Avatar = avatar, HasWeapons = hasWeapons
            };
            SetHubEnergy(energy, energyReceivedAt);
            if (openProfile)
            {
                ShowHubProfile();
            }
            else
            {
                ShowHubHome();
            }
        }

        internal void ShowSavedProfile(AccountProfile profile, AvatarOption avatar)
        {
            _hubAccount.Profile = profile;
            _hubAccount.Avatar = avatar;
            ShowHubProfile();
        }

        public void OpenShop(Action Closed)
        {
            CloseShop = Closed;
            bShopOverlay = true;
            ActivateAccountCanvas(backgroundCamera: false);
            Run(_presenter.LoadShop);
        }

        private void ReturnFromShop()
        {
            if (bShopOverlay)
            {
                bShopOverlay = false;
                Hide();
                CloseShop?.Invoke();
                CloseShop = null;
                return;
            }
            ShowHubHome();
        }

        private Color GetRarityColor(WeaponRarity Rarity)
        {
            switch (Rarity)
            {
                case WeaponRarity.Rare: return new Color(0.38f, 0.65f, 0.85f);
                case WeaponRarity.Epic: return new Color(0.69f, 0.49f, 0.83f);
                case WeaponRarity.Legendary: return new Color(0.91f, 0.67f, 0.29f);
                default: return new Color(0.61f, 0.70f, 0.66f);
            }
        }

        private static RectTransform AddWeaponFallback(RawImage target, WeaponConfiguration definition, Color accent,
            Vector2 size, float rotation)
        {
            target.raycastTarget = false;
            target.enabled = false;
            var fallback = new GameObject("WeaponFallback", typeof(RectTransform), typeof(WeaponPreviewGraphic));
            fallback.transform.SetParent(target.transform, false);
            var rectangle = fallback.GetComponent<RectTransform>();
            rectangle.sizeDelta = size;
            rectangle.localRotation = Quaternion.Euler(0, 0, rotation);
            fallback.GetComponent<WeaponPreviewGraphic>().Configure(definition.ModelIndex, accent);
            return rectangle;
        }

        private IEnumerator LoadWeaponImage(string url, RawImage target)
        {
            return LoadMediaImage(url, FilterMode.Bilinear, image =>
            {
                if (target == null)
                {
                    return;
                }
                target.texture = image;
                if (target.TryGetComponent(out AspectRatioFitter fit))
                {
                    fit.aspectRatio = (float)image.width / image.height;
                }
                target.enabled = true;
                target.transform.Find("WeaponFallback").gameObject.SetActive(false);
            });
        }

        private IEnumerator LoadMediaImage(string url, FilterMode filter, Action<Texture2D> show)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(_presenter.MediaBaseUrl, UriKind.Absolute, out Uri backend) ||
                !Uri.TryCreate(backend, url, out Uri address) ||
                (address.Scheme != Uri.UriSchemeHttps &&
                 !(address.Scheme == Uri.UriSchemeHttp && address.IsLoopback &&
                   backend.Scheme == Uri.UriSchemeHttp && backend.IsLoopback)))
            {
                yield break;
            }

            var key = (address.AbsoluteUri, filter);
            if (!_mediaImages.TryGetValue(key, out Texture2D image))
            {
                Texture2D downloaded;
                if (address.Scheme == Uri.UriSchemeHttp)
                {
                    // The local backend already opted into loopback HTTP. Keep the Player's global HTTP policy.
                    Task<byte[]> fetch = FetchLocalMediaImage(address);
                    while (!fetch.IsCompleted)
                    {
                        yield return null;
                    }
                    if (fetch.IsCanceled)
                    {
                        yield break;
                    }
                    if (fetch.IsFaulted)
                    {
                        Debug.LogWarning("Account image request failed: " + fetch.Exception.GetBaseException().Message);
                        yield break;
                    }
                    downloaded = new Texture2D(2, 2);
                    if (!downloaded.LoadImage(fetch.Result, markNonReadable: true))
                    {
                        Destroy(downloaded);
                        Debug.LogWarning("Account image contains invalid texture data.");
                        yield break;
                    }
                }
                else
                {
                    using var request = UnityEngine.Networking.UnityWebRequestTexture.GetTexture(address.AbsoluteUri);
                    request.timeout = 15;
                    yield return request.SendWebRequest();
                    if (request.result != UnityEngine.Networking.UnityWebRequest.Result.Success)
                    {
                        Debug.LogWarning("Account image request failed: " + request.error);
                        yield break;
                    }
                    downloaded = UnityEngine.Networking.DownloadHandlerTexture.GetContent(request);
                }
                if (_mediaImages.TryGetValue(key, out image))
                {
                    Destroy(downloaded);
                }
                else
                {
                    image = downloaded;
                    image.filterMode = filter;
                    _mediaImages.Add(key, image);
                }
            }

            show(image);
        }

        private async Task<byte[]> FetchLocalMediaImage(Uri address)
        {
            using HttpResponseMessage response = await _localMedia.GetAsync(address, _stop.Token);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync();
        }

        private static string RarityName(WeaponRarity Rarity)
        {
            switch (Rarity)
            {
                case WeaponRarity.Rare: return "Редкое";
                case WeaponRarity.Epic: return "Эпическое";
                case WeaponRarity.Legendary: return "Легендарное";
                default: return "Обычное";
            }
        }

        private static string OffensiveAbilityName(WeaponConfiguration Weapon)
        {
            switch (Weapon.SpecialAbility)
            {
                case SpecialAbilityKind.SweepingStrike: return "Стальной вихрь";
                case SpecialAbilityKind.Thrust: return "Громовой прорыв";
                case SpecialAbilityKind.Shockwave: return "Прыжок раскола";
                default: return AbilityName(Weapon.SpecialAbility);
            }
        }

        private static string DefensiveAbilityName(WeaponConfiguration Weapon)
        {
            if (Weapon.DefenseAbility == SpecialAbilityKind.Guard)
            {
                if (Weapon.DefensePulse > 0)
                {
                    return "Кольцо стражей";
                }
                if (Weapon.DefenseShield > 0)
                {
                    return "Клинковый заслон";
                }
            }
            if (Weapon.DefenseAbility == SpecialAbilityKind.HealingPulse)
            {
                return "Второе дыхание";
            }
            return AbilityName(Weapon.DefenseAbility);
        }

        private static string AbilityName(SpecialAbilityKind Ability)
        {
            switch (Ability)
            {
                case SpecialAbilityKind.SweepingStrike: return "Круговой удар";
                case SpecialAbilityKind.Thrust: return "Выпад";
                case SpecialAbilityKind.Shockwave: return "Ударная волна";
                case SpecialAbilityKind.Guard: return "Защита";
                case SpecialAbilityKind.HealingPulse: return "Исцеление";
                default: return "Без способности";
            }
        }

        public void SetBusy(string text)
        {
            _group.interactable = false;
            SetStatus(text);
        }

        public void ShowError(string text) => SetStatus(text);

        private void SetStatus(string text)
        {
            _status.text = text;
            bool visible = !string.IsNullOrEmpty(text);
            _status.gameObject.SetActive(visible);
            if (_hubContent != null && _hubPage != HubPage.Shop && _hubScreen != HubScreen.ProfileEditor)
            {
                _hubContent.offsetMin = new Vector2(_hubContent.offsetMin.x, HubContentBottom + (visible ? HubStatusHeight : 0));
            }
        }

        public void ShowConnectionLoading() => ShowLoadingScreen("Подключение…");

        private void ShowLoadingScreen(string caption)
        {
            FinishHubSlide();
            ActivateAccountCanvas(backgroundCamera: true);
            if (_connectionScreen == null)
            {
                _connectionScreen = ConnectionLoadingScreen.Create((RectTransform)_canvas.transform);
            }
            _connectionScreen.SetCaption(caption);
            _body.gameObject.SetActive(false);
            _accountBackdrop.gameObject.SetActive(false);
            _connectionScreen.gameObject.SetActive(true);
        }

        public void EndConnectionLoading()
        {
            if (_connectionScreen != null && _connectionScreen.gameObject.activeSelf)
            {
                _connectionScreen.gameObject.SetActive(false);
                _body.gameObject.SetActive(true);
                _accountBackdrop.gameObject.SetActive(_hubPage == HubPage.Home);
                _group.interactable = !_operationInProgress;
            }
        }

        public void HandOffConnectionScreen()
        {
            if (_connectionScreen != null && _connectionScreen.gameObject.activeSelf)
            {
                Hide();
            }
        }

        public void Hide()
        {
            FinishHubSlide();
            // The next lobby is a fresh display, even if the previous page is still in _controls.
            _hubContent = null;
            _incomingGroup = null;
            if (_connectionScreen != null)
            {
                _connectionScreen.gameObject.SetActive(false);
            }
            _accountBackdrop.gameObject.SetActive(false);
            _canvas.enabled = false;
            _body.gameObject.SetActive(false);
            _backgroundCamera.enabled = false;
            if (_accountInput != null) _accountInput.SetActive(false);
            _group.interactable = true;
        }

        public void ReturnToLobby()
        {
            EndConnectionLoading();
            ActivateAccountCanvas(backgroundCamera: true);
            bShopOverlay = false;
            Run(() => _presenter.LoadLobby());
        }

        public void ResetToLogin()
        {
            EndConnectionLoading();
            ActivateAccountCanvas(backgroundCamera: true);
            bShopOverlay = false;
            _hubAccount = null;
            _presenter.ClearSession();
            _group.interactable = true;
            ShowLogin();
        }

        private void ActivateAccountCanvas(bool backgroundCamera)
        {
            _canvas.enabled = true;
            _body.gameObject.SetActive(true);
            _backgroundCamera.enabled = backgroundCamera;
            if (_accountInput != null)
            {
                _accountInput.SetActive(true);
            }
        }

        private void Run(Func<Task> operation, string busyMessage = "Загрузка…", bool fullscreen = false)
        {
            if (_operationInProgress)
            {
                return;
            }

            _operationInProgress = true;
            SetBusy(fullscreen ? "" : busyMessage);
            if (fullscreen)
            {
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
                ShowLoadingScreen(busyMessage);
            }

            StartCoroutine(Observe(Execute(operation), busyMessage, fullscreen));
        }

        private static async Task Execute(Func<Task> operation) => await operation();

        private IEnumerator Observe(Task task, string busyMessage, bool fullscreen)
        {
            while (!task.IsCompleted)
            {
                yield return null;
            }
            if (_stop.IsCancellationRequested)
            {
                yield break;
            }

            _operationInProgress = false;
            _group.interactable = true;
            if (fullscreen)
            {
                EndConnectionLoading();
            }
            if (task.IsFaulted || task.IsCanceled)
            {
                if (fullscreen && _loginPage != null && _presenter.HasSession)
                {
                    // The session may have been issued even if the lobby could not be loaded.
                    ShowLogin();
                }
                Exception error = task.Exception?.GetBaseException();
                ShowError(task.IsCanceled ? "Запрос прерван. Повторите попытку." : error.Message);
            }
            else if (!fullscreen && _status.text == busyMessage)
            {
                SetStatus("");
            }
        }

        private Text TextObject(Transform parent, string value, Vector2 position, Vector2 size, int fontSize)
        {
            var item = new GameObject("Text", typeof(RectTransform), typeof(Text));
            item.transform.SetParent(parent, false);
            var text = item.GetComponent<Text>();
            text.font = _font;
            text.text = value;
            text.supportRichText = false;
            text.fontSize = fontSize;
            text.color = SiegeUiTheme.Ink;
            text.raycastTarget = false;
            text.alignment = TextAnchor.MiddleLeft;
            text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 1);
            text.rectTransform.pivot = new Vector2(0.5f, 1);
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = size;
            return text;
        }

        private void OnDestroy()
        {
            _stop.Cancel();
            _localMedia.Dispose();
            _stop.Dispose();
            foreach (Texture2D Image in _mediaImages.Values)
            {
                Destroy(Image);
            }
            _mediaImages.Clear();
            if (_ratingPlayerFont != null)
            {
                Destroy(_ratingPlayerFont);
            }
        }
    }
}
#endif
