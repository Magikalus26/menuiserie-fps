using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Zoom camera fluide dedie sur la zone de travail (etabli / machine) facon Made by Hand :
    /// - Reutilise la MEME playerCamera en transition douce (0.35 s) — ZERO camera supplementaire -> 60 FPS iPhone 16e!
    /// - Affiche un gros bouton tactile rouge/dore "QUITTER LA MACHINE [A]" dans la Safe Area superieure droite.
    /// - Coupe fluide guidee le long des pointilles rouges (glisser au doigt sur iPhone 16e ou souris/fleches sur PC) :
    ///   copeaux + son de sciage + indicateur vert de precision en direct + decoupe 3D reelle (TrueMeshSlicer3D)
    ///   generant la piece conforme (isCraftedPiece = true) ET une vraie chute physique (isWoodScrap = true)!
    /// </summary>
    public class WorkstationCameraFocus : MonoBehaviour
    {
        public static WorkstationCameraFocus Instance { get; private set; }

        [Header("Parametres Transition & Coupe")]
        public float transitionDuration = 0.35f;

        public bool IsFocused { get; private set; }
        public bool IsTransitioning { get; private set; }
        public WoodCraftPiece FocusedWood { get; private set; }
        public float CutProgress { get; private set; }
        public bool IsOnTrack { get; private set; } = true;
        public WoodCraftPiece LastProducedScrap { get; private set; }
        public WoodCraftPiece LastCraftedOutput { get; private set; }

        private FPSInteractionController _fps;
        private Camera _cam;
        private Transform _savedCamParent;
        private Vector3 _savedCamLocalPos;
        private Quaternion _savedCamLocalRot;
        private Vector3 _camStartWorldPos;
        private Quaternion _camStartWorldRot;
        private Vector3 _camTargetWorldPos;
        private Quaternion _camTargetWorldRot;
        private float _transitionTimer;
        private bool _enteringFocus;
        private string _stationTitle = "FAÇONNAGE PRÉCIS";

        // Curseur lumineux vert de la lame/outil glissant sur le trait rouge + VFX copeaux
        private GameObject _cutterCursorGo;
        private Renderer _cutterCursorRend;
        private ParticleSystem _cutChipsVfx;
        private float _sawSoundCooldown;

        // UI overlay legere (Safe Area iPhone 16e + bouton QUITTER LA MACHINE [A] + barre de precision)
        private GameObject _focusCanvasGo;
        private GameObject _fallbackExitBtnGo;
        private RectTransform _safeAreaRt;
        private Image _progressFillImg;
        private Image _precisionBadgeImg;
        private Text _precisionBadgeTxt;
        private Text _titleBannerTxt;
        private Font _font;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildCutterCursorAndVfx();
            BuildFocusSafeAreaUI();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Glisse en douceur (0.35 s) vers une vue rapprochee au-dessus de la planche et du trace rouge!
        /// </summary>
        public bool EnterFocus(WoodCraftPiece wood, string stationTitle = "ETABLI — COUPE GUIDEE")
        {
            if (wood == null || wood.IsSnapped) return false;
            if (IsFocused) return true;

            if (_fps == null) _fps = FindAnyObjectByType<FPSInteractionController>();
            if (_fps == null || _fps.playerCamera == null) return false;
            _cam = _fps.playerCamera;

            // Assure que le trace rouge est bien imprime sur cette planche!
            BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
            if (tracer != null)
                tracer.TransferTraceOntoWood(wood);

            FocusedWood = wood;
            _stationTitle = stationTitle;
            CutProgress = 0f;
            IsOnTrack = true;
            IsFocused = true;
            IsTransitioning = true;
            _enteringFocus = true;
            _transitionTimer = 0f;

            // Sauvegarde l'ancre exacte de la camera FPS pour un retour parfaitement fluide
            _savedCamParent = _cam.transform.parent;
            _savedCamLocalPos = _cam.transform.localPosition;
            _savedCamLocalRot = _cam.transform.localRotation;
            _camStartWorldPos = _cam.transform.position;
            _camStartWorldRot = _cam.transform.rotation;

            // Calcule la vue rapprochee ergonomique juste au-dessus du trace rouge
            Vector3 focusCenter = tracer != null && tracer.HasActiveTrace ? tracer.TracePlanePoint : wood.transform.position;
            Vector3 viewBack = _fps.transform.forward;
            viewBack.y = 0f;
            if (viewBack.sqrMagnitude < 0.01f) viewBack = Vector3.forward;
            viewBack.Normalize();

            _camTargetWorldPos = focusCenter - viewBack * 0.42f + Vector3.up * 0.62f;
            _camTargetWorldRot = Quaternion.LookRotation((focusCenter - _camTargetWorldPos).normalized, Vector3.up);

            _cam.transform.SetParent(null, true);
            _fps.SetGameplayEnabled(false);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (_cutterCursorGo != null)
            {
                _cutterCursorGo.SetActive(true);
                UpdateCutterCursorWorldPose();
            }
            if (_focusCanvasGo != null)
            {
                _focusCanvasGo.SetActive(true);
                if (_fallbackExitBtnGo != null)
                    _fallbackExitBtnGo.SetActive(MobileWoodworkingHUD.Instance == null);
                ApplySafeArea();
                RefreshFocusHud();
            }

            PlayerInteractionStateMachine.Instance?.TransitionTo(PlayerInteractionState.WorkstationZoom);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, focusCenter, 0.55f);
            return true;
        }

        /// <summary>
        /// Quitte proprement le mode zoom machine (bouton tactile "QUITTER LA MACHINE [A]" ou touche A / Echap).
        /// </summary>
        public void ExitFocus(bool immediate = false)
        {
            if (!IsFocused && !IsTransitioning) return;

            IsFocused = false;
            if (_cutterCursorGo != null) _cutterCursorGo.SetActive(false);
            if (_focusCanvasGo != null) _focusCanvasGo.SetActive(false);
            if (_cutChipsVfx != null) _cutChipsVfx.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            if (immediate || _cam == null || _savedCamParent == null)
            {
                FinishExitTransition();
                return;
            }

            IsTransitioning = true;
            _enteringFocus = false;
            _transitionTimer = 0f;
            _camStartWorldPos = _cam.transform.position;
            _camStartWorldRot = _cam.transform.rotation;
            _camTargetWorldPos = _savedCamParent.TransformPoint(_savedCamLocalPos);
            _camTargetWorldRot = _savedCamParent.rotation * _savedCamLocalRot;
        }

        /// <summary>
        /// Fait avancer la coupe le long du trait rouge (utilise par souris, doigt iPhone 16e, fleches ou tests).
        /// </summary>
        public void AdvanceGuidedCut(float deltaProgress, bool alignedOnRedTrace = true)
        {
            if (!IsFocused || FocusedWood == null) return;
            if (deltaProgress <= 0f) return;

            IsOnTrack = alignedOnRedTrace;
            float speedFactor = alignedOnRedTrace ? 1.0f : 0.35f;
            CutProgress = Mathf.Clamp01(CutProgress + deltaProgress * speedFactor);

            BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
            tracer?.SetCutProgress(CutProgress, IsOnTrack);

            // Suppression progressive en direct des micro-voxels le long du trait rouge!
            VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(FocusedWood.gameObject);
            if (vwb != null && tracer != null && tracer.HasActiveTrace)
            {
                vwb.CarveSawSegmentProgressive(tracer.TraceStartWorld, tracer.TraceEndWorld, tracer.TracePlaneNormal, CutProgress);
            }

            UpdateCutterCursorWorldPose();
            RefreshFocusHud();

            // Copeaux & bruit de sciage progressif en direct!
            if (_cutChipsVfx != null && _cutterCursorGo != null)
            {
                _cutChipsVfx.transform.position = _cutterCursorGo.transform.position;
                _cutChipsVfx.Emit(4);
            }
            _sawSoundCooldown -= Time.deltaTime;
            if (_sawSoundCooldown <= 0f)
            {
                _sawSoundCooldown = 0.22f;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, FocusedWood.transform.position, 0.38f);
            }

            if (CutProgress >= 0.999f || (CutProgress >= 0.90f && vwb != null && vwb.MeetsBlueprintTolerance90()))
                CompleteGuidedCut();
        }

        private void CompleteGuidedCut()
        {
            WoodCraftPiece target = FocusedWood;
            BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;

            if (target != null)
            {
                Vector3 cutPt = tracer != null && tracer.HasActiveTrace ? tracer.TracePlanePoint : target.transform.position;
                Vector3 cutNrm = tracer != null && tracer.HasActiveTrace ? tracer.TracePlaneNormal : target.transform.right;

                VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(target.gameObject);
                bool boardDone = true;
                GameObject offcutGo = null;

                if (vwb != null)
                {
                    boardDone = VoxelToolProcessor.ApplyToolOperation(vwb, WorkshopToolType.ScieAMain, cutPt, cutNrm, out offcutGo);
                    if (vwb.LastExtractedReadyPiece != null)
                        LastCraftedOutput = vwb.LastExtractedReadyPiece;
                    if (vwb.LastSpawnedScrapPiece != null)
                        LastProducedScrap = vwb.LastSpawnedScrapPiece;
                }
                else
                {
                    offcutGo = SliceWoodAlongPlane(target.gameObject, cutPt, cutNrm, 0.42f, keepLargerOnSource: true);
                }

                if (boardDone)
                {
                    target.isWoodScrap = false;
                    if (!target.isCraftedPiece) target.MarkAsCraftedForCurrentStep();
                    if (LastCraftedOutput == null) LastCraftedOutput = target;
                }
                else if (vwb != null && vwb.LastExtractedReadyPiece != null)
                {
                    ManualWorkbenchSlot.Instance?.NotifyPieceExtracted(vwb.LastExtractedReadyPiece, vwb.RemainingPlannedPieceCount);
                }

                // Morceau en trop = vraie CHUTE DE BOIS physique reutilisable ou recyclable dans le bac a chutes!
                if (offcutGo != null && LastProducedScrap == null)
                {
                    WoodCraftPiece scrapWcp = offcutGo.GetComponent<WoodCraftPiece>();
                    if (scrapWcp != null && !scrapWcp.isCraftedPiece)
                    {
                        VoxelWoodBlock subVwb = offcutGo.GetComponent<VoxelWoodBlock>();
                        if (subVwb == null || !subVwb.HasTargetExcessMask)
                        {
                            scrapWcp.isWoodScrap = true;
                            scrapWcp.isCraftedPiece = false;
                            scrapWcp.piecePartId = "";
                            scrapWcp.gameObject.name = $"Chute_Bois_{WoodData.GetDisplayName(scrapWcp.Data != null ? scrapWcp.Data.species : WoodSpecies.Pin)}";
                            LastProducedScrap = scrapWcp;
                        }
                    }
                }

                QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, cutPt, 0.78f);
            }

            if (tracer != null) tracer.HideTrace();
            FocusedWood = null;
            ExitFocus(immediate: false);
        }

        private void Update()
        {
            if (IsTransitioning && _cam != null)
            {
                _transitionTimer += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(_transitionTimer / Mathf.Max(0.05f, transitionDuration));
                float s = u * u * (3f - 2f * u); // SmoothStep

                if (!_enteringFocus && _savedCamParent != null)
                {
                    _camTargetWorldPos = _savedCamParent.TransformPoint(_savedCamLocalPos);
                    _camTargetWorldRot = _savedCamParent.rotation * _savedCamLocalRot;
                }

                _cam.transform.SetPositionAndRotation(
                    Vector3.Lerp(_camStartWorldPos, _camTargetWorldPos, s),
                    Quaternion.Slerp(_camStartWorldRot, _camTargetWorldRot, s));

                if (u >= 1f)
                {
                    IsTransitioning = false;
                    if (!_enteringFocus) FinishExitTransition();
                }
            }

            if (!IsFocused) return;
            if (FocusedWood == null) { ExitFocus(); return; }

            // Sortie clavier PC : A (AZERTY qKey ou QWERTY aKey) ou Echap -> retour immediat en FreeFPS
            Keyboard kb = Keyboard.current;
            if (kb != null && (kb.aKey.wasPressedThisFrame || kb.qKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
            {
                ExitFocus();
                return;
            }

            // 1. PC : maintenir E ou Clic gauche + deplacer la souris ou les fleches pour guider la coupe le long du trait rouge
            float cutDelta = 0f;
            Mouse mouse = Mouse.current;
            bool pcHold = (kb != null && kb.eKey.isPressed) || (mouse != null && mouse.leftButton.isPressed);
            if (pcHold)
            {
                float moveBoost = 0f;
                if (mouse != null) moveBoost += mouse.delta.ReadValue().magnitude * 0.0055f;
                if (kb != null && (kb.upArrowKey.isPressed || kb.downArrowKey.isPressed || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed))
                    moveBoost += Time.unscaledDeltaTime * 0.72f;
                cutDelta += Mathf.Max(moveBoost, Time.unscaledDeltaTime * 0.42f);
            }
            else if (kb != null && (kb.upArrowKey.isPressed || kb.rightArrowKey.isPressed))
            {
                // Confort clavier pur : fleche haut/droite avance doucement meme sans souris
                cutDelta += Time.unscaledDeltaTime * 0.55f;
            }

            // 2. Mobile iPhone 16e : glisser directement le doigt sur le trace rouge OU maintenir le bouton COUPER / ACTIONNER!
            if (MobileWoodworkingHUD.Instance != null && MobileWoodworkingHUD.Instance.IsCutButtonHeld)
                cutDelta += Time.unscaledDeltaTime * 0.68f;

            Touchscreen ts = Touchscreen.current;
            if (ts != null && ts.primaryTouch.press.isPressed)
            {
                Vector2 touchPos = ts.primaryTouch.position.ReadValue();
                // Ignore un tap dans le coin haut-droit reserve au bouton rouge QUITTER [A]
                bool inExitCorner = touchPos.x > Screen.width - 230f && touchPos.y > Screen.height - 110f;
                if (!inExitCorner)
                {
                    Vector2 td = ts.primaryTouch.delta.ReadValue();
                    float touchDrag = td.magnitude * 0.0045f;
                    cutDelta += Mathf.Max(touchDrag, Time.unscaledDeltaTime * 0.30f);
                }
            }

            if (cutDelta > 0f)
                AdvanceGuidedCut(cutDelta, alignedOnRedTrace: true);
        }

        private void FinishExitTransition()
        {
            if (_cam != null && _savedCamParent != null)
            {
                _cam.transform.SetParent(_savedCamParent, false);
                _cam.transform.localPosition = _savedCamLocalPos;
                _cam.transform.localRotation = _savedCamLocalRot;
            }
            if (_fps != null)
            {
                _fps.SetGameplayEnabled(true);
                bool isMobile = Application.isMobilePlatform;
                Cursor.lockState = isMobile ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = isMobile;
            }
            FocusedWood = null;
            PlayerInteractionStateMachine.Instance?.SynchronizeState();
        }

        private void UpdateCutterCursorWorldPose()
        {
            if (_cutterCursorGo == null) return;
            BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
            if (tracer != null && tracer.HasActiveTrace)
            {
                Vector3 pos = Vector3.Lerp(tracer.TraceStartWorld, tracer.TraceEndWorld, CutProgress) + Vector3.up * 0.018f;
                _cutterCursorGo.transform.position = pos;
                Vector3 dir = (tracer.TraceEndWorld - tracer.TraceStartWorld).normalized;
                if (dir.sqrMagnitude > 0.001f)
                    _cutterCursorGo.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
            }
            else if (FocusedWood != null)
            {
                _cutterCursorGo.transform.position = FocusedWood.transform.position + Vector3.up * 0.05f;
            }
        }

        private void BuildCutterCursorAndVfx()
        {
            _cutterCursorGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cutterCursorGo.name = "GuidedCut_BladeCursor";
            Destroy(_cutterCursorGo.GetComponent<Collider>());
            _cutterCursorGo.transform.SetParent(transform, false);
            _cutterCursorGo.transform.localScale = new Vector3(0.012f, 0.065f, 0.055f);
            _cutterCursorRend = _cutterCursorGo.GetComponent<Renderer>();
            _cutterCursorRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _cutterCursorRend.receiveShadows = false;

            Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh != null)
            {
                Material m = new Material(sh) { name = "Mat_CutterCursor_Green", enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.18f, 1.00f, 0.44f, 0.95f));
                _cutterCursorRend.sharedMaterial = m;
            }
            _cutterCursorGo.SetActive(false);

            GameObject vfxGo = new GameObject("GuidedCut_ChipsVFX");
            vfxGo.transform.SetParent(transform, false);
            _cutChipsVfx = vfxGo.AddComponent<ParticleSystem>();
            _cutChipsVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _cutChipsVfx.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.4f;
            main.startLifetime = 0.45f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.009f, 0.022f);
            main.startColor = new Color(0.88f, 0.72f, 0.46f, 1f);
            main.gravityModifier = 1.4f;
            main.maxParticles = 32;
            var em = _cutChipsVfx.emission;
            em.enabled = false;
            var shMod = _cutChipsVfx.shape;
            shMod.shapeType = ParticleSystemShapeType.Cone;
            shMod.angle = 32f;
            shMod.radius = 0.015f;
            var pr = vfxGo.GetComponent<ParticleSystemRenderer>();
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (lit != null)
            {
                Material pm = new Material(lit) { enableInstancing = true };
                pm.SetColor("_BaseColor", new Color(0.86f, 0.70f, 0.45f));
                pr.sharedMaterial = pm;
            }
        }

        private void BuildFocusSafeAreaUI()
        {
            _focusCanvasGo = new GameObject("WorkstationFocus_SafeAreaCanvas");
            _focusCanvasGo.transform.SetParent(transform, false);
            Canvas c = _focusCanvasGo.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 140;
            CanvasScaler cs = _focusCanvasGo.AddComponent<CanvasScaler>();
            cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            cs.referenceResolution = new Vector2(1280f, 720f);
            cs.matchWidthOrHeight = 0.5f;
            _focusCanvasGo.AddComponent<GraphicRaycaster>();

            GameObject safeGo = new GameObject("SafeArea");
            safeGo.transform.SetParent(_focusCanvasGo.transform, false);
            _safeAreaRt = safeGo.AddComponent<RectTransform>();
            _safeAreaRt.anchorMin = Vector2.zero;
            _safeAreaRt.anchorMax = Vector2.one;
            _safeAreaRt.offsetMin = Vector2.zero;
            _safeAreaRt.offsetMax = Vector2.zero;

            // Bouton secours (masque automatiquement quand MobileWoodworkingHUD affiche son ExitZoomBtn unifie!)
            _fallbackExitBtnGo = new GameObject("Btn_Quitter_Machine");
            _fallbackExitBtnGo.transform.SetParent(safeGo.transform, false);
            RectTransform eRt = _fallbackExitBtnGo.AddComponent<RectTransform>();
            eRt.anchorMin = new Vector2(1f, 1f);
            eRt.anchorMax = new Vector2(1f, 1f);
            eRt.pivot = new Vector2(1f, 1f);
            eRt.anchoredPosition = new Vector2(-18f, -18f);
            eRt.sizeDelta = new Vector2(196f, 68f);

            Image exitBg = _fallbackExitBtnGo.AddComponent<Image>();
            exitBg.color = new Color(0.80f, 0.14f, 0.12f, 0.96f);
            Outline exitOut = _fallbackExitBtnGo.AddComponent<Outline>();
            exitOut.effectColor = new Color(0.98f, 0.80f, 0.24f, 1f);
            exitOut.effectDistance = new Vector2(3f, -3f);

            Button exitBtn = _fallbackExitBtnGo.AddComponent<Button>();
            exitBtn.onClick.AddListener(() => ExitFocus());
            AddUiText(_fallbackExitBtnGo.transform, "Lbl", Vector2.zero, new Vector2(186f, 60f), 20, FontStyle.Bold, Color.white).text = "QUITTER [A]";

            // Barre de precision & progression de coupe en haut au centre (raycastTarget = false -> zero blocage tactile!)
            GameObject topBar = new GameObject("PrecisionTopBar");
            topBar.transform.SetParent(safeGo.transform, false);
            RectTransform tRt = topBar.AddComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0.5f, 1f);
            tRt.anchorMax = new Vector2(0.5f, 1f);
            tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(-80f, -18f);
            tRt.sizeDelta = new Vector2(540f, 82f);
            _precisionBadgeImg = topBar.AddComponent<Image>();
            _precisionBadgeImg.color = new Color(0.06f, 0.14f, 0.22f, 0.90f);
            _precisionBadgeImg.raycastTarget = false;

            _titleBannerTxt = AddUiText(topBar.transform, "Title", new Vector2(0, 22), new Vector2(510, 30), 18, FontStyle.Bold, new Color(0.36f, 0.94f, 1f));
            _precisionBadgeTxt = AddUiText(topBar.transform, "Precision", new Vector2(0, -4), new Vector2(510, 26), 16, FontStyle.Bold, new Color(0.24f, 1.0f, 0.48f));

            // Jauge de progression de coupe (0..100%)
            GameObject barBg = new GameObject("ProgressBg");
            barBg.transform.SetParent(topBar.transform, false);
            RectTransform bRt = barBg.AddComponent<RectTransform>();
            bRt.anchoredPosition = new Vector2(0, -28);
            bRt.sizeDelta = new Vector2(480, 14);
            Image barBgImg = barBg.AddComponent<Image>();
            barBgImg.color = new Color(0.18f, 0.22f, 0.28f, 1f);
            barBgImg.raycastTarget = false;

            GameObject barFill = new GameObject("ProgressFill");
            barFill.transform.SetParent(barBg.transform, false);
            RectTransform fRt = barFill.AddComponent<RectTransform>();
            fRt.anchorMin = new Vector2(0f, 0f);
            fRt.anchorMax = new Vector2(1f, 1f);
            fRt.offsetMin = Vector2.zero;
            fRt.offsetMax = Vector2.zero;
            _progressFillImg = barFill.AddComponent<Image>();
            _progressFillImg.color = new Color(0.18f, 0.96f, 0.44f, 1f);
            _progressFillImg.raycastTarget = false;
            fRt.anchorMax = new Vector2(0f, 1f);

            _focusCanvasGo.SetActive(false);
        }

        private void ApplySafeArea()
        {
            if (_safeAreaRt == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect sa = Screen.safeArea;
            _safeAreaRt.anchorMin = new Vector2(sa.x / Screen.width, sa.y / Screen.height);
            _safeAreaRt.anchorMax = new Vector2((sa.x + sa.width) / Screen.width, (sa.y + sa.height) / Screen.height);
        }

        private void RefreshFocusHud()
        {
            if (_titleBannerTxt != null)
            {
                string pieceLbl = BlueprintWoodTracer.Instance != null ? BlueprintWoodTracer.Instance.TraceLabelText : "";
                _titleBannerTxt.text = string.IsNullOrEmpty(pieceLbl) ? _stationTitle : $"{_stationTitle} — {pieceLbl}";
            }
            if (_precisionBadgeTxt != null)
            {
                int pct = Mathf.RoundToInt(CutProgress * 100f);
                _precisionBadgeTxt.color = IsOnTrack ? new Color(0.24f, 1.0f, 0.48f) : new Color(1.0f, 0.42f, 0.22f);
                _precisionBadgeTxt.text = IsOnTrack
                    ? $"PRECISION OK ({pct}%) — Glissez le long du trait rouge"
                    : $"RECENTREZ SUR LES POINTILLES ROUGES ({pct}%)";
            }
            if (_progressFillImg != null)
            {
                RectTransform fRt = _progressFillImg.rectTransform;
                fRt.anchorMax = new Vector2(Mathf.Clamp01(CutProgress), 1f);
            }
        }

        private Text AddUiText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text t = go.AddComponent<Text>();
            t.font = _font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = col;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        // =========================================================================
        // DECOUPE MICRO-VOXELS HAUTE RESOLUTION (DELEGATION DIRECTE A VoxelWoodBlock)
        // =========================================================================
        public static GameObject SliceWoodAlongPlane(
            GameObject sourceGo, Vector3 worldPlanePoint, Vector3 worldPlaneNormal,
            float separationImpulse = 0.42f, bool keepLargerOnSource = true)
        {
            if (sourceGo == null) return null;
            GameObject splitPiece = VoxelWoodBlock.SliceWorldPlane(sourceGo, worldPlanePoint, worldPlaneNormal, separationImpulse);
            if (splitPiece != null)
            {
                WoodData srcWd = sourceGo.GetComponent<WoodData>();
                if (srcWd != null) srcWd.AdvanceState(WoodState.Usine);
                WoodData dstWd = splitPiece.GetComponent<WoodData>();
                if (dstWd != null) dstWd.AdvanceState(WoodState.Usine);
            }
            return splitPiece;
        }
    }
}
