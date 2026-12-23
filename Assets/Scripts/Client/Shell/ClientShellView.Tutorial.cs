#if !UNITY_SERVER || UNITY_EDITOR
using TMPro;
using UnityEngine;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.Construction;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Client.Shell
{
    public sealed partial class ClientShellView
    {
        // Ground ring plus a brass chevron, the same palette as the combat joystick.
        private static readonly Vector2 TutorialPauseWindowSize = new Vector2(538, 435);
        private RectTransform _tutorialPanel;
        private bool _tutorialPauseLayout;
        private UnityEngine.UI.Button _pauseMainMenuButton;
        private TMP_Text _tutorialSpeaker;
        private TMP_Text _tutorialSpeech;
        private TMP_Text _tutorialGoal;
        private GameObject _tutorialMarker;
        private Transform _tutorialMarkerArrow;
        private TutorialMissionConfiguration _tutorialScript;
        private UnityEngine.UI.Button _pauseShopButton;
        private UnityEngine.UI.Button _tutorialContinue;
        private UnityEngine.UI.Button _tutorialSkip;
        private RectTransform _trainingCard;
        private TMP_Text _trainingTitle;
        private TMP_Text _trainingBody;
        private UnityEngine.UI.Button _trainingButton;
        private byte _tutorialPaletteKind;
        private RectTransform _approach;
        private Vector3 TutorialCameraPosition;
        private bool bTutorialCameraInitialized;
        private bool bShowingTutorialHub;
        private bool bTutorialReturned;
        private Canvas TutorialCanvas;
        private VaticanDefendor.Bootstrap.OnlineStartup TutorialStartup;

        private Vector3 TutorialCameraTarget()
        {
            Vector3 Target = _model.HeroPosition;
            if (!_model.Tutorial.Active)
            {
                bTutorialCameraInitialized = false;
                return Target;
            }
            if (_model.Tutorial.FocusCamera)
            {
                Vector2 Marker = _model.Tutorial.Marker;
                Target = new Vector3(Marker.x, _worldPresentation.Surface.Height(Marker.x, Marker.y), Marker.y);
                if (_model.Tutorial.Chapter == (int)TutorialChapter.ChurchFirst && _model.Tutorial.Step == 1 &&
                    _model.Gameplay.EnemyPositions.Count == 1)
                {
                    Target = _model.Gameplay.EnemyPositions[0];
                }
            }
            else if (!bTutorialCameraInitialized || !_model.Tutorial.BlockControls ||
                (TutorialCameraPosition - Target).sqrMagnitude <= 0.01f)
            {
                bTutorialCameraInitialized = false;
                return Target;
            }
            if (!bTutorialCameraInitialized)
            {
                TutorialCameraPosition = _model.HeroPosition;
                bTutorialCameraInitialized = true;
            }
            TutorialCameraPosition = Vector3.Lerp(TutorialCameraPosition, Target,
                1 - Mathf.Exp(-Time.unscaledDeltaTime / _tutorialScript.CameraFocusSeconds));
            return TutorialCameraPosition;
        }

        private void SetTutorialHub(bool bVisible, bool bPractice)
        {
            if (!bVisible && !bShowingTutorialHub)
            {
                return;
            }
            if (TutorialStartup == null)
            {
                TutorialStartup = UnityEngine.Object.FindAnyObjectByType<VaticanDefendor.Bootstrap.OnlineStartup>();
            }
            TutorialStartup.PresentTutorialHub(bVisible, bPractice);
            if (bShowingTutorialHub == bVisible)
            {
                return;
            }
            bShowingTutorialHub = bVisible;
            if (bVisible && TutorialCanvas == null)
            {
                GameObject Overlay = new GameObject("TutorialHubOverlay", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.GraphicRaycaster));
                Overlay.transform.SetParent(_split.parent, false);
                SiegeUiTheme.Place((RectTransform)Overlay.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                TutorialCanvas = Overlay.GetComponent<Canvas>();
                TutorialCanvas.overrideSorting = true;
                TutorialCanvas.sortingOrder = 110;
            }
            Transform Parent = _battleArea;
            if (bVisible)
            {
                Parent = TutorialCanvas.transform;
            }
            _tutorialPanel.SetParent(Parent, false);
            _trainingCard.SetParent(Parent, false);
            _tutorialPanel.anchoredPosition = new Vector2(20, 122);
            if (bVisible)
            {
                _tutorialPanel.anchoredPosition = new Vector2(20, 182);
            }
            TutorialCanvas.gameObject.SetActive(bVisible);
        }

        private void CreateTutorialPanel()
        {
            _tutorialPanel = CombatHudRelief.Plate(_battleArea, "TutorialDialogue");
            _tutorialPanel.anchorMin = _tutorialPanel.anchorMax = _tutorialPanel.pivot = Vector2.zero;
            _tutorialPanel.anchoredPosition = new Vector2(20, 122);
            _tutorialPanel.sizeDelta = new Vector2(420, 240);
            _tutorialSpeaker = CombatUIFactory.Text(_tutorialPanel, "Speaker", "", Vector2.up, Vector2.zero, Vector2.zero, 20, _font);
            _tutorialSpeaker.color = SiegeUiTheme.Brass;
            _tutorialSpeaker.fontStyle = FontStyles.Bold;
            SiegeUiTheme.Place(_tutorialSpeaker.rectTransform, Vector2.up, Vector2.one, new Vector2(18, -34), new Vector2(-18, -8));
            _tutorialSpeech = CombatUIFactory.Text(_tutorialPanel, "Speech", "", Vector2.up, Vector2.zero, Vector2.zero, 21, _font);
            _tutorialSpeech.color = SiegeUiTheme.Ink;
            _tutorialSpeech.alignment = TextAlignmentOptions.TopLeft;
            _tutorialSpeech.enableAutoSizing = true;
            _tutorialSpeech.fontSizeMin = 14;
            _tutorialSpeech.fontSizeMax = 21;
            _tutorialGoal = CombatUIFactory.Text(_tutorialPanel, "Goal", "", Vector2.zero, Vector2.zero, Vector2.zero, 24, _font);
            _tutorialGoal.color = SiegeUiTheme.Ink;
            _tutorialGoal.fontStyle = FontStyles.Bold;
            _tutorialGoal.enableAutoSizing = true;
            _tutorialGoal.fontSizeMin = 14;
            _tutorialGoal.fontSizeMax = 24;
            // The panel sits over the combat surface; it must not take touches from the joystick.
            foreach (UnityEngine.UI.Graphic Graphic in _tutorialPanel.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
            {
                Graphic.raycastTarget = false;
            }
            _tutorialContinue = MakeButton(_tutorialPanel, "TutorialContinue", "Дальше", new Vector2(1, 0), new Vector2(-16, 8),
                new Vector2(156, 40), SubmitTutorialAcknowledge, primary: true, combat: true);
            _tutorialContinue.gameObject.SetActive(false);
            _tutorialSkip = MakeButton(_tutorialPanel, "TutorialSkip", "Пропустить", new Vector2(0, 0), new Vector2(16, 8),
                new Vector2(188, 40), SubmitTutorialAcknowledge, combat: true);
            _tutorialSkip.gameObject.SetActive(false);
            _trainingCard = CombatHudRelief.Plate(_battleArea, "TutorialTraining");
            SiegeUiTheme.Place(_trainingCard, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(-270, 150), new Vector2(270, 640));
            _trainingTitle = CombatUIFactory.Text(_trainingCard, "Title", "", Vector2.up, Vector2.zero, Vector2.zero, 26, _font);
            _trainingTitle.color = SiegeUiTheme.Brass;
            _trainingTitle.fontStyle = FontStyles.Bold;
            _trainingTitle.alignment = TextAlignmentOptions.Center;
            SiegeUiTheme.Place(_trainingTitle.rectTransform, Vector2.up, Vector2.one, new Vector2(18, -52), new Vector2(-18, -12));
            _trainingBody = CombatUIFactory.Text(_trainingCard, "Body", "", Vector2.up, Vector2.zero, Vector2.zero, 22, _font);
            _trainingBody.color = SiegeUiTheme.Ink;
            _trainingBody.alignment = TextAlignmentOptions.TopLeft;
            _trainingBody.enableAutoSizing = true;
            _trainingBody.fontSizeMin = 16;
            _trainingBody.fontSizeMax = 22;
            SiegeUiTheme.Place(_trainingBody.rectTransform, Vector2.zero, Vector2.one, new Vector2(22, 78), new Vector2(-22, -58));
            _trainingButton = MakeButton(_trainingCard, "TrainingContinue", "Дальше", new Vector2(0.5f, 0), new Vector2(0, 16),
                new Vector2(320, 52), SubmitTutorialAcknowledge, primary: true, combat: true);
            _trainingCard.gameObject.SetActive(false);
            _tutorialPanel.gameObject.SetActive(false);
            CreateApproachArrows();
        }

        private void LayoutTutorialPanel()
        {
            float Width = Mathf.Min(420f, _battleArea.rect.width - _presentation.RunRadius * 2f - 82f);
            float GoalHeight = Mathf.Ceil(_tutorialGoal.GetPreferredValues(_tutorialGoal.text, Width - 36f, 0f).y);
            float SpeechHeight = Mathf.Ceil(_tutorialSpeech.GetPreferredValues(_tutorialSpeech.text, Width - 36f, 0f).y);
            _tutorialPanel.sizeDelta = new Vector2(Width, 106f + GoalHeight + SpeechHeight);
            SiegeUiTheme.Place(_tutorialGoal.rectTransform, Vector2.up, Vector2.one,
                new Vector2(18, -38f - GoalHeight), new Vector2(-18, -38));
            SiegeUiTheme.Place(_tutorialSpeech.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(18, 60), new Vector2(-18, -46f - GoalHeight));
        }

        private void CreateApproachArrows()
        {
            GameObject Root = new GameObject("TutorialApproach", typeof(RectTransform));
            Root.transform.SetParent(_battleArea, false);
            _approach = Root.GetComponent<RectTransform>();
            _approach.anchorMin = _approach.anchorMax = new Vector2(0.5f, 0.5f);
            _approach.pivot = new Vector2(0.5f, 0.5f);
            _approach.sizeDelta = new Vector2(40f, 96f);
            for (int Index = 0; Index < 3; Index++)
            {
                TMP_Text Arrow = CombatUIFactory.Text(Root.transform, "Arrow" + Index, "▲", new Vector2(0.5f, 0f), new Vector2(0f, 8f + Index * 28f), new Vector2(40f, 32f), 28, _font);
                Arrow.alignment = TextAlignmentOptions.Center;
                Arrow.color = SiegeUiTheme.Brass;
                Arrow.raycastTarget = false;
            }
            _approach.gameObject.SetActive(false);
        }

        private void SubmitTutorialAcknowledge()
        {
            _presenter?.SubmitTutorialAcknowledge(_model.Tutorial.Chapter, _model.Tutorial.Step);
        }

        private void RenderTutorial(ClientShellViewModel Model, bool bFinished, bool bGame)
        {
            ClientTutorialSnapshot Tutorial = Model.Tutorial;
            if (Tutorial.Completed && bFinished && !bTutorialReturned)
            {
                bTutorialReturned = true;
                UnityEngine.Object.FindAnyObjectByType<VaticanDefendor.Bootstrap.OnlineStartup>().ReturnToLobby(showLocalMenu: true);
                return;
            }
            bool bHub = Tutorial.Active && Tutorial.InHub && !bFinished && bGame && Model.Screen == ClientShellScreen.Game;
            SetTutorialHub(bHub, Tutorial.ShowWheel);
            ApplyTutorialControls(Tutorial);
            if (!Tutorial.Active)
            {
                return;
            }
            if (_tutorialScript == null)
            {
                _tutorialScript = TutorialSession.Load(GameplayEnemyKindCount());
            }
            if (!_tutorialPauseLayout)
            {
                _tutorialPauseLayout = true;
                TopBand((RectTransform)_pauseMainMenuButton.transform, 33, 337, 400);
                _pauseWindow.sizeDelta = TutorialPauseWindowSize;
            }
            bool bVisible = bGame && !bFinished && Tutorial.Chapter >= 1 && Tutorial.Chapter <= _tutorialScript.Chapters.Length &&
                Model.Screen == ClientShellScreen.Game;
            _tutorialPanel.gameObject.SetActive(bVisible);
            if (bVisible)
            {
                TutorialChapterScript Chapter = _tutorialScript.Chapters[Tutorial.Chapter - 1];
                TutorialStepScript Step = Chapter.Steps[Mathf.Clamp(Tutorial.Step, 0, Chapter.Steps.Length - 1)];
                _tutorialSpeaker.text = $"Глава {Tutorial.Chapter}. {Chapter.Title}";
                _tutorialSpeech.text = Tutorial.Failed ? _tutorialScript.FailureSpeech : Step.Speech;
                if (IsTutorialSpecialReady)
                {
                    _tutorialSpeech.text = _tutorialScript.SpecialReadySpeech;
                    if (Model.Gameplay.Action.ChargeProgress > 0)
                    {
                        _tutorialSpeech.text = _tutorialScript.SpecialChargeSpeech;
                    }
                    if (IsSpecialCharged)
                    {
                        _tutorialSpeech.text = _tutorialScript.SpecialReleaseSpeech;
                    }
                }
                _tutorialGoal.text = Tutorial.Goal > 0 ? $"{Step.Goal}: {Tutorial.Progress}/{Tutorial.Goal}" : Step.Goal;
                LayoutTutorialPanel();
            }
            bool bDialogueContinue = bVisible && Tutorial.AwaitAcknowledge && Tutorial.TrainingPage == 0;
            _tutorialContinue.gameObject.SetActive(bDialogueContinue);
            _tutorialSkip.gameObject.SetActive(bVisible);
            RenderTraining(Model, Tutorial, bVisible);
            RenderTutorialMarker(Tutorial, bVisible);
            RenderApproachArrows(Tutorial, bVisible);
            if (bFinished)
            {
                _resultTitle.text = _tutorialScript.CompletionTitle;
                _resultTitle.color = SiegeUiTheme.Brass;
                _resultText.text = _tutorialScript.CompletionText;
                _returnButton.interactable = true;
                _returnButton.transform.Find("Label").GetComponent<TMP_Text>().text = "В главное меню";
            }
        }

        private int GameplayEnemyKindCount()
        {
            Unity.Entities.World World = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            using Unity.Entities.EntityQuery Query = World.EntityManager.CreateEntityQuery(typeof(VaticanDefendor.Gameplay.RunGameplayConfiguration));
            return World.EntityManager.GetComponentObject<VaticanDefendor.Gameplay.RunGameplayConfiguration>(Query.GetSingletonEntity())
                .Configuration.Enemies.Length;
        }

        private void ApplyTutorialControls(ClientTutorialSnapshot Tutorial)
        {
            bool bLesson = Tutorial.Active;
            _pauseShopButton.gameObject.SetActive(!bLesson);
            foreach (var Pair in _buildingButtons)
            {
                Pair.Value.gameObject.SetActive(!bLesson || (Tutorial.PaletteKind != 0 && (byte)Pair.Key == Tutorial.PaletteKind));
            }
            if (!bLesson)
            {
                _tutorialPaletteKind = 0;
                if (_trainingCard != null)
                {
                    _trainingCard.gameObject.SetActive(false);
                }
                if (_tutorialContinue != null)
                {
                    _tutorialContinue.gameObject.SetActive(false);
                }
                if (_tutorialSkip != null)
                {
                    _tutorialSkip.gameObject.SetActive(false);
                }
                if (_approach != null)
                {
                    _approach.gameObject.SetActive(false);
                }
                return;
            }
            byte Kind = Tutorial.PaletteKind;
            if (_tutorialPaletteKind != Kind && _buildingButtons.Count > 0)
            {
                _tutorialPaletteKind = Kind;
                CancelConstruction();
            }
        }

        private void RenderTraining(ClientShellViewModel Model, ClientTutorialSnapshot Tutorial, bool bVisible)
        {
            bool bShow = bVisible && Tutorial.TrainingPage != 0;
            _trainingCard.gameObject.SetActive(bShow);
            if (!bShow)
            {
                return;
            }
            _trainingCard.anchoredPosition = new Vector2(0,
                _tutorialPanel.anchoredPosition.y + _tutorialPanel.rect.height + 16f + _trainingCard.rect.height * 0.5f);
            string Title = "Энергия";
            string Body = "В настоящем забеге списывается энергия.\nВ обучении счёт аккаунта не меняется.";
            string Action = "Дальше";
            if (Tutorial.TrainingPage == TutorialMission.PageShop)
            {
                Title = "Магазин";
                Body = ShopLines();
                Action = "Взять учебное копьё";
            }
            else if (Tutorial.TrainingPage == TutorialMission.PageLoadout)
            {
                Title = "Набор";
                Body = LoadoutLines(Model.Gameplay.Weapons);
            }
            else if (Tutorial.TrainingPage == TutorialMission.PageRating)
            {
                Title = "Рейтинг";
                Body = "Место появится после первого зачтённого забега.";
            }
            _trainingTitle.text = Title;
            if (Tutorial.InHub && Tutorial.Step == 0)
            {
                _trainingTitle.text = "Победа";
            }
            _trainingBody.text = Body;
            _trainingButton.transform.Find("Label").GetComponent<TMP_Text>().text = Action;
        }

        private string ShopLines()
        {
            if (_tutorialScript?.TrainingShop == null)
            {
                return "";
            }
            var Lines = new System.Text.StringBuilder();
            foreach (VaticanDefendor.TutorialShopOffer Offer in _tutorialScript.TrainingShop)
            {
                if (Lines.Length > 0)
                {
                    Lines.Append('\n');
                }
                Lines.Append(Offer.Title).Append(" — ").Append(Offer.Price).Append(" престижа");
            }
            return Lines.ToString();
        }

        private static string LoadoutLines(ClientWeaponSnapshot[] Weapons)
        {
            if (Weapons == null || Weapons.Length == 0)
            {
                return "Меч\nУчебное копьё\nУчебный топор";
            }
            var Lines = new System.Text.StringBuilder();
            foreach (ClientWeaponSnapshot Weapon in Weapons)
            {
                if (Lines.Length > 0)
                {
                    Lines.Append('\n');
                }
                string Name;
                if (Weapon.ModelIndex == 1)
                {
                    Name = "Учебное копьё";
                }
                else if (Weapon.ModelIndex == 2)
                {
                    Name = "Учебный топор";
                }
                else
                {
                    Name = "Меч";
                }
                Lines.Append(Name);
            }
            return Lines.ToString();
        }

        private void RenderApproachArrows(ClientTutorialSnapshot Tutorial, bool bVisible)
        {
            if (_approach == null)
            {
                return;
            }
            Camera Battle = _battleSurface != null ? _battleSurface.OutputCamera : null;
            Vector2 Hero = new Vector2(_model.HeroPosition.x, _model.HeroPosition.z);
            bool bShow = bVisible && Tutorial.Approach && Battle != null && _model.HasHero &&
                Vector2.Distance(Hero, Tutorial.Marker) > 3.5f;
            _approach.gameObject.SetActive(bShow);
            if (!bShow)
            {
                return;
            }
            Vector3 World = new Vector3(Tutorial.Marker.x, _model.HeroPosition.y, Tutorial.Marker.y);
            Vector3 Viewport = Battle.WorldToViewportPoint(World);
            Vector2 Direction = new Vector2(Viewport.x - 0.5f, Viewport.y - 0.5f);
            if (Viewport.z < 0f)
            {
                Direction = -Direction;
            }
            if (Direction.sqrMagnitude < 0.0001f)
            {
                Direction = Vector2.up;
            }
            Rect Area = _battleArea.rect;
            Vector2 Half = Area.size * 0.5f - new Vector2(72f, 72f);
            float Scale = Mathf.Min(Half.x / Mathf.Max(0.001f, Mathf.Abs(Direction.x)), Half.y / Mathf.Max(0.001f, Mathf.Abs(Direction.y)));
            _approach.anchoredPosition = Direction * Scale;
            _approach.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(Direction.y, Direction.x) * Mathf.Rad2Deg - 90f);
        }

        private void RenderTutorialMarker(ClientTutorialSnapshot Tutorial, bool bVisible)
        {
            bool bShow = bVisible && Tutorial.ShowMarker;
            if (!bShow)
            {
                if (_tutorialMarker != null)
                {
                    _tutorialMarker.SetActive(false);
                }
                return;
            }
            if (_tutorialMarker == null)
            {
                CreateTutorialWorldMarker();
            }
            RiverMapConfiguration Surface = _battleSurface.Surface;
            // A ford lies in shallow water; below the water plane the disc would be hidden.
            float Height = Surface != null
                ? Mathf.Max(Surface.Height(Tutorial.Marker.x, Tutorial.Marker.y), Surface.WaterLevel)
                : 0;
            _tutorialMarker.transform.position = new Vector3(Tutorial.Marker.x, Height, Tutorial.Marker.y);
            _tutorialMarker.SetActive(true);
            if (_tutorialMarkerArrow != null)
            {
                _tutorialMarkerArrow.localPosition = new Vector3(0f, 2.35f + Mathf.Sin(Time.unscaledTime * 2.4f) * 0.18f, 0f);
                Camera BattleCamera = _battleSurface != null ? _battleSurface.OutputCamera : null;
                if (BattleCamera != null)
                {
                    Vector3 TowardCamera = BattleCamera.transform.position - _tutorialMarkerArrow.position;
                    TowardCamera.y = 0f;
                    if (TowardCamera.sqrMagnitude > 0.01f)
                    {
                        _tutorialMarkerArrow.rotation = Quaternion.LookRotation(TowardCamera);
                    }
                }
            }
        }

        private void CreateTutorialWorldMarker()
        {
            _tutorialMarker = new GameObject("TutorialMarker");
            Material Brass = TutorialMarkerMaterial(SiegeUiTheme.Brass, 0.55f);
            Material Ink = TutorialMarkerMaterial(SiegeUiTheme.Inset, 0.2f);
            AddTutorialMarkerMesh("RingShade", TutorialRingMesh(1.55f, 2.45f, 32), Ink, new Vector3(0f, 0.05f, 0f));
            AddTutorialMarkerMesh("Ring", TutorialRingMesh(1.75f, 2.2f, 32), Brass, new Vector3(0f, 0.1f, 0f));
            _tutorialMarkerArrow = AddTutorialMarkerMesh("Arrow", TutorialArrowMesh(), Brass, new Vector3(0f, 2.35f, 0f)).transform;
        }

        private GameObject AddTutorialMarkerMesh(string Name, Mesh Mesh, Material Material, Vector3 LocalPosition)
        {
            GameObject Part = new GameObject(Name);
            Part.transform.SetParent(_tutorialMarker.transform, false);
            Part.transform.localPosition = LocalPosition;
            Part.AddComponent<MeshFilter>().sharedMesh = Mesh;
            MeshRenderer Renderer = Part.AddComponent<MeshRenderer>();
            Renderer.sharedMaterial = Material;
            Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Renderer.receiveShadows = false;
            return Part;
        }

        private static Material TutorialMarkerMaterial(Color Color, float Emission)
        {
            Shader Lit = Shader.Find("Universal Render Pipeline/Lit");
            if (Lit == null)
            {
                Lit = Shader.Find("Universal Render Pipeline/Unlit");
            }
            Material Material = new Material(Lit);
            Material.color = Color;
            if (Material.HasProperty("_EmissionColor"))
            {
                Material.EnableKeyword("_EMISSION");
                Material.SetColor("_EmissionColor", Color * Emission);
            }
            return Material;
        }

        private static Mesh TutorialRingMesh(float Inner, float Outer, int Sides)
        {
            Mesh Mesh = new Mesh { name = "TutorialRing" };
            Vector3[] Vertices = new Vector3[(Sides + 1) * 2];
            int[] Triangles = new int[Sides * 6];
            for (int Index = 0; Index <= Sides; Index++)
            {
                float Angle = Index * Mathf.PI * 2f / Sides;
                Vector3 Direction = new Vector3(Mathf.Sin(Angle), 0f, Mathf.Cos(Angle));
                Vertices[Index * 2] = Direction * Inner;
                Vertices[Index * 2 + 1] = Direction * Outer;
            }
            for (int Index = 0; Index < Sides; Index++)
            {
                int Vertex = Index * 2;
                int Triangle = Index * 6;
                Triangles[Triangle] = Vertex;
                Triangles[Triangle + 1] = Vertex + 1;
                Triangles[Triangle + 2] = Vertex + 3;
                Triangles[Triangle + 3] = Vertex;
                Triangles[Triangle + 4] = Vertex + 3;
                Triangles[Triangle + 5] = Vertex + 2;
            }
            Mesh.vertices = Vertices;
            Mesh.triangles = Triangles;
            Mesh.RecalculateNormals();
            return Mesh;
        }

        private static Mesh TutorialArrowMesh()
        {
            // Chevron in the XY plane, tip down, so LookRotation shows it to the battle camera.
            Vector3 Tip = new Vector3(0f, -0.55f, 0f);
            Vector3 Left = new Vector3(-0.62f, 0.42f, 0f);
            Vector3 Right = new Vector3(0.62f, 0.42f, 0f);
            Vector3 Notch = new Vector3(0f, 0.02f, 0f);
            const float Depth = 0.07f;
            Vector3[] Face = { Tip, Right, Notch, Tip, Notch, Left };
            Vector3[] Vertices = new Vector3[Face.Length * 2];
            int[] Triangles = new int[Face.Length * 2];
            for (int Index = 0; Index < Face.Length; Index++)
            {
                Vertices[Index] = Face[Index] + Vector3.forward * Depth;
                Vertices[Index + Face.Length] = Face[Index] - Vector3.forward * Depth;
                Triangles[Index] = Index;
                Triangles[Index + Face.Length] = Face.Length * 2 - 1 - Index;
            }
            Mesh Mesh = new Mesh { name = "TutorialArrow" };
            Mesh.vertices = Vertices;
            Mesh.triangles = Triangles;
            Mesh.RecalculateNormals();
            return Mesh;
        }

        private void DestroyTutorialMarker()
        {
            if (_tutorialMarker == null)
            {
                return;
            }
            foreach (MeshFilter Filter in _tutorialMarker.GetComponentsInChildren<MeshFilter>(true))
            {
                if (Filter.sharedMesh != null)
                {
                    Destroy(Filter.sharedMesh);
                }
            }
            foreach (Renderer Part in _tutorialMarker.GetComponentsInChildren<Renderer>(true))
            {
                Destroy(Part.sharedMaterial);
            }
            Destroy(_tutorialMarker);
            _tutorialMarker = null;
            _tutorialMarkerArrow = null;
        }
    }
}
#endif
