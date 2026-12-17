#if !UNITY_SERVER || UNITY_EDITOR
using TMPro;
using UnityEngine;
using VaticanDefendor.Client.Accounts;
using VaticanDefendor.Client.Presentation;
using VaticanDefendor.Combat;
using VaticanDefendor.Construction;
using VaticanDefendor.Tutorial;

namespace VaticanDefendor.Client.Shell
{
    public sealed partial class ClientShellView
    {
        // The disc keeps the marker readable on the top map; the column marks it in the battle view.
        private static readonly Vector3 TutorialMarkerDiscScale = new Vector3(4, 0.05f, 4);
        private static readonly Vector3 TutorialMarkerColumnScale = new Vector3(0.45f, 3, 0.45f);
        private static readonly Vector2 TutorialPauseWindowSize = new Vector2(538, 435);
        private RectTransform _tutorialPanel;
        private bool _tutorialPauseLayout;
        private UnityEngine.UI.Button _pauseMainMenuButton;
        private TMP_Text _tutorialSpeaker;
        private TMP_Text _tutorialSpeech;
        private TMP_Text _tutorialGoal;
        private GameObject _tutorialMarker;
        private TutorialMissionConfiguration _tutorialScript;
        private UnityEngine.UI.Button _artilleryButton;
        private UnityEngine.UI.Button _pauseShopButton;
        private UnityEngine.UI.Button _tutorialContinue;
        private UnityEngine.UI.Button _tutorialSkip;
        private GameObject _paletteRoot;
        private RectTransform _trainingCard;
        private TMP_Text _trainingTitle;
        private TMP_Text _trainingBody;
        private UnityEngine.UI.Button _trainingButton;
        private byte _tutorialPaletteKind;

        private void CreateTutorialPanel()
        {
            _tutorialPanel = CombatHudRelief.Plate(_battleArea, "TutorialDialogue");
            SiegeUiTheme.Place(_tutorialPanel, Vector2.up, Vector2.one, new Vector2(12, -390), new Vector2(-12, -170));
            _tutorialSpeaker = CombatUIFactory.Text(_tutorialPanel, "Speaker", "", Vector2.up, Vector2.zero, Vector2.zero, 20, _font);
            _tutorialSpeaker.color = SiegeUiTheme.Brass;
            _tutorialSpeaker.fontStyle = FontStyles.Bold;
            SiegeUiTheme.Place(_tutorialSpeaker.rectTransform, Vector2.up, Vector2.one, new Vector2(18, -38), new Vector2(-18, -8));
            _tutorialSpeech = CombatUIFactory.Text(_tutorialPanel, "Speech", "", Vector2.up, Vector2.zero, Vector2.zero, 21, _font);
            _tutorialSpeech.color = SiegeUiTheme.Ink;
            _tutorialSpeech.alignment = TextAlignmentOptions.TopLeft;
            _tutorialSpeech.enableAutoSizing = true;
            _tutorialSpeech.fontSizeMin = 14;
            _tutorialSpeech.fontSizeMax = 21;
            SiegeUiTheme.Place(_tutorialSpeech.rectTransform, Vector2.zero, Vector2.one, new Vector2(18, 86), new Vector2(-18, -40));
            _tutorialGoal = CombatUIFactory.Text(_tutorialPanel, "Goal", "", Vector2.zero, Vector2.zero, Vector2.zero, 20, _font);
            _tutorialGoal.color = SiegeUiTheme.Brass;
            _tutorialGoal.fontStyle = FontStyles.Bold;
            _tutorialGoal.enableAutoSizing = true;
            _tutorialGoal.fontSizeMin = 14;
            _tutorialGoal.fontSizeMax = 20;
            SiegeUiTheme.Place(_tutorialGoal.rectTransform, Vector2.zero, Vector2.right, new Vector2(18, 50), new Vector2(-18, 80));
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
        }

        private void SubmitTutorialAcknowledge()
        {
            _presenter?.SubmitTutorialAcknowledge(_model.Tutorial.Chapter, _model.Tutorial.Step);
        }

        private void RenderTutorial(ClientShellViewModel Model, bool bFinished, bool bGame)
        {
            ClientTutorialSnapshot Tutorial = Model.Tutorial;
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
                _tutorialSpeaker.text = $"{_tutorialScript.SpeakerName} · Глава {Tutorial.Chapter}. {Chapter.Title}";
                _tutorialSpeech.text = Tutorial.Failed ? _tutorialScript.FailureSpeech : Step.Speech;
                _tutorialGoal.text = Tutorial.Goal > 0 ? $"{Step.Goal}: {Tutorial.Progress}/{Tutorial.Goal}" : Step.Goal;
            }
            bool bDialogueContinue = bVisible && Tutorial.AwaitAcknowledge && Tutorial.TrainingPage == 0;
            _tutorialContinue.gameObject.SetActive(bDialogueContinue);
            _tutorialSkip.gameObject.SetActive(bVisible);
            RenderTraining(Model, Tutorial, bVisible);
            RenderTutorialMarker(Tutorial, bVisible);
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
            _paletteRoot.SetActive(!bLesson || Tutorial.PaletteKind != 0);
            _artilleryButton.gameObject.SetActive(!bLesson || Tutorial.ShowArtillery);
            _pauseShopButton.gameObject.SetActive(!bLesson);
            foreach (var Pair in _buildingButtons)
            {
                Pair.Value.gameObject.SetActive(!bLesson || (Tutorial.PaletteKind != 0 && (byte)Pair.Key == Tutorial.PaletteKind));
            }
            if (!bLesson)
            {
                _tutorialPaletteKind = 0;
                PreviousBuildings.gameObject.SetActive(true);
                NextBuildings.gameObject.SetActive(true);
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
                return;
            }
            byte Kind = Tutorial.PaletteKind;
            if (_tutorialPaletteKind != Kind && _buildingButtons.Count > 0)
            {
                _tutorialPaletteKind = Kind;
                _palette.anchoredPosition = Vector2.zero;
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(_palette);
                if (Kind == 0 && _selectedKind != 0)
                {
                    _selectedKind = 0;
                    CancelBuildGesture();
                }
                RefreshBuildingSelection();
            }
            if (Kind != 0 && _selectedKind != (StructureKind)Kind)
            {
                _selectedKind = (StructureKind)Kind;
                RefreshBuildingSelection();
            }
            PreviousBuildings.gameObject.SetActive(false);
            NextBuildings.gameObject.SetActive(false);
            if (Tutorial.FocusCount > 0 &&
                (_selectedStructure < Tutorial.FocusFirstId || _selectedStructure >= Tutorial.FocusFirstId + Tutorial.FocusCount))
            {
                _selectedStructure = Tutorial.FocusFirstId;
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
            string Title = "Энергия";
            string Body = "За настоящий забег списывается энергия.\nСчёт этой стражи не трогаем.";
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

        private static string LoadoutLines(EquippedWeapon[] Weapons)
        {
            if (Weapons == null || Weapons.Length == 0)
            {
                return "Меч\nУчебное копьё\nУчебный топор";
            }
            var Lines = new System.Text.StringBuilder();
            foreach (EquippedWeapon Weapon in Weapons)
            {
                if (Lines.Length > 0)
                {
                    Lines.Append('\n');
                }
                string Name = Weapon.ConfigurationId.ToString();
                if (Name.Contains("spear"))
                {
                    Name = "Учебное копьё";
                }
                else if (Name.Contains("axe"))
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
                _tutorialMarker = new GameObject("TutorialMarker");
                AddTutorialMarkerPart(TutorialMarkerDiscScale, TutorialMarkerDiscScale.y);
                AddTutorialMarkerPart(TutorialMarkerColumnScale, TutorialMarkerColumnScale.y);
            }
            RiverMapConfiguration Surface = _mapSurface.Surface;
            // A ford lies in shallow water; below the water plane the disc would be hidden.
            float Height = Surface != null
                ? Mathf.Max(Surface.Height(Tutorial.Marker.x, Tutorial.Marker.y), Surface.WaterLevel)
                : 0;
            _tutorialMarker.transform.position = new Vector3(Tutorial.Marker.x, Height, Tutorial.Marker.y);
            _tutorialMarker.SetActive(true);
        }

        private void AddTutorialMarkerPart(Vector3 Scale, float Elevation)
        {
            GameObject Part = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(Part.GetComponent<Collider>());
            Part.transform.SetParent(_tutorialMarker.transform, false);
            Part.transform.localPosition = new Vector3(0, Elevation, 0);
            Part.transform.localScale = Scale;
            Part.GetComponent<Renderer>().material.color = SiegeUiTheme.Brass;
        }

        private void DestroyTutorialMarker()
        {
            if (_tutorialMarker == null)
            {
                return;
            }
            foreach (Renderer Part in _tutorialMarker.GetComponentsInChildren<Renderer>(true))
            {
                Destroy(Part.sharedMaterial);
            }
            Destroy(_tutorialMarker);
            _tutorialMarker = null;
        }
    }
}
#endif
