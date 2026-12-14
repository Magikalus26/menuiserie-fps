using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum TableSawCutProfile
    {
        Debit2Moities = 0,     // 2x Demi-Planche ou 2x Demi-Poutre
        Debit4Tasseaux = 1,    // 4x Tasseaux / Pieds
        Debit3Traverses = 2,   // 3x Traverses / Lattes
        Debit2Tablettes = 3,   // 2x Tablettes / Panneaux
        DelignageLongueur = 4  // 2x Planches Longues delignees
    }

    /// <summary>
    /// Scie sur table multi-debits avec repere/curseur visuel de coupe lumineux :
    /// - Compatible avec TOUTES les essences et formats (Pin, Chene, Hetre, Noyer, Erable, Bouleau,
    ///   Bois exotique, Contreplaque, Verre).
    /// - Permet de debiter en 2, 3 ou 4 vraies pieces distinctes (Tasseaux, Pieds, Traverses, Tablettes,
    ///   Planches longues, Demi-planches) avec apercu des lignes de coupe lumineuses avant validation [E].
    /// </summary>
    public class TableSawMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static TableSawMachine Instance { get; private set; }

        [Header("Pieces mobiles (auto-decouvertes depuis le FBX)")]
        public Transform sawBlade;
        public Transform powerButton;
        public Collider bladeTriggerZone;
        public Transform lengthSliderVisual;
        public Transform angleWheelVisual;
        public TextMesh settingsLabelMesh;

        [Header("Prefabs de sortie multi-pieces")]
        public GameObject demiPlanchePrefab;
        public GameObject demiPoutrePrefab;
        public GameObject tasseauPrefab;
        public GameObject traversePrefab;
        public GameObject tablettePrefab;
        public GameObject plancheLonguePrefab;

        [Header("Parametres de rotation et decoupe")]
        [SerializeField] private float bladeSpinSpeed = 1800f;
        [SerializeField] private float splitLateralOffset = 0.22f;
        [SerializeField] private float splitOutwardImpulse = 0.55f;

        public bool IsRunning { get; private set; }
        public TableSawCutProfile CutProfile { get; private set; } = TableSawCutProfile.Debit2Moities;
        public bool IsBlueprintGuided { get; private set; }

        private AudioSource _sawAudio;
        private ParticleSystem _sawdustVfx;
        private Vector3 _buttonRestLocalPos;
        private Vector3 _sliderBaseLocalPos;
        private Quaternion _wheelBaseLocalRot;
        private float _buttonPressAnim;
        private readonly HashSet<WoodCraftPiece> _alreadyCutPieces = new HashSet<WoodCraftPiece>();
        private readonly List<GameObject> _cutGuideLines = new List<GameObject>();
        private Material _guideLineMat;

        private void Awake()
        {
            Instance = this;
            if (sawBlade == null) sawBlade = FindDeepChild(transform, "Scie_Lame");
            if (powerButton == null) powerButton = FindDeepChild(transform, "Bouton_Marche_Arret");
            if (powerButton != null)
            {
                _buttonRestLocalPos = powerButton.localPosition;
                if (powerButton.GetComponent<TableSawSwitchProxy>() == null)
                {
                    TableSawSwitchProxy proxy = powerButton.gameObject.AddComponent<TableSawSwitchProxy>();
                    proxy.machine = this;
                }
            }
            if (lengthSliderVisual != null) _sliderBaseLocalPos = lengthSliderVisual.localPosition;
            if (angleWheelVisual != null) _wheelBaseLocalRot = angleWheelVisual.localRotation;

            _sawAudio = gameObject.AddComponent<AudioSource>();
            _sawAudio.spatialBlend = 1f;
            _sawAudio.loop = true;
            _sawAudio.volume = 0.45f;
            _sawAudio.playOnAwake = false;

            SetupSawdustParticles();
            BuildVisualCutGuideLines();
        }

        private void Start()
        {
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged += RefreshSettingsVisuals;
            RefreshSettingsVisuals();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged -= RefreshSettingsVisuals;
        }

        public void SetCutProfile(TableSawCutProfile profile)
        {
            CutProfile = profile;
            RefreshSettingsVisuals();
            RefreshCutGuideLines();
        }

        public void CycleCutProfile()
        {
            CutProfile = (TableSawCutProfile)(((int)CutProfile + 1) % 5);
            RefreshSettingsVisuals();
            RefreshCutGuideLines();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
        }

        public void SetBlueprintGuidance(bool active, TableSawCutProfile recommendedProfile)
        {
            IsBlueprintGuided = active;
            if (active)
                CutProfile = recommendedProfile;
            RefreshSettingsVisuals();
            RefreshCutGuideLines();
        }

        public static string GetProfileDisplayName(TableSawCutProfile p)
        {
            switch (p)
            {
                case TableSawCutProfile.Debit2Moities: return "2x MOITIES (60cm)";
                case TableSawCutProfile.Debit4Tasseaux: return "4x TASSEAUX / PIEDS";
                case TableSawCutProfile.Debit3Traverses: return "3x TRAVERSES / LATTES";
                case TableSawCutProfile.Debit2Tablettes: return "2x TABLETTES";
                case TableSawCutProfile.DelignageLongueur: return "2x PLANCHES LONGUES";
                default: return "DEBIT MULTI";
            }
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;

            if (actionTag == "saw_profile" || actionTag == "saw_length")
            {
                if (freeMode && actionTag == "saw_length")
                    return $"DEBIT : {GetProfileDisplayName(CutProfile)} ({Mathf.RoundToInt(settings.freeCutLengthMeters * 100f)}cm) [E]";
                return $"PROFIL COUPE : {GetProfileDisplayName(CutProfile)} [E]";
            }

            if (actionTag == "saw_angle")
            {
                float ang = settings != null ? settings.freeCutAngleDegrees : 0f;
                return $"ANGLE LAME : {Mathf.RoundToInt(ang)} deg [E]";
            }

            if (heldWood != null && !heldWood.IsSnapped)
            {
                return $"DEBITER {heldWood.GetDisplayLabel().ToUpperInvariant()} -> {GetProfileDisplayName(CutProfile)} [E]";
            }

            return IsRunning
                ? $"ARRETER SCIE ({GetProfileDisplayName(CutProfile)}) [E]"
                : $"ALLUMER SCIE ({GetProfileDisplayName(CutProfile)}) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;

            if (actionTag == "saw_profile" || actionTag == "saw_length")
            {
                CycleCutProfile();
                if (settings != null && settings.currentMode == WoodCuttingMode.TailleLibre)
                    settings.CycleCutLength();
                return true;
            }

            if (actionTag == "saw_angle")
            {
                if (settings != null)
                {
                    settings.CycleCutAngle();
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
                }
                return true;
            }

            // Si le joueur tient N'IMPORTE QUELLE piece de bois / panneau / contreplaque / verre : decoupe directe!
            if (heldWood != null && !heldWood.IsSnapped)
            {
                if (!IsRunning) SetRunning(true);
                CutWoodPiece(heldWood, player);
                return true;
            }

            TogglePower();
            return true;
        }

        public void TogglePower() => SetRunning(!IsRunning);

        public void SetRunning(bool running)
        {
            if (IsRunning == running) return;
            IsRunning = running;
            _buttonPressAnim = 1f;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.75f);

            if (IsRunning)
            {
                _sawAudio.clip = WorkshopAudioSynthesizer.SawLoopClip;
                _sawAudio.Play();
            }
            else
            {
                _sawAudio.Stop();
            }
            RefreshCutGuideLines();
        }

        public void RefreshSettingsVisuals()
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;
            float lenM = settings != null ? settings.freeCutLengthMeters : 0.60f;
            float angleDeg = settings != null ? settings.freeCutAngleDegrees : 0f;

            if (lengthSliderVisual != null)
            {
                float t = ((int)CutProfile) / 4f;
                lengthSliderVisual.localPosition = _sliderBaseLocalPos + new Vector3(Mathf.Lerp(-0.18f, 0.18f, t), 0f, 0f);
            }

            if (angleWheelVisual != null)
            {
                angleWheelVisual.localRotation = _wheelBaseLocalRot * Quaternion.Euler(0f, angleDeg * 4f, 0f);
            }

            if (settingsLabelMesh != null)
            {
                string guideTag = IsBlueprintGuided ? " [PLAN]" : "";
                if (freeMode)
                    settingsLabelMesh.text = $"SCIE SUR TABLE{guideTag}\n{GetProfileDisplayName(CutProfile)}\n{Mathf.RoundToInt(lenM * 100f)}cm | {Mathf.RoundToInt(angleDeg)} deg";
                else
                    settingsLabelMesh.text = $"SCIE SUR TABLE{guideTag}\n{GetProfileDisplayName(CutProfile)}";
            }
        }

        private void Update()
        {
            if (IsRunning && sawBlade != null)
            {
                float dustSpd = DustExtractorMachine.CurrentSpeedMultiplier;
                sawBlade.Rotate(Vector3.right, -bladeSpinSpeed * dustSpd * Time.deltaTime, Space.Self);
            }

            if (_buttonPressAnim > 0f && powerButton != null)
            {
                _buttonPressAnim = Mathf.Max(0f, _buttonPressAnim - Time.deltaTime * 5f);
                float depth = Mathf.Sin(_buttonPressAnim * Mathf.PI) * 0.015f;
                powerButton.localPosition = _buttonRestLocalPos + new Vector3(0f, 0f, -depth);
            }
        }

        public void HandleWoodEnteredBlade(WoodCraftPiece piece) => OnWoodEnteredBlade(piece);

        public void OnWoodEnteredBlade(WoodCraftPiece piece)
        {
            if (!IsRunning || piece == null || piece.IsSnapped) return;

            // Coupe geometrique 3D reelle via WorkstationCameraFocus (systeme unifie Made by Hand)
            if (_alreadyCutPieces.Add(piece) && (piece.Data == null || piece.Data.species != WoodSpecies.Verre))
            {
                FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
                fps?.ReleaseIfHolding(piece.gameObject);

                Vector3 bladePos = sawBlade != null ? sawBlade.position : transform.position + Vector3.up * 0.90f;
                float ang = WoodCuttingSettings.Instance != null ? WoodCuttingSettings.Instance.freeCutAngleDegrees : 0f;
                Vector3 bladeNrm = Quaternion.AngleAxis(ang, transform.up) * transform.right;

                BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
                if (tracer != null && tracer.HasActiveTrace && tracer.TracedWood == piece)
                {
                    bladePos = tracer.TracePlanePoint;
                    bladeNrm = tracer.TracePlaneNormal;
                }

                GameObject otherHalf = WorkstationCameraFocus.SliceWoodAlongPlane(piece.gameObject, bladePos, bladeNrm, splitOutwardImpulse, keepLargerOnSource: true);
                if (otherHalf != null)
                {
                    piece.MarkAsCraftedForCurrentStep();
                    WoodCraftPiece scrapWcp = otherHalf.GetComponent<WoodCraftPiece>();
                    if (scrapWcp != null) scrapWcp.isWoodScrap = true;
                    DustExtractorMachine.NotifyMachiningWork(0.8f);
                    QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
                    if (_sawdustVfx != null) { _sawdustVfx.transform.position = bladePos; _sawdustVfx.Play(); }
                    return;
                }
            }

            CutWoodPiece(piece, null);
        }

        public List<WoodCraftPiece> CutWoodPiece(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            var spawned = new List<WoodCraftPiece>();
            if (piece == null || piece.IsSnapped) return spawned;

            if (!_alreadyCutPieces.Add(piece)) return spawned;

            FPSInteractionController fps = player != null ? player : FindAnyObjectByType<FPSInteractionController>();
            if (fps != null)
                fps.ReleaseIfHolding(piece.gameObject);

            Vector3 cutCenter = bladeTriggerZone != null
                ? bladeTriggerZone.bounds.center
                : (sawBlade != null ? sawBlade.position + Vector3.up * 0.08f : piece.transform.position);

            // VRAIE DECOUPE GEOMETRIQUE 3D UNIFIEE (Calepinage multi-pieces VERT/ROUGE + protection sur-decoupe!)
            if (piece.Data == null || piece.Data.species != WoodSpecies.Verre)
            {
                ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
                if (prog != null && prog.IsGuidedActive && prog.CurrentStepRequirement.HasValue)
                {
                    VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(piece.gameObject);
                    if (vwb != null)
                    {
                        piece.transform.position = new Vector3(cutCenter.x, Mathf.Max(cutCenter.y + 0.05f, transform.position.y + 0.90f), cutCenter.z);
                        if (!vwb.HasMultiPieceLayout)
                            UnifiedWoodworkingPipeline.ProjectActiveStepOntoWood(piece);

                        var readyList = new List<WoodCraftPiece>(8);
                        var scrapList = new List<WoodCraftPiece>(8);
                        VoxelToolProcessor.ApplyAllMultiPieceCutsOnMachine(vwb, WorkshopToolType.ScieAMain, readyList, scrapList);

                        var outAll = new List<WoodCraftPiece>(readyList.Count + scrapList.Count);
                        for (int i = 0; i < readyList.Count; i++)
                        {
                            WoodCraftPiece rp = readyList[i];
                            if (rp == null) continue;
                            // Aligne proprement chaque piece verte extraite sur la sortie de la scie
                            rp.transform.position = cutCenter + transform.right * ((i - (readyList.Count - 1) * 0.5f) * 0.14f) + Vector3.up * 0.06f;
                            outAll.Add(rp);
                        }
                        for (int i = 0; i < scrapList.Count; i++)
                            if (scrapList[i] != null) outAll.Add(scrapList[i]);

                        DustExtractorMachine.NotifyMachiningWork(0.8f);
                        QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
                        if (_sawdustVfx != null) { _sawdustVfx.transform.position = cutCenter; _sawdustVfx.Play(); }
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, cutCenter, 0.80f);
                        _alreadyCutPieces.Remove(piece);
                        return outAll;
                    }
                }

                float ang = WoodCuttingSettings.Instance != null ? WoodCuttingSettings.Instance.freeCutAngleDegrees : 0f;
                Vector3 planePt = cutCenter;
                Vector3 planeNrm = Quaternion.AngleAxis(ang, transform.up) * transform.right;

                BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
                bool hasTrace = tracer != null && tracer.HasActiveTrace && tracer.TracedWood == piece;
                if (hasTrace)
                {
                    planePt = tracer.TracePlanePoint;
                    planeNrm = tracer.TracePlaneNormal;
                }
                else
                {
                    planePt = piece.transform.position;
                    BoxCollider bc = piece.GetComponent<BoxCollider>();
                    if (bc != null)
                    {
                        Vector3 sz = Vector3.Scale(bc.size, piece.transform.lossyScale);
                        planeNrm = Quaternion.AngleAxis(ang, piece.transform.up) * (sz.x >= sz.z ? piece.transform.right : piece.transform.forward);
                    }
                }

                int targetPieces = CutProfile == TableSawCutProfile.Debit4Tasseaux ? 4
                                 : (CutProfile == TableSawCutProfile.Debit3Traverses ? 3 : 2);

                piece.transform.position = new Vector3(cutCenter.x, Mathf.Max(cutCenter.y + 0.05f, transform.position.y + 0.90f), cutCenter.z);
                if (!hasTrace) planePt = piece.transform.position;

                var piecesToReturn = new List<WoodCraftPiece> { piece };
                if (targetPieces == 2)
                {
                    GameObject b = WorkstationCameraFocus.SliceWoodAlongPlane(piece.gameObject, planePt, planeNrm, splitOutwardImpulse, keepLargerOnSource: true);
                    if (b != null)
                    {
                        WoodCraftPiece wcpB = b.GetComponent<WoodCraftPiece>();
                        if (wcpB != null) { wcpB.isWoodScrap = true; piecesToReturn.Add(wcpB); }
                    }
                }
                else
                {
                    GameObject b1 = WorkstationCameraFocus.SliceWoodAlongPlane(piece.gameObject, piece.transform.position, planeNrm, splitOutwardImpulse * 0.7f, keepLargerOnSource: true);
                    if (b1 != null)
                    {
                        piecesToReturn.Add(b1.GetComponent<WoodCraftPiece>());
                        GameObject b2 = WorkstationCameraFocus.SliceWoodAlongPlane(piece.gameObject, piece.transform.position, planeNrm, splitOutwardImpulse * 0.6f, keepLargerOnSource: true);
                        if (b2 != null) piecesToReturn.Add(b2.GetComponent<WoodCraftPiece>());
                        if (targetPieces >= 4)
                        {
                            GameObject b3 = WorkstationCameraFocus.SliceWoodAlongPlane(b1, b1.transform.position, planeNrm, splitOutwardImpulse * 0.6f, keepLargerOnSource: true);
                            if (b3 != null) piecesToReturn.Add(b3.GetComponent<WoodCraftPiece>());
                        }
                    }
                }

                piece.MarkAsCraftedForCurrentStep();
                DustExtractorMachine.NotifyMachiningWork(0.8f);
                QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
                if (_sawdustVfx != null) { _sawdustVfx.transform.position = cutCenter; _sawdustVfx.Play(); }
                _alreadyCutPieces.Remove(piece);
                return piecesToReturn;
            }

            Vector3 splitAxis = transform.right;
            Vector3 fwdAxis = transform.forward;
            Quaternion spawnRot = transform.rotation;
            float spawnY = Mathf.Max(cutCenter.y + 0.05f, transform.position.y + 0.90f);

            WoodData srcData = piece.GetComponent<WoodData>();
            if (srcData != null && srcData.isMarkedForCut)
            {
                srcData.hasPrecisionCut = true;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, cutCenter, 0.5f);
            }

            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;
            float customLen = freeMode ? Mathf.Clamp(settings.freeCutLengthMeters, 0.25f, 1.05f) : 0.60f;
            float cutAngle = settings != null ? settings.freeCutAngleDegrees : 0f;

            // Determine nombre et type de pieces generees selon le profil de coupe
            GameObject outPrefab;
            WoodPieceType outType;
            int outCount;
            string profileTag;

            bool isBeamLike = piece.pieceType == WoodPieceType.PoutreBrute
                           || piece.pieceType == WoodPieceType.PoutreCarree
                           || piece.pieceType == WoodPieceType.DemiPoutre;

            switch (CutProfile)
            {
                case TableSawCutProfile.Debit4Tasseaux:
                    outPrefab = tasseauPrefab != null ? tasseauPrefab : (demiPoutrePrefab ?? demiPlanchePrefab);
                    outType = WoodPieceType.Tasseau;
                    outCount = 4;
                    profileTag = "Tasseau";
                    break;

                case TableSawCutProfile.Debit3Traverses:
                    outPrefab = traversePrefab != null ? traversePrefab : (demiPlanchePrefab ?? demiPoutrePrefab);
                    outType = WoodPieceType.Traverse;
                    outCount = 3;
                    profileTag = "Traverse";
                    break;

                case TableSawCutProfile.Debit2Tablettes:
                    outPrefab = tablettePrefab != null ? tablettePrefab : (demiPlanchePrefab ?? plancheLonguePrefab);
                    outType = WoodPieceType.Tablette;
                    outCount = 2;
                    profileTag = "Tablette";
                    break;

                case TableSawCutProfile.DelignageLongueur:
                    outPrefab = plancheLonguePrefab != null ? plancheLonguePrefab : demiPlanchePrefab;
                    outType = WoodPieceType.PlancheLongue;
                    outCount = 2;
                    profileTag = "PlancheDelignee";
                    break;

                default: // Debit2Moities
                    outPrefab = isBeamLike ? demiPoutrePrefab : demiPlanchePrefab;
                    outType = isBeamLike ? WoodPieceType.DemiPoutre : WoodPieceType.DemiPlanche;
                    outCount = 2;
                    profileTag = isBeamLike ? "DemiPoutre" : "DemiPlanche";
                    break;
            }

            if (outPrefab == null) outPrefab = demiPlanchePrefab ?? demiPoutrePrefab;
            if (outPrefab == null) return spawned;

            // Repartition propre sans chevauchement ni clipping sur la table de sortie
            float spacing = outCount >= 4 ? 0.13f : (outCount == 3 ? 0.17f : splitLateralOffset * 2f);
            float startOffset = -spacing * (outCount - 1) * 0.5f;

            for (int i = 0; i < outCount; i++)
            {
                float lat = startOffset + i * spacing;
                float zOff = (i % 2 == 0) ? -0.05f : 0.05f;
                Vector3 pos = new Vector3(cutCenter.x, spawnY, cutCenter.z) + splitAxis * lat + fwdAxis * zOff;
                Vector3 pushDir = (splitAxis * (lat >= 0f ? 1f : -1f) + Vector3.up * 0.35f).normalized;

                WoodCraftPiece newPiece = SpawnOutputPiece(
                    outPrefab, outType, profileTag, pos, spawnRot, pushDir,
                    srcData, freeMode, customLen, cutAngle, i);
                if (newPiece != null) spawned.Add(newPiece);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, cutCenter, 0.9f);
            DustExtractorMachine.NotifyMachiningWork(0.8f);
            QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();

            if (_sawdustVfx != null)
            {
                _sawdustVfx.transform.position = cutCenter;
                _sawdustVfx.Play();
            }

            Destroy(piece.gameObject);
            return spawned;
        }

        private WoodCraftPiece SpawnOutputPiece(
            GameObject prefab, WoodPieceType targetType, string profileTag,
            Vector3 pos, Quaternion rot, Vector3 pushDir, WoodData srcData,
            bool customSized, float lengthM, float angleDeg, int idx)
        {
            GameObject obj = Instantiate(prefab, pos, rot);
            obj.name = $"{prefab.name}_{profileTag}_{idx + 1}";

            if (customSized && (targetType == WoodPieceType.DemiPlanche || targetType == WoodPieceType.DemiPoutre))
            {
                float scaleX = Mathf.Clamp(lengthM / 0.60f, 0.35f, 1.75f);
                Vector3 ls = obj.transform.localScale;
                obj.transform.localScale = new Vector3(ls.x * scaleX, ls.y, ls.z);
            }

            WoodCraftPiece wcp = obj.GetComponent<WoodCraftPiece>();
            if (wcp == null) wcp = obj.AddComponent<WoodCraftPiece>();
            wcp.pieceType = targetType;
            wcp.shapedProfileTag = profileTag;

            WoodData dstData = obj.GetComponent<WoodData>();
            if (dstData == null) dstData = obj.AddComponent<WoodData>();
            if (srcData != null)
                dstData.CopyMetadataFrom(srcData);
            dstData.AdvanceState(WoodState.Usine);

            if (customSized || angleDeg > 0.5f)
            {
                dstData.isCustomSized = true;
                dstData.customLengthM = lengthM;
                dstData.customCutAngleDeg = angleDeg;
                if (angleDeg > 0.5f)
                    AddBevelCutIndicator(obj.transform, angleDeg);
            }

            Rigidbody rb = obj.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.AddForce(pushDir * splitOutwardImpulse, ForceMode.Impulse);
            }
            return wcp;
        }

        private void BuildVisualCutGuideLines()
        {
            Shader haloShader = Shader.Find("MenuiserieFPS/BlueprintHaloMobile")
                             ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (haloShader != null)
            {
                _guideLineMat = new Material(haloShader) { name = "Mat_SawCutGuide", enableInstancing = true };
                _guideLineMat.SetColor("_BaseColor", new Color(0.15f, 0.88f, 1.0f, 0.72f));
            }

            // 3 lignes guides lumineuses paralleles au-dessus du plateau de scie (affichees selon profil 2, 3 ou 4 pieces)
            for (int i = 0; i < 3; i++)
            {
                GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
                line.name = $"CutGuideLine_{i + 1}";
                Destroy(line.GetComponent<Collider>());
                line.transform.SetParent(transform, false);
                line.transform.localPosition = new Vector3(0f, 0.862f, 0f);
                line.transform.localScale = new Vector3(0.012f, 0.004f, 0.86f);
                if (_guideLineMat != null)
                    line.GetComponent<Renderer>().sharedMaterial = _guideLineMat;
                _cutGuideLines.Add(line);
            }
            RefreshCutGuideLines();
        }

        private void RefreshCutGuideLines()
        {
            if (_cutGuideLines.Count < 3) return;
            int cutCount = CutProfile == TableSawCutProfile.Debit4Tasseaux ? 3
                         : (CutProfile == TableSawCutProfile.Debit3Traverses ? 2 : 1);

            if (_guideLineMat != null)
            {
                Color c = IsBlueprintGuided
                    ? new Color(0.20f, 1.0f, 0.55f, 0.85f)
                    : (IsRunning ? new Color(1.0f, 0.65f, 0.12f, 0.78f) : new Color(0.18f, 0.80f, 1.0f, 0.52f));
                _guideLineMat.SetColor("_BaseColor", c);
            }

            float[] xPositions = cutCount == 1 ? new[] { 0f }
                               : (cutCount == 2 ? new[] { -0.11f, 0.11f }
                               : new[] { -0.16f, 0f, 0.16f });

            for (int i = 0; i < _cutGuideLines.Count; i++)
            {
                bool show = i < cutCount;
                _cutGuideLines[i].SetActive(show);
                if (show)
                    _cutGuideLines[i].transform.localPosition = new Vector3(xPositions[i], 0.862f, 0f);
            }
        }

        private static void AddBevelCutIndicator(Transform piece, float angleDeg)
        {
            GameObject bevel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bevel.name = "CutLine_BevelIndicator";
            Destroy(bevel.GetComponent<Collider>());
            bevel.transform.SetParent(piece, false);
            bevel.transform.localPosition = new Vector3(0.22f, 0.017f, 0f);
            bevel.transform.localRotation = Quaternion.Euler(0f, angleDeg, 0f);
            bevel.transform.localScale = new Vector3(0.012f, 0.003f, 0.12f);

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (lit != null)
            {
                Material m = new Material(lit) { name = "Mat_BevelCut", enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.95f, 0.68f, 0.08f, 1f));
                bevel.GetComponent<Renderer>().sharedMaterial = m;
            }
        }

        private void SetupSawdustParticles()
        {
            GameObject vfxObj = new GameObject("SawdustBurstVFX");
            vfxObj.transform.SetParent(transform, false);
            vfxObj.transform.localPosition = new Vector3(0f, 0.90f, 0f);

            _sawdustVfx = vfxObj.AddComponent<ParticleSystem>();
            _sawdustVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _sawdustVfx.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 28;
            main.duration = 0.25f;
            main.startLifetime = 0.45f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.025f);
            main.startColor = new Color(0.84f, 0.67f, 0.42f, 1f);
            main.gravityModifier = 1.2f;

            var emission = _sawdustVfx.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });

            var shape = _sawdustVfx.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.03f;

            ParticleSystemRenderer psr = vfxObj.GetComponent<ParticleSystemRenderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                         ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null)
            {
                Material mat = new Material(shader);
                mat.SetColor("_BaseColor", new Color(0.84f, 0.67f, 0.42f, 1f));
                psr.sharedMaterial = mat;
            }
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == targetName) return child;
                Transform found = FindDeepChild(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
