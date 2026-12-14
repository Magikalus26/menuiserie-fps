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

            BlueprintWoodTracer.Instance?.SetCutProgress(CutProgress, IsOnTrack);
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

            if (CutProgress >= 0.999f)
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

                GameObject offcutGo = SliceWoodAlongPlane(target.gameObject, cutPt, cutNrm, 0.42f, keepLargerOnSource: true);

                // Piece principale = piece conforme pour l'etape du plan (isCraftedPiece = true, piecePartId exact!)
                target.isWoodScrap = false;
                target.MarkAsCraftedForCurrentStep();
                LastCraftedOutput = target;

                // Morceau en trop = vraie CHUTE DE BOIS physique reutilisable ou recyclable dans le bac a chutes!
                if (offcutGo != null)
                {
                    WoodCraftPiece scrapWcp = offcutGo.GetComponent<WoodCraftPiece>();
                    if (scrapWcp != null)
                    {
                        scrapWcp.isWoodScrap = true;
                        scrapWcp.isCraftedPiece = false;
                        scrapWcp.piecePartId = "";
                        scrapWcp.gameObject.name = $"Chute_Bois_{WoodData.GetDisplayName(scrapWcp.Data != null ? scrapWcp.Data.species : WoodSpecies.Pin)}";
                        LastProducedScrap = scrapWcp;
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
        // DECOUPE GEOMETRIQUE 3D AUTONOME (MULTI-AXES, ZERO APLATISSEMENT, ZERO GC)
        // =========================================================================
        private const float SlicePlaneEps = 0.00015f;
        private const float MinSliceThickness = 0.014f;

        private struct SliceTriVertex
        {
            public Vector3 Pos;
            public Vector3 Nrm;
            public Vector2 Uv;
        }

        private static readonly List<Vector3> s_posA = new List<Vector3>(512);
        private static readonly List<Vector3> s_nrmA = new List<Vector3>(512);
        private static readonly List<Vector2> s_uvA  = new List<Vector2>(512);
        private static readonly List<int>     s_triA0 = new List<int>(768);
        private static readonly List<int>     s_triA1 = new List<int>(256);

        private static readonly List<Vector3> s_posB = new List<Vector3>(512);
        private static readonly List<Vector3> s_nrmB = new List<Vector3>(512);
        private static readonly List<Vector2> s_uvB  = new List<Vector2>(512);
        private static readonly List<int>     s_triB0 = new List<int>(768);
        private static readonly List<int>     s_triB1 = new List<int>(256);

        private static readonly List<Vector3> s_capPts = new List<Vector3>(128);
        private static readonly List<Vector3> s_dedupCap = new List<Vector3>(64);
        private static Material s_freshCutWoodMat;

        private static Material GetFreshCutWoodMaterial()
        {
            if (s_freshCutWoodMat == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                s_freshCutWoodMat = new Material(lit)
                {
                    name = "Mat_Bois_Coupe_Fraiche",
                    enableInstancing = true
                };
                const int sz = 128;
                Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, true)
                {
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear
                };
                Color32[] pixels = new Color32[sz * sz];
                Color lightSap = new Color(0.93f, 0.82f, 0.61f);
                Color ringDark = new Color(0.72f, 0.54f, 0.34f);
                for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                {
                    float u = (x / (float)sz - 0.5f) * 2f;
                    float v = (y / (float)sz - 0.5f) * 2f;
                    float dist = Mathf.Sqrt(u * u + v * v);
                    float ring = Mathf.Pow(Mathf.Sin((dist + Mathf.Sin(u * 9f + v * 5f) * 0.045f) * 34f) * 0.5f + 0.5f, 2.2f);
                    float fiber = (Mathf.PerlinNoise(x * 0.22f, y * 0.22f) - 0.5f) * 0.08f;
                    Color c = Color.Lerp(lightSap, ringDark, ring * 0.55f);
                    c.r = Mathf.Clamp01(c.r + fiber);
                    c.g = Mathf.Clamp01(c.g + fiber);
                    c.b = Mathf.Clamp01(c.b + fiber * 0.8f);
                    pixels[y * sz + x] = c;
                }
                tex.SetPixels32(pixels);
                tex.Apply();
                s_freshCutWoodMat.SetTexture("_BaseMap", tex);
                s_freshCutWoodMat.SetColor("_BaseColor", new Color(0.96f, 0.86f, 0.68f, 1f));
                s_freshCutWoodMat.SetFloat("_Smoothness", 0.28f);
                s_freshCutWoodMat.SetFloat("_Metallic", 0.0f);
            }
            return s_freshCutWoodMat;
        }

        private static Mesh EnsureSliceableUnitMesh(GameObject go, out Material exteriorMat)
        {
            exteriorMat = null;
            if (go == null) return null;
            WoodData wd = go.GetComponent<WoodData>();
            MeshFilter rootMf = go.GetComponent<MeshFilter>();
            MeshRenderer rootMr = go.GetComponent<MeshRenderer>();

            if (rootMr != null && rootMr.sharedMaterials.Length > 0) exteriorMat = rootMr.sharedMaterials[0];
            if (exteriorMat == null)
            {
                MeshRenderer childMr = go.GetComponentInChildren<MeshRenderer>();
                if (childMr != null && childMr.sharedMaterials.Length > 0) exteriorMat = childMr.sharedMaterials[0];
            }
            if (exteriorMat == null && wd != null) exteriorMat = WoodData.GetMaterialForSpecies(wd.species);

            Vector3 ls = go.transform.localScale;
            bool isUnit = Mathf.Abs(ls.x - 1f) < 0.0005f && Mathf.Abs(ls.y - 1f) < 0.0005f && Mathf.Abs(ls.z - 1f) < 0.0005f;
            if (isUnit && rootMf != null && rootMf.sharedMesh != null && rootMf.sharedMesh.isReadable && rootMf.sharedMesh.name.EndsWith("_Sliceable"))
                return rootMf.sharedMesh;

            MeshFilter srcMf = rootMf != null && rootMf.sharedMesh != null ? rootMf : go.GetComponentInChildren<MeshFilter>();
            Mesh baked = new Mesh { name = $"{go.name}_Sliceable" };

            if (srcMf != null && srcMf.sharedMesh != null && srcMf.sharedMesh.isReadable && srcMf.sharedMesh.vertexCount >= 8)
            {
                Mesh src = srcMf.sharedMesh;
                Matrix4x4 mat = Matrix4x4.Scale(ls);
                if (srcMf.transform != go.transform)
                    mat = Matrix4x4.TRS(Vector3.zero, Quaternion.Inverse(go.transform.rotation), Vector3.one)
                        * Matrix4x4.Translate(-go.transform.position)
                        * srcMf.transform.localToWorldMatrix;

                Vector3[] sv = src.vertices;
                Vector3[] sn = src.normals;
                Vector2[] su = src.uv;
                Vector3[] bv = new Vector3[sv.Length];
                Vector3[] bn = new Vector3[sv.Length];
                Vector2[] bu = (su != null && su.Length == sv.Length) ? (Vector2[])su.Clone() : new Vector2[sv.Length];
                for (int i = 0; i < sv.Length; i++)
                {
                    bv[i] = mat.MultiplyPoint3x4(sv[i]);
                    Vector3 n = (sn != null && sn.Length == sv.Length) ? sn[i] : Vector3.up;
                    bn[i] = mat.MultiplyVector(n).normalized;
                }
                baked.vertices = bv; baked.normals = bn; baked.uv = bu;
                baked.subMeshCount = Mathf.Min(2, Mathf.Max(1, src.subMeshCount));
                for (int s = 0; s < baked.subMeshCount; s++) baked.SetTriangles(src.GetTriangles(s), s);
                baked.RecalculateBounds();
            }
            else
            {
                BoxCollider bc = go.GetComponent<BoxCollider>();
                Vector3 size = bc != null
                    ? Vector3.Scale(bc.size, new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z)))
                    : new Vector3(0.4f, 0.2f, 0.2f);
                Vector3 center = bc != null ? Vector3.Scale(bc.center, ls) : Vector3.zero;
                BuildClosedBoxMesh(baked, center, Vector3.Max(size, new Vector3(0.02f, 0.02f, 0.02f)));
            }

            MeshRenderer[] childMrs = go.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < childMrs.Length; i++)
                if (childMrs[i] != null && childMrs[i].gameObject != go)
                    childMrs[i].enabled = false;

            if (rootMf == null) rootMf = go.AddComponent<MeshFilter>();
            if (rootMr == null) rootMr = go.AddComponent<MeshRenderer>();
            go.transform.localScale = Vector3.one;
            rootMf.sharedMesh = baked;
            rootMr.enabled = true;
            Material cutMat = GetFreshCutWoodMaterial();
            rootMr.sharedMaterials = baked.subMeshCount > 1 ? new[] { exteriorMat, cutMat } : new[] { exteriorMat };

            BoxCollider rootCol = go.GetComponent<BoxCollider>();
            if (rootCol == null) rootCol = go.AddComponent<BoxCollider>();
            rootCol.center = baked.bounds.center;
            rootCol.size = Vector3.Max(baked.bounds.size, new Vector3(0.015f, 0.015f, 0.015f));
            return baked;
        }

        public static GameObject SliceWoodAlongPlane(
            GameObject sourceGo, Vector3 worldPlanePoint, Vector3 worldPlaneNormal,
            float separationImpulse = 0.42f, bool keepLargerOnSource = true)
        {
            if (sourceGo == null) return null;
            WoodData srcWd = sourceGo.GetComponent<WoodData>();
            WoodCraftPiece srcWcp = sourceGo.GetComponent<WoodCraftPiece>();
            if (srcWd != null && srcWd.species == WoodSpecies.Verre) return null;

            Mesh srcMesh = EnsureSliceableUnitMesh(sourceGo, out Material extMat);
            if (srcMesh == null || srcMesh.vertexCount < 4) return null;

            Vector3 localPt = sourceGo.transform.InverseTransformPoint(worldPlanePoint);
            Vector3 localN = sourceGo.transform.InverseTransformDirection(worldPlaneNormal).normalized;
            if (localN.sqrMagnitude < 0.001f) localN = Vector3.right;

            Vector3[] srcVerts = srcMesh.vertices;
            float minProj = float.MaxValue, maxProj = float.MinValue;
            for (int i = 0; i < srcVerts.Length; i++)
            {
                float p = Vector3.Dot(srcVerts[i] - localPt, localN);
                if (p < minProj) minProj = p;
                if (p > maxProj) maxProj = p;
            }
            if (maxProj < MinSliceThickness || minProj > -MinSliceThickness)
            {
                localPt = srcMesh.bounds.center;
                minProj = float.MaxValue; maxProj = float.MinValue;
                for (int i = 0; i < srcVerts.Length; i++)
                {
                    float p = Vector3.Dot(srcVerts[i] - localPt, localN);
                    if (p < minProj) minProj = p;
                    if (p > maxProj) maxProj = p;
                }
                if (maxProj < MinSliceThickness || minProj > -MinSliceThickness) return null;
            }

            s_posA.Clear(); s_nrmA.Clear(); s_uvA.Clear(); s_triA0.Clear(); s_triA1.Clear();
            s_posB.Clear(); s_nrmB.Clear(); s_uvB.Clear(); s_triB0.Clear(); s_triB1.Clear();
            s_capPts.Clear();

            Vector3[] srcNormals = srcMesh.normals;
            Vector2[] srcUvs = srcMesh.uv;
            bool hasNrm = srcNormals != null && srcNormals.Length == srcVerts.Length;
            bool hasUv = srcUvs != null && srcUvs.Length == srcVerts.Length;

            int subCount = srcMesh.subMeshCount;
            for (int sub = 0; sub < subCount; sub++)
            {
                int targetSub = sub == 0 ? 0 : 1;
                int[] tris = srcMesh.GetTriangles(sub);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    SliceTriVertex v0 = MakeSliceVert(srcVerts, srcNormals, srcUvs, hasNrm, hasUv, tris[t]);
                    SliceTriVertex v1 = MakeSliceVert(srcVerts, srcNormals, srcUvs, hasNrm, hasUv, tris[t + 1]);
                    SliceTriVertex v2 = MakeSliceVert(srcVerts, srcNormals, srcUvs, hasNrm, hasUv, tris[t + 2]);
                    float d0 = Vector3.Dot(v0.Pos - localPt, localN);
                    float d1 = Vector3.Dot(v1.Pos - localPt, localN);
                    float d2 = Vector3.Dot(v2.Pos - localPt, localN);
                    bool a0 = d0 >= -SlicePlaneEps, a1 = d1 >= -SlicePlaneEps, a2 = d2 >= -SlicePlaneEps;

                    if (a0 && a1 && a2) AddSliceTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, v0, v1, v2);
                    else if (!a0 && !a1 && !a2) AddSliceTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, v0, v1, v2);
                    else ClipSliceTriangle(v0, v1, v2, d0, d1, d2, a0, a1, a2, targetSub);
                }
            }

            if (s_posA.Count < 3 || s_posB.Count < 3) return null;
            BuildSliceCaps(localN);

            Mesh meshA = BuildCenteredSliceMesh($"{sourceGo.name}_A_Sliceable", s_posA, s_nrmA, s_uvA, s_triA0, s_triA1, out Vector3 offsetA, out float volA);
            Mesh meshB = BuildCenteredSliceMesh($"{sourceGo.name}_B_Sliceable", s_posB, s_nrmB, s_uvB, s_triB0, s_triB1, out Vector3 offsetB, out float volB);

            if (keepLargerOnSource && volB > volA)
            {
                Mesh tmpM = meshA; meshA = meshB; meshB = tmpM;
                Vector3 tmpO = offsetA; offsetA = offsetB; offsetB = tmpO;
                float tmpV = volA; volA = volB; volB = tmpV;
                worldPlaneNormal = -worldPlaneNormal;
            }

            float totalVol = Mathf.Max(0.00001f, volA + volB);
            Rigidbody srcRb = sourceGo.GetComponent<Rigidbody>();
            float totalMass = srcRb != null ? Mathf.Max(0.4f, srcRb.mass) : 2.0f;
            Material freshMat = GetFreshCutWoodMaterial();
            Quaternion origRot = sourceGo.transform.rotation;
            Vector3 origPos = sourceGo.transform.position;
            Vector3 worldPush = worldPlaneNormal.normalized;

            sourceGo.transform.localScale = Vector3.one;
            sourceGo.transform.position = origPos + origRot * offsetA + worldPush * 0.014f;
            MeshFilter mfA = sourceGo.GetComponent<MeshFilter>();
            MeshRenderer mrA = sourceGo.GetComponent<MeshRenderer>();
            if (mfA.sharedMesh != null && mfA.sharedMesh != srcMesh && mfA.sharedMesh.name.EndsWith("_Sliceable"))
                Destroy(mfA.sharedMesh);
            mfA.sharedMesh = meshA;
            mrA.sharedMaterials = meshA.subMeshCount > 1 ? new[] { extMat, freshMat } : new[] { extMat };

            BoxCollider colA = sourceGo.GetComponent<BoxCollider>() ?? sourceGo.AddComponent<BoxCollider>();
            colA.center = meshA.bounds.center;
            colA.size = Vector3.Max(meshA.bounds.size, new Vector3(0.015f, 0.015f, 0.015f));
            if (srcRb != null)
            {
                srcRb.mass = Mathf.Max(0.25f, totalMass * (volA / totalVol));
                if (!srcRb.isKinematic) srcRb.AddForce((worldPush + Vector3.up * 0.22f) * separationImpulse, ForceMode.Impulse);
            }
            if (srcWd != null) srcWd.AdvanceState(WoodState.Usine);

            GameObject pieceB = new GameObject($"{sourceGo.name}_Chute");
            pieceB.transform.SetPositionAndRotation(origPos + origRot * offsetB - worldPush * 0.014f, origRot);
            pieceB.transform.localScale = Vector3.one;
            pieceB.AddComponent<MeshFilter>().sharedMesh = meshB;
            pieceB.AddComponent<MeshRenderer>().sharedMaterials = meshB.subMeshCount > 1 ? new[] { extMat, freshMat } : new[] { extMat };
            BoxCollider colB = pieceB.AddComponent<BoxCollider>();
            colB.center = meshB.bounds.center;
            colB.size = Vector3.Max(meshB.bounds.size, new Vector3(0.015f, 0.015f, 0.015f));

            Rigidbody rbB = pieceB.AddComponent<Rigidbody>();
            rbB.mass = Mathf.Max(0.25f, totalMass * (volB / totalVol));
            rbB.linearDamping = 0.5f; rbB.angularDamping = 0.8f;
            rbB.collisionDetectionMode = CollisionDetectionMode.Continuous;
            rbB.AddForce((-worldPush + Vector3.up * 0.22f) * separationImpulse, ForceMode.Impulse);

            WoodCraftPiece wcpB = pieceB.AddComponent<WoodCraftPiece>();
            if (srcWcp != null)
            {
                wcpB.pieceType = InferSlicedPieceType(srcWcp.pieceType, meshB.bounds.size);
                wcpB.shapedProfileTag = "Decoupe3D";
                srcWcp.pieceType = InferSlicedPieceType(srcWcp.pieceType, meshA.bounds.size);
                srcWcp.shapedProfileTag = "Decoupe3D";
            }

            WoodData wdB = pieceB.GetComponent<WoodData>() ?? pieceB.AddComponent<WoodData>();
            if (srcWd != null) wdB.CopyMetadataFrom(srcWd);
            wdB.AdvanceState(WoodState.Usine);

            if (srcMesh != null && srcMesh != meshA && srcMesh.name.EndsWith("_Sliceable"))
                Destroy(srcMesh);

            return pieceB;
        }

        private static SliceTriVertex MakeSliceVert(Vector3[] v, Vector3[] n, Vector2[] u, bool hasN, bool hasU, int idx)
            => new SliceTriVertex { Pos = v[idx], Nrm = hasN ? n[idx] : Vector3.up, Uv = hasU ? u[idx] : Vector2.zero };

        private static SliceTriVertex LerpSliceVert(SliceTriVertex a, SliceTriVertex b, float t)
            => new SliceTriVertex { Pos = Vector3.Lerp(a.Pos, b.Pos, t), Nrm = Vector3.Lerp(a.Nrm, b.Nrm, t).normalized, Uv = Vector2.Lerp(a.Uv, b.Uv, t) };

        private static void AddSliceTri(List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<int> tris, SliceTriVertex a, SliceTriVertex b, SliceTriVertex c)
        {
            int idx = pos.Count;
            pos.Add(a.Pos); pos.Add(b.Pos); pos.Add(c.Pos);
            nrm.Add(a.Nrm); nrm.Add(b.Nrm); nrm.Add(c.Nrm);
            uv.Add(a.Uv); uv.Add(b.Uv); uv.Add(c.Uv);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        }

        private static void ClipSliceTriangle(SliceTriVertex v0, SliceTriVertex v1, SliceTriVertex v2, float d0, float d1, float d2, bool a0, bool a1, bool a2, int targetSub)
        {
            SliceTriVertex solo, p1, p2;
            float dSolo, dp1, dp2;
            bool soloIsA;
            if (a0 != a1 && a0 != a2) { solo = v0; p1 = v1; p2 = v2; dSolo = d0; dp1 = d1; dp2 = d2; soloIsA = a0; }
            else if (a1 != a0 && a1 != a2) { solo = v1; p1 = v2; p2 = v0; dSolo = d1; dp1 = d2; dp2 = d0; soloIsA = a1; }
            else { solo = v2; p1 = v0; p2 = v1; dSolo = d2; dp1 = d0; dp2 = d1; soloIsA = a2; }

            SliceTriVertex i1 = LerpSliceVert(solo, p1, Mathf.Clamp01(dSolo / (dSolo - dp1)));
            SliceTriVertex i2 = LerpSliceVert(solo, p2, Mathf.Clamp01(dSolo / (dSolo - dp2)));
            s_capPts.Add(i1.Pos); s_capPts.Add(i2.Pos);

            if (soloIsA)
            {
                AddSliceTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, solo, i1, i2);
                AddSliceTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, i1, p1, p2);
                AddSliceTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, i1, p2, i2);
            }
            else
            {
                AddSliceTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, solo, i1, i2);
                AddSliceTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, i1, p1, p2);
                AddSliceTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, i1, p2, i2);
            }
        }

        private static void BuildSliceCaps(Vector3 localN)
        {
            if (s_capPts.Count < 3) return;
            s_dedupCap.Clear();
            for (int i = 0; i < s_capPts.Count; i++)
            {
                Vector3 p = s_capPts[i];
                bool dup = false;
                for (int j = 0; j < s_dedupCap.Count; j++)
                    if ((s_dedupCap[j] - p).sqrMagnitude < 0.000004f) { dup = true; break; }
                if (!dup) s_dedupCap.Add(p);
            }
            if (s_dedupCap.Count < 3) return;

            Vector3 center = Vector3.zero;
            for (int i = 0; i < s_dedupCap.Count; i++) center += s_dedupCap[i];
            center /= s_dedupCap.Count;

            Vector3 refAxis = Mathf.Abs(localN.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 uAxis = Vector3.Cross(refAxis, localN).normalized;
            Vector3 vAxis = Vector3.Cross(localN, uAxis).normalized;
            s_dedupCap.Sort((p1, p2) => Mathf.Atan2(Vector3.Dot(p1 - center, vAxis), Vector3.Dot(p1 - center, uAxis))
                .CompareTo(Mathf.Atan2(Vector3.Dot(p2 - center, vAxis), Vector3.Dot(p2 - center, uAxis))));

            const float uvScale = 2.6f;
            Vector2 cUv = new Vector2(0.5f, 0.5f);
            int n = s_dedupCap.Count;
            for (int i = 0; i < n; i++)
            {
                Vector3 p0 = s_dedupCap[i], p1 = s_dedupCap[(i + 1) % n];
                Vector2 uv0 = cUv + new Vector2(Vector3.Dot(p0 - center, uAxis), Vector3.Dot(p0 - center, vAxis)) * uvScale;
                Vector2 uv1 = cUv + new Vector2(Vector3.Dot(p1 - center, uAxis), Vector3.Dot(p1 - center, vAxis)) * uvScale;
                bool aligned = Vector3.Dot(Vector3.Cross(p0 - center, p1 - center), localN) >= 0f;
                SliceTriVertex vcA = new SliceTriVertex { Pos = center, Nrm = -localN, Uv = cUv };
                SliceTriVertex v0A = new SliceTriVertex { Pos = p0, Nrm = -localN, Uv = uv0 };
                SliceTriVertex v1A = new SliceTriVertex { Pos = p1, Nrm = -localN, Uv = uv1 };
                SliceTriVertex vcB = new SliceTriVertex { Pos = center, Nrm = localN, Uv = cUv };
                SliceTriVertex v0B = new SliceTriVertex { Pos = p0, Nrm = localN, Uv = uv0 };
                SliceTriVertex v1B = new SliceTriVertex { Pos = p1, Nrm = localN, Uv = uv1 };
                if (aligned) { AddSliceTri(s_posA, s_nrmA, s_uvA, s_triA1, vcA, v1A, v0A); AddSliceTri(s_posB, s_nrmB, s_uvB, s_triB1, vcB, v0B, v1B); }
                else         { AddSliceTri(s_posA, s_nrmA, s_uvA, s_triA1, vcA, v0A, v1A); AddSliceTri(s_posB, s_nrmB, s_uvB, s_triB1, vcB, v1B, v0B); }
            }
        }

        private static Mesh BuildCenteredSliceMesh(string name, List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<int> tri0, List<int> tri1, out Vector3 centerOffset, out float approxVolume)
        {
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < pos.Count; i++)
            {
                Vector3 p = pos[i];
                if (p.x < mn.x) mn.x = p.x; if (p.y < mn.y) mn.y = p.y; if (p.z < mn.z) mn.z = p.z;
                if (p.x > mx.x) mx.x = p.x; if (p.y > mx.y) mx.y = p.y; if (p.z > mx.z) mx.z = p.z;
            }
            centerOffset = (mn + mx) * 0.5f;
            Vector3 sz = mx - mn;
            approxVolume = Mathf.Max(0.00001f, sz.x * sz.y * sz.z);
            Vector3[] shifted = new Vector3[pos.Count];
            for (int i = 0; i < pos.Count; i++) shifted[i] = pos[i] - centerOffset;
            Mesh m = new Mesh { name = name, vertices = shifted, normals = nrm.ToArray(), uv = uv.ToArray() };
            if (tri1.Count > 0) { m.subMeshCount = 2; m.SetTriangles(tri0, 0); m.SetTriangles(tri1, 1); }
            else { m.subMeshCount = 1; m.SetTriangles(tri0, 0); }
            m.RecalculateBounds();
            return m;
        }

        private static void BuildClosedBoxMesh(Mesh mesh, Vector3 center, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            Vector3[] v = new Vector3[24]; Vector3[] n = new Vector3[24]; Vector2[] u = new Vector2[24]; int[] t = new int[36];
            void Face(int fi, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 norm, float wu, float hv)
            {
                int vi = fi * 4, ti = fi * 6;
                v[vi] = center + p0; v[vi + 1] = center + p1; v[vi + 2] = center + p2; v[vi + 3] = center + p3;
                n[vi] = n[vi + 1] = n[vi + 2] = n[vi + 3] = norm;
                u[vi] = Vector2.zero; u[vi + 1] = new Vector2(wu, 0); u[vi + 2] = new Vector2(wu, hv); u[vi + 3] = new Vector2(0, hv);
                t[ti] = vi; t[ti + 1] = vi + 2; t[ti + 2] = vi + 1; t[ti + 3] = vi; t[ti + 4] = vi + 3; t[ti + 5] = vi + 2;
            }
            Face(0, new Vector3(-h.x,-h.y,-h.z), new Vector3( h.x,-h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3(-h.x, h.y,-h.z), Vector3.back, size.x, size.y);
            Face(1, new Vector3( h.x,-h.y, h.z), new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x, h.y, h.z), new Vector3( h.x, h.y, h.z), Vector3.forward, size.x, size.y);
            Face(2, new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x,-h.y,-h.z), new Vector3(-h.x, h.y,-h.z), new Vector3(-h.x, h.y, h.z), Vector3.left, size.z, size.y);
            Face(3, new Vector3( h.x,-h.y,-h.z), new Vector3( h.x,-h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3( h.x, h.y,-h.z), Vector3.right, size.z, size.y);
            Face(4, new Vector3(-h.x, h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3( h.x, h.y, h.z), new Vector3(-h.x, h.y, h.z), Vector3.up, size.x, size.z);
            Face(5, new Vector3(-h.x,-h.y, h.z), new Vector3( h.x,-h.y, h.z), new Vector3( h.x,-h.y,-h.z), new Vector3(-h.x,-h.y,-h.z), Vector3.down, size.x, size.z);
            mesh.vertices = v; mesh.normals = n; mesh.uv = u; mesh.subMeshCount = 1; mesh.SetTriangles(t, 0); mesh.RecalculateBounds();
        }

        private static WoodPieceType InferSlicedPieceType(WoodPieceType src, Vector3 sz)
        {
            float maxD = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
            float minD = Mathf.Min(sz.x, Mathf.Min(sz.y, sz.z));
            if (minD > maxD * 0.45f) return WoodPieceType.PoutreCarree;
            if (src == WoodPieceType.PoutreBrute || src == WoodPieceType.PoutreCarree || src == WoodPieceType.DemiPoutre)
                return maxD < 0.55f ? WoodPieceType.Tasseau : WoodPieceType.DemiPoutre;
            if (src == WoodPieceType.PlancheBrute || src == WoodPieceType.PlancheLongue)
                return maxD < 0.55f ? WoodPieceType.Traverse : WoodPieceType.DemiPlanche;
            return src;
        }
    }
}
