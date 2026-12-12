using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Quest Book physique 100 % diegetique tenu devant la camera (QuestBook_Physique) :
    /// - Ouverture via exemplaire physique sur l'etabli (touche E) ou ceinture (Tab PC, Select DualSense, bouton "LIVRE" iPhone 16e).
    /// - Regle Single-Hand : range temporairement l'outil tenu avant d'ouvrir le livre, puis le restitue a la fermeture (A / Echap / Tab).
    /// - Anime l'ouverture physique des couvertures (Couverture_Gauche & Couverture_Droite a 150 deg).
    /// </summary>
    public class DiegeticQuestBook : MonoBehaviour
    {
        public static DiegeticQuestBook Instance { get; private set; }

        [Header("References")]
        public FPSInteractionController fpsController;
        public OrientationManager orientationManager;
        public GameObject bookModelInstance;

        [Header("Animation Ouverture 150 deg")]
        [SerializeField] private float openAnimSpeed = 7.5f;
        [SerializeField] private float closedCoverAngle = 86f;
        [SerializeField] private float openCoverAngle = 15f; // 180 - 2*15 = 150 deg d'ouverture !

        public bool IsOpen { get; private set; }
        public int CurrentChapterIndex { get; private set; }
        public QuestDefinition SelectedQuest { get; private set; }
        public int TotalQuestCount { get; private set; }
        public int CompletedQuestCount => _completedIds.Count;
        public string LastMysteryRewardText { get; private set; } = "";

        private Transform _leftCover;
        private Transform _rightCover;
        private float _openLerp;
        private GameObject _activeWorldBookVisual;

        private List<QuestChapterDefinition> _chapters;
        private readonly Dictionary<string, QuestDefinition> _questById = new Dictionary<string, QuestDefinition>();
        private readonly HashSet<string> _completedIds = new HashSet<string>();

        // World Space Canvas Page Gauche (Arbre en silhouette + fleches)
        private Canvas _leftCanvas;
        private Text _chapterTitleText;
        private Text _chapterProgressText;
        private RectTransform _btnPrevChap;
        private RectTransform _btnNextChap;
        private RectTransform _graphArea;
        private readonly List<RectTransform> _nodeRects = new List<RectTransform>();
        private readonly List<Image> _nodeImages = new List<Image>();
        private readonly List<Text> _nodeLabels = new List<Text>();
        private readonly List<QuestDefinition> _nodeQuests = new List<QuestDefinition>();
        private readonly List<QuestNodeState> _cachedNodeStates = new List<QuestNodeState>();
        private readonly List<GameObject> _arrowObjects = new List<GameObject>();
        private RectTransform _leftPageRootRect;
        private RectTransform _rightPageRootRect;
        private bool _hasAnyReadyCached;
        private float _lastToggleUnscaledTime = -10f;

        // World Space Canvas Page Droite (Detail + Recompenses + Tirage + Validation)
        private Canvas _rightCanvas;
        private Text _detailTitleText;
        private Text _detailDescText;
        private Text _detailProgressText;
        private Text _fixedRewardText;
        private Text _mysteryRewardText;
        private RectTransform _btnClaimRect;
        private Image _btnClaimImage;
        private Text _btnClaimText;
        private RectTransform _btnCloseRect;
        private Image _goldFlashOverlay;

        // Animation tirage aleatoire & flash dore de felicitation
        private float _goldFlashTimer;
        private float _mysteryRollTimer;
        private bool _isRollingMystery;
        private string _pendingMysteryFinalText;

        private static readonly string[] MysteryPool =
        {
            "Bonus Surprise : +35 EUR",
            "Bonus Surprise : +75 EUR",
            "Lot Bois Noble : +1 Contreplaque",
            "Lot Vitrerie : +1 Plaque Verre",
            "Lot Quincaillerie : +1 Charnieres",
            "Lot Tapisserie : +1 Coussin Tissu",
            "Regain Energie : +35% NRJ",
            "Prime Artisan : +120 EUR"
        };

        private void Awake()
        {
            Instance = this;
            if (fpsController == null) fpsController = FindAnyObjectByType<FPSInteractionController>();
            if (orientationManager == null) orientationManager = FindAnyObjectByType<OrientationManager>();

            _chapters = QuestBookData.BuildFullCatalog();
            TotalQuestCount = 0;
            for (int c = 0; c < _chapters.Count; c++)
            {
                foreach (QuestDefinition q in _chapters[c].quests)
                {
                    _questById[q.id] = q;
                    TotalQuestCount++;
                }
            }

            SetupBookHierarchyAndPages();
            EnsureTrackerAndOverlay();
            SelectChapter(0);
            SetBookClosedImmediate();
        }

        private void EnsureTrackerAndOverlay()
        {
            if (QuestProgressTracker.Instance == null)
                gameObject.AddComponent<QuestProgressTracker>();
            if (QuestBookSystem.Instance == null)
            {
                QuestBookSystem sys = gameObject.AddComponent<QuestBookSystem>();
                sys.questBook = this;
                sys.orientationManager = orientationManager;
            }
        }

        private void OnEnable()
        {
            if (QuestProgressTracker.Instance != null)
                QuestProgressTracker.Instance.OnProgressChanged += HandleProgressChanged;
        }

        private void Start()
        {
            EnsureTrackerAndOverlay();
            if (QuestProgressTracker.Instance != null)
            {
                QuestProgressTracker.Instance.OnProgressChanged -= HandleProgressChanged;
                QuestProgressTracker.Instance.OnProgressChanged += HandleProgressChanged;
            }
            RecomputeHasAnyReadyCache();
        }

        private void OnDisable()
        {
            if (QuestProgressTracker.Instance != null)
                QuestProgressTracker.Instance.OnProgressChanged -= HandleProgressChanged;
        }

        private void HandleProgressChanged()
        {
            RecomputeHasAnyReadyCache();
            if (IsOpen)
            {
                RefreshChapterPage();
                RefreshDetailPage();
            }
        }

        public List<string> ExportCompletedQuestIds() => new List<string>(_completedIds);

        public void ImportCompletedQuestIds(List<string> ids)
        {
            _completedIds.Clear();
            if (ids != null)
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    if (!string.IsNullOrEmpty(ids[i]))
                        _completedIds.Add(ids[i]);
                }
            }
            RecomputeHasAnyReadyCache();
            if (IsOpen)
            {
                RefreshChapterPage();
                RefreshDetailPage();
            }
        }

        private void SetupBookHierarchyAndPages()
        {
            if (bookModelInstance == null) return;

            _leftCover = FindDeepChild(bookModelInstance.transform, "Couverture_Gauche");
            _rightCover = FindDeepChild(bookModelInstance.transform, "Couverture_Droite");

            // Detecte automatiquement le cote X et Z de chaque couverture apres export FBX
            float leftSignX = -1f;
            float rightSignX = 1f;
            float pageFrontZ = -0.017f;

            if (_leftCover != null)
            {
                MeshFilter mf = _leftCover.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds b = mf.sharedMesh.bounds;
                    leftSignX = b.center.x <= 0f ? -1f : 1f;
                    pageFrontZ = b.min.z - 0.0025f;
                }
                BuildLeftPageWorldCanvas(_leftCover, new Vector3(leftSignX * 0.106f, 0f, pageFrontZ));
            }

            if (_rightCover != null)
            {
                MeshFilter mf = _rightCover.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds b = mf.sharedMesh.bounds;
                    rightSignX = b.center.x >= 0f ? 1f : -1f;
                    pageFrontZ = b.min.z - 0.0025f;
                }
                BuildRightPageWorldCanvas(_rightCover, new Vector3(rightSignX * 0.106f, 0f, pageFrontZ));
            }
        }

        public void ToggleOpen()
        {
            if (IsOpen) CloseBook();
            else OpenBook();
        }

        public void OpenFromWorldBook(GameObject worldBookVisual)
        {
            if (IsOpen) return;
            _activeWorldBookVisual = worldBookVisual;
            OpenBook();
            if (IsOpen && _activeWorldBookVisual != null)
                _activeWorldBookVisual.SetActive(false);
        }

        public void OpenBook()
        {
            if (IsOpen) return;
            if (Time.unscaledTime - _lastToggleUnscaledTime < 0.16f) return;
            if (DiegeticMainMenuExistsAndActive()) return;
            if (VanController.ActiveDrivingVan != null && VanController.ActiveDrivingVan.IsDriving) return;
            if (TraficVehicleController.ActiveVehicle != null && TraficVehicleController.ActiveVehicle.IsPlayerSeated) return;

            // Regle Single-Hand : range temporairement l'outil tenu (ou pose le bois) avant d'ouvrir le livre
            if (fpsController != null)
                fpsController.TemporarilyStowHandForQuestBook();

            _lastToggleUnscaledTime = Time.unscaledTime;
            IsOpen = true;
            if (bookModelInstance != null) bookModelInstance.SetActive(true);
            QuestBookSystem.Instance?.SetOverlayVisible(true);

            if (fpsController != null)
            {
                fpsController.SetGameplayEnabled(false);
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            RecomputeHasAnyReadyCache();
            RefreshChapterPage();
            RefreshDetailPage();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.BookPageFlipClip,
                Camera.main != null ? Camera.main.transform.position : transform.position, 0.75f);
        }

        public void CloseBook()
        {
            if (!IsOpen) return;
            if (Time.unscaledTime - _lastToggleUnscaledTime < 0.16f) return;
            _lastToggleUnscaledTime = Time.unscaledTime;
            IsOpen = false;
            _isRollingMystery = false;
            QuestBookSystem.Instance?.SetOverlayVisible(false);

            if (_activeWorldBookVisual != null)
            {
                _activeWorldBookVisual.SetActive(true);
                _activeWorldBookVisual = null;
            }

            if (fpsController != null)
            {
                fpsController.RestoreHandAfterQuestBook();
                fpsController.SetGameplayEnabled(true);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.BookPageFlipClip,
                Camera.main != null ? Camera.main.transform.position : transform.position, 0.65f);
        }

        private void SetBookClosedImmediate()
        {
            IsOpen = false;
            _openLerp = 0f;
            ApplyCoverAngles(0f);
            if (bookModelInstance != null) bookModelInstance.SetActive(false);
        }

        private bool DiegeticMainMenuExistsAndActive()
        {
            DiegeticMainMenu mm = FindAnyObjectByType<DiegeticMainMenu>();
            return mm != null && mm.IsMenuActive;
        }

        public bool HasAnyReadyQuest() => _hasAnyReadyCached;

        public void RecomputeHasAnyReadyCache()
        {
            _hasAnyReadyCached = false;
            if (_chapters == null) return;
            for (int c = 0; c < _chapters.Count; c++)
            {
                var list = _chapters[c].quests;
                for (int i = 0; i < list.Count; i++)
                {
                    if (GetQuestState(list[i]) == QuestNodeState.ReadyToClaim)
                    {
                        _hasAnyReadyCached = true;
                        return;
                    }
                }
            }
        }

        public QuestNodeState GetQuestState(QuestDefinition q)
        {
            if (q == null) return QuestNodeState.Locked;
            if (_completedIds.Contains(q.id)) return QuestNodeState.Completed;

            if (q.prerequisites != null)
            {
                for (int i = 0; i < q.prerequisites.Length; i++)
                {
                    if (!_completedIds.Contains(q.prerequisites[i]))
                        return QuestNodeState.Locked;
                }
            }

            int prog = QuestBookData.EvaluateProgress(q);
            return prog >= q.targetCount ? QuestNodeState.ReadyToClaim : QuestNodeState.Available;
        }

        public void SelectChapter(int chapterIndex)
        {
            CurrentChapterIndex = (chapterIndex + _chapters.Count) % _chapters.Count;
            var ch = _chapters[CurrentChapterIndex];
            SelectedQuest = ch.quests.Count > 0 ? ch.quests[0] : null;
            RefreshChapterPage();
            RefreshDetailPage();
        }

        public void SelectQuest(QuestDefinition q)
        {
            SelectedQuest = q;
            RefreshDetailPage();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                Camera.main != null ? Camera.main.transform.position : transform.position, 0.45f);
        }

        public bool TryClaimSelectedQuest()
        {
            if (SelectedQuest == null) return false;
            QuestNodeState st = GetQuestState(SelectedQuest);
            int realProg = QuestBookData.EvaluateProgress(SelectedQuest);
            // Interdiction stricte de toute validation manuelle sans accomplissement reel !
            if (st != QuestNodeState.ReadyToClaim || realProg < SelectedQuest.targetCount)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip,
                    Camera.main != null ? Camera.main.transform.position : transform.position, 0.40f);
                return false;
            }

            _completedIds.Add(SelectedQuest.id);

            // 1. Recompense fixe (argent + materiau eventuel)
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career != null)
            {
                if (SelectedQuest.fixedCashReward > 0)
                    career.AddCash(SelectedQuest.fixedCashReward);
                if (!string.IsNullOrEmpty(SelectedQuest.fixedBonusMaterialKey))
                    career.AddAdvancedMaterial(SelectedQuest.fixedBonusMaterialKey, 1);
            }

            // 2. Tirage recompense aleatoire (lot surprise)
            int rollIdx = Random.Range(0, MysteryPool.Length);
            _pendingMysteryFinalText = MysteryPool[rollIdx];
            LastMysteryRewardText = _pendingMysteryFinalText;
            ApplyMysteryReward(rollIdx, career);

            // 3. Melodie de felicitation joyeuse + effet visuel dore + animation tirage
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.QuestCelebrationMelodyClip,
                Camera.main != null ? Camera.main.transform.position : transform.position, 0.95f);

            _goldFlashTimer = 1.0f;
            _isRollingMystery = true;
            _mysteryRollTimer = 0.85f;

            RecomputeHasAnyReadyCache();
            SaveGameManager.Instance?.SaveGame();
            RefreshChapterPage();
            RefreshDetailPage();
            return true;
        }

        private static void ApplyMysteryReward(int idx, CareerProgressionManager c)
        {
            if (c == null) return;
            switch (idx)
            {
                case 0: c.AddCash(35); break;
                case 1: c.AddCash(75); break;
                case 2: c.AddAdvancedMaterial("plywood", 1); break;
                case 3: c.AddAdvancedMaterial("glass", 1); break;
                case 4: c.AddAdvancedMaterial("hinges", 1); break;
                case 5: c.AddAdvancedMaterial("fabric", 1); break;
                case 6: c.RestoreEnergy(35f); break;
                case 7: c.AddCash(120); break;
            }
        }

        private void Update()
        {
            // Raccourcis PC : Tab ouvre/ferme depuis la ceinture, A (AZERTY) ou Echap ferme immediatement
            if (!DiegeticMainMenuExistsAndActive())
            {
                Keyboard kb = Keyboard.current;
                bool tabPressed = kb != null && kb.tabKey.wasPressedThisFrame;
                bool closeKey = IsOpen && (FPSInteractionController.IsCloseOrDropKeyPressed()
                    || (kb != null && kb.escapeKey.wasPressedThisFrame)
                    || (Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame));
                bool gpToggle = Gamepad.current != null && Gamepad.current.selectButton.wasPressedThisFrame;

                if (closeKey)
                {
                    CloseBook();
                }
                else if (tabPressed || gpToggle)
                {
                    ToggleOpen();
                }
                else if (IsOpen && kb != null)
                {
                    if (kb.leftArrowKey.wasPressedThisFrame) SelectChapter(CurrentChapterIndex - 1);
                    else if (kb.rightArrowKey.wasPressedThisFrame) SelectChapter(CurrentChapterIndex + 1);
                    else if (kb.eKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame) TryClaimSelectedQuest();
                }
            }

            // Animation fluide d'ouverture/fermeture des couvertures (150 deg) et zoom iPhone 16e
            float targetLerp = IsOpen ? 1f : 0f;
            if (Mathf.Abs(_openLerp - targetLerp) > 0.001f)
            {
                _openLerp = Mathf.MoveTowards(_openLerp, targetLerp, Time.unscaledDeltaTime * openAnimSpeed);
                ApplyCoverAngles(_openLerp);
                if (!IsOpen && _openLerp <= 0.01f && bookModelInstance != null)
                    bookModelInstance.SetActive(false);
            }

            if (!IsOpen) return;

            UpdateBookTransformForOrientation();
            UpdateReadyNodePulseAndEffects();
            ProcessBookPointerInput();
        }

        private void UpdateBookTransformForOrientation()
        {
            if (bookModelInstance == null) return;
            bool isPortrait = orientationManager != null ? orientationManager.IsPortrait : Screen.height > Screen.width;

            // Zoom adapte a l'ecran 6,1" de l'iPhone 16e en Portrait comme en Paysage
            Vector3 openPos = isPortrait
                ? new Vector3(0f, -0.01f, 0.42f)
                : new Vector3(0f, -0.01f, 0.34f);
            Vector3 closedPos = new Vector3(0.16f, -0.26f, 0.30f);

            bookModelInstance.transform.localPosition = Vector3.Lerp(closedPos, openPos, _openLerp);
            bookModelInstance.transform.localRotation = Quaternion.Euler(Mathf.Lerp(28f, 4f, _openLerp), 0f, 0f);
        }

        private void ApplyCoverAngles(float t)
        {
            float smooth = t * t * (3f - 2f * t);
            float angle = Mathf.Lerp(closedCoverAngle, openCoverAngle, smooth);
            if (_leftCover != null) _leftCover.localRotation = Quaternion.Euler(0f, angle, 0f);
            if (_rightCover != null) _rightCover.localRotation = Quaternion.Euler(0f, -angle, 0f);
        }

        private void UpdateReadyNodePulseAndEffects()
        {
            // Clignotement vert doux uniquement sur les etats mis en cache (ZERO evaluation/Find par frame !)
            float pulse = 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 6.5f);
            for (int i = 0; i < _cachedNodeStates.Count && i < _nodeImages.Count; i++)
            {
                if (_cachedNodeStates[i] == QuestNodeState.ReadyToClaim)
                    _nodeImages[i].color = Color.Lerp(new Color(0.16f, 0.66f, 0.28f), new Color(0.32f, 0.96f, 0.44f), pulse);
            }

            // Flash dore sur la page droite lors de la validation
            if (_goldFlashOverlay != null && _goldFlashTimer > 0f)
            {
                _goldFlashTimer = Mathf.Max(0f, _goldFlashTimer - Time.unscaledDeltaTime * 1.3f);
                Color c = _goldFlashOverlay.color;
                c.a = _goldFlashTimer * 0.42f;
                _goldFlashOverlay.color = c;
            }

            // Animation rapide du tirage de recompense aleatoire sur la page droite
            if (_isRollingMystery && _mysteryRewardText != null)
            {
                _mysteryRollTimer -= Time.unscaledDeltaTime;
                if (_mysteryRollTimer > 0f)
                {
                    int fake = Mathf.FloorToInt(Time.unscaledTime * 22f) % MysteryPool.Length;
                    _mysteryRewardText.text = $"TIRAGE : {MysteryPool[fake]}";
                }
                else
                {
                    _isRollingMystery = false;
                    _mysteryRewardText.text = $"GAGNE ! {_pendingMysteryFinalText}";
                }
            }
        }

        private void ProcessBookPointerInput()
        {
            Camera cam = fpsController != null && fpsController.playerCamera != null
                ? fpsController.playerCamera : Camera.main;
            if (cam == null) return;

            bool clicked = false;
            Vector2 screenPos = Vector2.zero;

            if (Touchscreen.current != null)
            {
                var touches = Touchscreen.current.touches;
                for (int t = 0; t < touches.Count; t++)
                {
                    if (touches[t].press.wasPressedThisFrame)
                    {
                        clicked = true;
                        screenPos = touches[t].position.ReadValue();
                        break;
                    }
                }
            }
            if (!clicked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                clicked = true;
                screenPos = Mouse.current.position.ReadValue();
            }

            if (!clicked) return;

            // 1. Priorite absolue au gros bouton Safe Area "FERMER LE LIVRE [X]" (iPhone 16e & PC)
            if (QuestBookSystem.Instance != null && QuestBookSystem.Instance.IsPointOnCloseButton(screenPos))
            {
                CloseBook();
                return;
            }

            if (HitWorldRect(_btnPrevChap, screenPos, cam)) { SelectChapter(CurrentChapterIndex - 1); return; }
            if (HitWorldRect(_btnNextChap, screenPos, cam)) { SelectChapter(CurrentChapterIndex + 1); return; }
            if (HitWorldRect(_btnCloseRect, screenPos, cam)) { CloseBook(); return; }
            if (HitWorldRect(_btnClaimRect, screenPos, cam)) { TryClaimSelectedQuest(); return; }

            for (int i = 0; i < _nodeRects.Count; i++)
            {
                if (HitWorldRect(_nodeRects[i], screenPos, cam))
                {
                    SelectQuest(_nodeQuests[i]);
                    return;
                }
            }

            // 2. Tap/clic sur les bords exterieurs en dehors des deux pages du livre -> ferme immediatement !
            bool insideBook = HitWorldRect(_leftPageRootRect, screenPos, cam)
                           || HitWorldRect(_rightPageRootRect, screenPos, cam);
            if (!insideBook)
            {
                CloseBook();
            }
        }

        private static bool HitWorldRect(RectTransform rt, Vector2 screenPos, Camera cam)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, cam);
        }

        private void RefreshChapterPage()
        {
            if (_graphArea == null || _chapters == null || CurrentChapterIndex >= _chapters.Count) return;

            QuestChapterDefinition ch = _chapters[CurrentChapterIndex];
            int doneInChapter = 0;
            for (int i = 0; i < ch.quests.Count; i++)
                if (_completedIds.Contains(ch.quests[i].id)) doneInChapter++;

            if (_chapterTitleText != null) _chapterTitleText.text = ch.title;
            if (_chapterProgressText != null)
                _chapterProgressText.text = $"Forme : {ch.silhouetteName}  |  {doneInChapter}/{ch.quests.Count}";

            // Nettoie anciens noeuds & fleches
            for (int i = 0; i < _nodeRects.Count; i++) if (_nodeRects[i] != null) Destroy(_nodeRects[i].gameObject);
            for (int i = 0; i < _arrowObjects.Count; i++) if (_arrowObjects[i] != null) Destroy(_arrowObjects[i]);
            _nodeRects.Clear();
            _nodeImages.Clear();
            _nodeLabels.Clear();
            _nodeQuests.Clear();
            _cachedNodeStates.Clear();
            _arrowObjects.Clear();

            float areaW = _graphArea.rect.width > 10f ? _graphArea.rect.width : 360f;
            float areaH = _graphArea.rect.height > 10f ? _graphArea.rect.height : 390f;

            var posMap = new Dictionary<string, Vector2>();
            for (int i = 0; i < ch.quests.Count; i++)
            {
                QuestDefinition q = ch.quests[i];
                posMap[q.id] = new Vector2((q.silhouettePos.x - 0.5f) * (areaW - 56f), (q.silhouettePos.y - 0.5f) * (areaH - 56f));
            }

            // 1. Fleches d'embranchements entre prerequis et quetes
            for (int i = 0; i < ch.quests.Count; i++)
            {
                QuestDefinition q = ch.quests[i];
                if (q.prerequisites == null) continue;
                Vector2 toPos = posMap[q.id];
                for (int p = 0; p < q.prerequisites.Length; p++)
                {
                    if (!posMap.TryGetValue(q.prerequisites[p], out Vector2 fromPos)) continue;
                    bool prereqDone = _completedIds.Contains(q.prerequisites[p]);
                    Color arrowCol = prereqDone ? new Color(0.20f, 0.58f, 0.25f, 0.90f) : new Color(0.42f, 0.32f, 0.20f, 0.70f);
                    _arrowObjects.Add(CreateBranchArrow(_graphArea, fromPos, toPos, arrowCol));
                }
            }

            // 2. Icones de quetes disposees selon la silhouette
            for (int i = 0; i < ch.quests.Count; i++)
            {
                QuestDefinition q = ch.quests[i];
                QuestNodeState st = GetQuestState(q);
                bool isSel = SelectedQuest != null && SelectedQuest.id == q.id;

                GameObject go = new GameObject($"Node_{q.id}");
                go.transform.SetParent(_graphArea, false);
                RectTransform rt = go.AddComponent<RectTransform>();
                rt.anchoredPosition = posMap[q.id];
                rt.sizeDelta = isSel ? new Vector2(46f, 46f) : new Vector2(38f, 38f);

                Image img = go.AddComponent<Image>();
                img.color = GetStateColor(st);
                img.raycastTarget = false;

                Text lbl = CreatePageText(go.transform, "Lbl",
                    st == QuestNodeState.Completed ? "✓" : q.shortCode,
                    Vector2.zero, rt.sizeDelta, 15, FontStyle.Bold,
                    st == QuestNodeState.Locked ? new Color(0.25f, 0.25f, 0.25f) : Color.white,
                    TextAnchor.MiddleCenter);

                _nodeRects.Add(rt);
                _nodeImages.Add(img);
                _nodeLabels.Add(lbl);
                _nodeQuests.Add(q);
                _cachedNodeStates.Add(st);
            }
        }

        private void RefreshDetailPage()
        {
            if (SelectedQuest == null) return;
            QuestNodeState st = GetQuestState(SelectedQuest);
            int prog = QuestBookData.EvaluateProgress(SelectedQuest);
            int clampedProg = Mathf.Min(prog, SelectedQuest.targetCount);

            if (_detailTitleText != null)
                _detailTitleText.text = $"[{SelectedQuest.shortCode}] {SelectedQuest.title}";
            if (_detailDescText != null)
                _detailDescText.text = SelectedQuest.description;
            if (_detailProgressText != null)
            {
                string stLabel = st == QuestNodeState.Completed ? "TERMINEE ✓"
                               : (st == QuestNodeState.ReadyToClaim ? "OBJECTIF ACCOMPLI !"
                               : (st == QuestNodeState.Available ? "EN COURS" : "VERROUILLEE"));
                _detailProgressText.text = $"Etat : {stLabel}   ({clampedProg} / {SelectedQuest.targetCount})";
            }
            if (_fixedRewardText != null)
            {
                string extra = string.IsNullOrEmpty(SelectedQuest.fixedBonusLabel) ? "" : $"  {SelectedQuest.fixedBonusLabel}";
                _fixedRewardText.text = $"RECOMPENSE FIXE :\n+{SelectedQuest.fixedCashReward} EUR{extra}";
            }
            if (_mysteryRewardText != null && !_isRollingMystery)
            {
                _mysteryRewardText.text = st == QuestNodeState.Completed && !string.IsNullOrEmpty(LastMysteryRewardText)
                    ? $"TIRAGE : {LastMysteryRewardText}"
                    : "TIRAGE ALEATOIRE :\nCaisse Surprise (Bois noble, EUR, NRJ)";
            }

            // 3 etats stricts du bouton (aucune validation manuelle autorisee tant que non accompli)
            if (_btnClaimImage != null && _btnClaimText != null)
            {
                if (st == QuestNodeState.ReadyToClaim)
                {
                    // Etat 2 : Vert lumineux cliquable
                    _btnClaimImage.color = new Color(0.14f, 0.72f, 0.28f, 1f);
                    _btnClaimText.color = Color.white;
                    _btnClaimText.fontSize = 16;
                    _btnClaimText.text = "OBJECTIF ACCOMPLI\nRECLAMER LA RECOMPENSE";
                }
                else if (st == QuestNodeState.Completed)
                {
                    // Etat 3 : Tampon dore sur la page
                    _btnClaimImage.color = new Color(0.76f, 0.56f, 0.10f, 0.96f);
                    _btnClaimText.color = new Color(1f, 0.97f, 0.84f, 1f);
                    _btnClaimText.fontSize = 21;
                    _btnClaimText.text = "TERMINEE ✓";
                }
                else if (st == QuestNodeState.Locked)
                {
                    // Prerequis non accompli : Gris verrouille non cliquable
                    _btnClaimImage.color = new Color(0.42f, 0.40f, 0.38f, 0.85f);
                    _btnClaimText.color = new Color(0.82f, 0.80f, 0.78f, 1f);
                    _btnClaimText.fontSize = 18;
                    _btnClaimText.text = "VERROUILLEE (PREREQUIS)";
                }
                else
                {
                    // Etat 1 : Gris verrouille non cliquable affichant la progression reelle (0/X)
                    _btnClaimImage.color = new Color(0.46f, 0.44f, 0.42f, 0.88f);
                    _btnClaimText.color = new Color(0.90f, 0.88f, 0.84f, 1f);
                    _btnClaimText.fontSize = 19;
                    _btnClaimText.text = $"EN COURS ({clampedProg}/{SelectedQuest.targetCount})";
                }
            }
        }

        private static Color GetStateColor(QuestNodeState st)
        {
            switch (st)
            {
                case QuestNodeState.Locked: return new Color(0.55f, 0.54f, 0.52f, 0.92f);        // Grise
                case QuestNodeState.Available: return new Color(0.86f, 0.62f, 0.12f, 0.98f);     // Doree
                case QuestNodeState.ReadyToClaim: return new Color(0.20f, 0.82f, 0.34f, 1.0f);   // Verte clignotante
                case QuestNodeState.Completed: return new Color(0.14f, 0.50f, 0.24f, 0.96f);     // Terminee cochee
                default: return Color.gray;
            }
        }

        private static GameObject CreateBranchArrow(RectTransform parent, Vector2 from, Vector2 to, Color color)
        {
            Vector2 delta = to - from;
            float dist = delta.magnitude;
            GameObject go = new GameObject("BranchArrow");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = (from + to) * 0.5f;
            rt.sizeDelta = new Vector2(Mathf.Max(4f, dist - 22f), 4f);
            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            rt.localRotation = Quaternion.Euler(0f, 0f, angle);
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return go;
        }

        private void BuildLeftPageWorldCanvas(Transform parent, Vector3 localPos)
        {
            GameObject go = new GameObject("PageGauche_WorldCanvas");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * 0.00048f; // 400 x 540 -> 0.192m x 0.259m exactement sur la page!

            _leftCanvas = go.AddComponent<Canvas>();
            _leftCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform root = go.GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(400f, 540f);
            _leftPageRootRect = root;

            // En-tete chapitre + fleches ◀ / ▶
            _chapterTitleText = CreatePageText(root, "ChapterTitle", "Ch.1", new Vector2(0f, 232f), new Vector2(280f, 36f), 20, FontStyle.Bold, new Color(0.18f, 0.10f, 0.04f), TextAnchor.MiddleCenter);
            _chapterProgressText = CreatePageText(root, "ChapterSub", "Forme", new Vector2(0f, 200f), new Vector2(360f, 28f), 15, FontStyle.Italic, new Color(0.32f, 0.20f, 0.10f), TextAnchor.MiddleCenter);

            _btnPrevChap = CreatePageButton(root, "Btn_PrevChap", "◀", new Vector2(-168f, 232f), new Vector2(46f, 40f), new Color(0.32f, 0.20f, 0.10f, 0.90f), Color.white, 20);
            _btnNextChap = CreatePageButton(root, "Btn_NextChap", "▶", new Vector2( 168f, 232f), new Vector2(46f, 40f), new Color(0.32f, 0.20f, 0.10f, 0.90f), Color.white, 20);

            GameObject graphGo = new GameObject("QuestSilhouetteGraph");
            graphGo.transform.SetParent(root, false);
            _graphArea = graphGo.AddComponent<RectTransform>();
            _graphArea.anchoredPosition = new Vector2(0f, -24f);
            _graphArea.sizeDelta = new Vector2(368f, 404f);

            // Legende couleurs en bas de page
            CreatePageText(root, "Legend", "Gris:Verrou  Or:Dispo  Vert:Valider  ✓:Fini", new Vector2(0f, -246f), new Vector2(380f, 24f), 13, FontStyle.Bold, new Color(0.28f, 0.18f, 0.09f), TextAnchor.MiddleCenter);
        }

        private void BuildRightPageWorldCanvas(Transform parent, Vector3 localPos)
        {
            GameObject go = new GameObject("PageDroite_WorldCanvas");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * 0.00048f;

            _rightCanvas = go.AddComponent<Canvas>();
            _rightCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform root = go.GetComponent<RectTransform>();
            root.sizeDelta = new Vector2(400f, 540f);
            _rightPageRootRect = root;

            // Bouton Fermer discret en haut a droite de la page
            _btnCloseRect = CreatePageButton(root, "Btn_CloseBook", "✕", new Vector2(168f, 238f), new Vector2(44f, 38f), new Color(0.55f, 0.16f, 0.12f, 0.92f), Color.white, 20);

            _detailTitleText = CreatePageText(root, "DetailTitle", "Quete", new Vector2(-20f, 212f), new Vector2(320f, 58f), 22, FontStyle.Bold, new Color(0.16f, 0.09f, 0.04f), TextAnchor.MiddleLeft);
            _detailDescText = CreatePageText(root, "DetailDesc", "Description", new Vector2(0f, 118f), new Vector2(356f, 108f), 17, FontStyle.Normal, new Color(0.22f, 0.14f, 0.07f), TextAnchor.UpperLeft);
            _detailProgressText = CreatePageText(root, "DetailProg", "Etat", new Vector2(0f, 36f), new Vector2(356f, 36f), 17, FontStyle.Bold, new Color(0.14f, 0.36f, 0.16f), TextAnchor.MiddleLeft);

            // Encadre Recompense Fixe
            CreatePageBox(root, "FixedBox", new Vector2(0f, -34f), new Vector2(356f, 76f), new Color(0.82f, 0.72f, 0.50f, 0.55f));
            _fixedRewardText = CreatePageText(root, "FixedTxt", "RECOMPENSE FIXE", new Vector2(0f, -34f), new Vector2(336f, 66f), 16, FontStyle.Bold, new Color(0.16f, 0.10f, 0.04f), TextAnchor.MiddleLeft);

            // Encadre Recompense Aleatoire (Tirage Surprise)
            CreatePageBox(root, "MysteryBox", new Vector2(0f, -124f), new Vector2(356f, 76f), new Color(0.92f, 0.76f, 0.30f, 0.45f));
            _mysteryRewardText = CreatePageText(root, "MysteryTxt", "TIRAGE SURPRISE", new Vector2(0f, -124f), new Vector2(336f, 66f), 16, FontStyle.Bold, new Color(0.32f, 0.16f, 0.03f), TextAnchor.MiddleLeft);

            // Bouton VALIDER / RECLAMER
            _btnClaimRect = CreatePageButton(root, "Btn_ClaimQuest", "VALIDER / RECLAMER", new Vector2(0f, -214f), new Vector2(320f, 64f), new Color(0.18f, 0.68f, 0.30f, 1f), Color.white, 21);
            _btnClaimImage = _btnClaimRect.GetComponent<Image>();
            _btnClaimText = _btnClaimRect.GetComponentInChildren<Text>();

            // Voile dore de celebration lors de la validation
            GameObject flashGo = new GameObject("GoldCelebrationFlash");
            flashGo.transform.SetParent(root, false);
            RectTransform frt = flashGo.AddComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            _goldFlashOverlay = flashGo.AddComponent<Image>();
            _goldFlashOverlay.color = new Color(1f, 0.86f, 0.25f, 0f);
            _goldFlashOverlay.raycastTarget = false;
        }

        private static void CreatePageBox(Transform parent, string name, Vector2 pos, Vector2 size, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
        }

        private static RectTransform CreatePageButton(Transform parent, string name, string text, Vector2 pos, Vector2 size, Color bg, Color fg, int fontSize)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = bg;
            img.raycastTarget = false;
            CreatePageText(go.transform, "Lbl", text, Vector2.zero, size - new Vector2(8f, 4f), fontSize, FontStyle.Bold, fg, TextAnchor.MiddleCenter);
            return rt;
        }

        private static Text CreatePageText(Transform parent, string name, string content, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col, TextAnchor align)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text t = go.AddComponent<Text>();
            t.text = content;
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = col;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            return t;
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            foreach (Transform c in parent)
            {
                if (c.name == name) return c;
                Transform f = FindDeepChild(c, name);
                if (f != null) return f;
            }
            return null;
        }
    }
}
