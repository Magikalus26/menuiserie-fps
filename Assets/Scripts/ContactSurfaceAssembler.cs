using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Assemblage precis avec surfaces de contact illuminees & points de fixation (facon Made by Hand) :
    /// - Lorsque le joueur approche une piece taillee conforme de Atelier_Table_Montage_Etabli :
    ///   la surface de contact exacte s'illumine en VERT EMERAUDE UNIQUEMENT si la piece est bien orientee
    ///   contre son support (et reste eteinte sinon).
    /// - Une fois posee (AwaitingFastening) : affiche 3 points lumineux dores sur la jonction pour guider
    ///   l'application obligatoire de colle a bois (Bouteille_Colle) ou de vis/tourillons (Visseuse/Marteau) avec [E].
    /// - Zero GC par frame (objets & materiaux pre-alloues) -> 60 FPS constants sur iPhone 16e Safari iOS WebGL.
    /// </summary>
    public class ContactSurfaceAssembler : MonoBehaviour
    {
        public static ContactSurfaceAssembler Instance { get; private set; }

        [Header("Materiaux Serialises WebGL-Safe")]
        public Material contactSurfaceGreenMaterial;
        public Material fastenerPointGoldMaterial;

        [Header("Parametres Detection & Alignement")]
        public float proximityRadius = 2.85f;
        public float maxAlignmentYawErrorDeg = 35f;

        public bool IsContactSurfaceLit { get; private set; }
        public bool IsOrientationAligned { get; private set; }
        public bool AreFastenerPointsActive { get; private set; }
        public int ActiveFastenerCount { get; private set; }
        public string AlignmentHint { get; private set; } = "";

        private GameObject _contactPadGo;
        private Renderer _contactPadRend;
        private const int FastenerPoolCount = 3;
        private readonly GameObject[] _fastenerGos = new GameObject[FastenerPoolCount];
        private readonly Renderer[] _fastenerRends = new Renderer[FastenerPoolCount];

        private Material _runtimeGreenMat;
        private Material _runtimeGoldMat;
        private FPSInteractionController _cachedFps;
        private ProgressiveFurnitureBuilder _builder;
        private float _pulseTime;

        private void Awake()
        {
            Instance = this;
            _builder = GetComponent<ProgressiveFurnitureBuilder>();
            EnsureMaterials();
            BuildPreAllocatedVisuals();
            HideAll();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void EnsureMaterials()
        {
            if (contactSurfaceGreenMaterial != null)
            {
                _runtimeGreenMat = contactSurfaceGreenMaterial;
            }
            else
            {
                if (_builder != null && _builder.dashGreenMaterial != null)
                {
                    _runtimeGreenMat = new Material(_builder.dashGreenMaterial)
                    {
                        name = "Mat_ContactSurface_GreenFallback",
                        enableInstancing = true
                    };
                    _runtimeGreenMat.SetColor("_BaseColor", new Color(0.14f, 1.00f, 0.44f, 0.72f));
                }
                else
                {
                    Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile")
                             ?? Shader.Find("Universal Render Pipeline/Unlit");
                    _runtimeGreenMat = new Material(sh)
                    {
                        name = "Mat_ContactSurface_GreenFallback",
                        enableInstancing = true
                    };
                    _runtimeGreenMat.SetColor("_BaseColor", new Color(0.14f, 1.00f, 0.44f, 0.72f));
                }
            }

            if (fastenerPointGoldMaterial != null)
            {
                _runtimeGoldMat = fastenerPointGoldMaterial;
            }
            else if (_builder != null && _builder.fastenGoldMaterial != null)
            {
                _runtimeGoldMat = _builder.fastenGoldMaterial;
            }
            else
            {
                _runtimeGoldMat = new Material(_runtimeGreenMat)
                {
                    name = "Mat_FastenerPoint_GoldFallback",
                    enableInstancing = true
                };
                _runtimeGoldMat.SetColor("_BaseColor", new Color(1.00f, 0.80f, 0.14f, 0.92f));
            }
        }

        private void BuildPreAllocatedVisuals()
        {
            Transform anchor = (_builder != null && _builder.tabletopAnchor != null)
                ? _builder.tabletopAnchor
                : transform;

            // 1. Dalle lumineuse verte de surface de contact (zero GC)
            _contactPadGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _contactPadGo.name = "ContactSurface_GlowPad";
            Destroy(_contactPadGo.GetComponent<Collider>());
            _contactPadGo.transform.SetParent(anchor, false);
            _contactPadRend = _contactPadGo.GetComponent<Renderer>();
            _contactPadRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _contactPadRend.receiveShadows = false;
            _contactPadRend.sharedMaterial = _runtimeGreenMat;
            _contactPadGo.SetActive(false);

            // 2. Pool pre-alloue de 3 points de fixation dores (Colle / Vis / Tourillons)
            for (int i = 0; i < FastenerPoolCount; i++)
            {
                GameObject pt = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                pt.name = $"FastenerPoint_{i}";
                Destroy(pt.GetComponent<Collider>());
                pt.transform.SetParent(anchor, false);
                Renderer r = pt.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = _runtimeGoldMat;
                pt.SetActive(false);
                _fastenerGos[i] = pt;
                _fastenerRends[i] = r;
            }
        }

        private void LateUpdate()
        {
            EvaluateContactState();
        }

        public void EvaluateContactState()
        {
            if (_builder == null) _builder = ProgressiveFurnitureBuilder.Instance;
            if (_builder == null || !_builder.IsGuidedActive || !_builder.CurrentStepRequirement.HasValue)
            {
                HideAll();
                return;
            }

            _pulseTime += Time.deltaTime;
            FurniturePartRequirement step = _builder.CurrentStepRequirement.Value;
            Transform anchor = _builder.tabletopAnchor != null ? _builder.tabletopAnchor : transform;

            if (_builder.CurrentState == ProgressiveStepState.AwaitingFastening)
            {
                // Piece posee -> affiche la surface de contact + les 3 points de fixation dores!
                IsOrientationAligned = true;
                IsContactSurfaceLit = true;
                ShowContactPad(step, pulseStrength: 0.04f);
                ShowFastenerPoints(step);
                AlignmentHint = "FIXER AVEC COLLE A BOIS OU VISSEUSE SUR LES POINTS DORES [E]";
                return;
            }

            // Etat AwaitingPiece : verifie si le joueur tient la bonne piece taillee pres de l'etabli
            HideFastenerPoints();
            if (_cachedFps == null) _cachedFps = FindAnyObjectByType<FPSInteractionController>();
            WoodCraftPiece heldWood = null;
            if (_cachedFps != null && _cachedFps.HeldObject != null)
                heldWood = _cachedFps.HeldObject.GetComponent<WoodCraftPiece>();

            if (heldWood == null || heldWood.IsSnapped || !_builder.DoesPieceMatchCurrentStep(heldWood))
            {
                IsContactSurfaceLit = false;
                IsOrientationAligned = false;
                AlignmentHint = "";
                if (_contactPadGo != null && _contactPadGo.activeSelf) _contactPadGo.SetActive(false);
                return;
            }

            float distToTable = Vector3.Distance(heldWood.transform.position, anchor.position);
            if (distToTable > proximityRadius)
            {
                IsContactSurfaceLit = false;
                IsOrientationAligned = false;
                AlignmentHint = "APPROCHER LA PIECE DE LA TABLE DE MONTAGE";
                if (_contactPadGo != null && _contactPadGo.activeSelf) _contactPadGo.SetActive(false);
                return;
            }

            // Verifie l'orientation de la piece contre son support (modulo 180 deg par rapport au plateau)
            float deltaYaw = Mathf.Abs(Mathf.DeltaAngle(heldWood.transform.eulerAngles.y, anchor.eulerAngles.y));
            float foldedYaw = Mathf.Min(deltaYaw, Mathf.Abs(180f - deltaYaw));
            bool aligned = foldedYaw <= maxAlignmentYawErrorDeg;

            IsOrientationAligned = aligned;
            if (aligned)
            {
                IsContactSurfaceLit = true;
                AlignmentHint = "SURFACE DE CONTACT ALIGNEE (VERT) — APPUYER [E] POUR POSER";
                ShowContactPad(step, pulseStrength: 0.08f);
            }
            else
            {
                IsContactSurfaceLit = false;
                AlignmentHint = "PIVOTER LA PIECE (MOLETTE) POUR ALIGNER LA SURFACE DE CONTACT";
                if (_contactPadGo != null && _contactPadGo.activeSelf) _contactPadGo.SetActive(false);
            }
        }

        private void ShowContactPad(FurniturePartRequirement step, float pulseStrength)
        {
            if (_contactPadGo == null) return;
            _contactPadGo.SetActive(true);

            // Place la dalle lumineuse exactement sur la face de contact inferieure de la piece attendue
            float contactY = Mathf.Max(0.008f, step.GhostLocalPos.y - step.GhostLocalSize.y * 0.5f + 0.012f);
            float pulse = 1.0f + pulseStrength * Mathf.Sin(_pulseTime * 5.2f);
            float padW = Mathf.Clamp(step.GhostLocalSize.x * 1.06f, 0.14f, 1.35f) * pulse;
            float padD = Mathf.Clamp(step.GhostLocalSize.z * 1.06f, 0.14f, 0.95f) * pulse;

            _contactPadGo.transform.localPosition = new Vector3(step.GhostLocalPos.x, contactY, step.GhostLocalPos.z);
            _contactPadGo.transform.localRotation = Quaternion.identity;
            _contactPadGo.transform.localScale = new Vector3(padW, 0.014f, padD);
        }

        private void ShowFastenerPoints(FurniturePartRequirement step)
        {
            AreFastenerPointsActive = true;
            ActiveFastenerCount = FastenerPoolCount;

            bool wideX = step.GhostLocalSize.x >= step.GhostLocalSize.z;
            float halfSpan = Mathf.Clamp((wideX ? step.GhostLocalSize.x : step.GhostLocalSize.z) * 0.36f, 0.08f, 0.44f);
            float yPos = Mathf.Clamp(step.GhostLocalPos.y + 0.055f, 0.06f, 0.34f);
            float pulseScale = 0.052f + 0.012f * Mathf.Sin(_pulseTime * 6.4f);

            for (int i = 0; i < FastenerPoolCount; i++)
            {
                if (_fastenerGos[i] == null) continue;
                float t = (i - 1f); // -1, 0, +1
                Vector3 offset = wideX
                    ? new Vector3(t * halfSpan, 0f, 0f)
                    : new Vector3(0f, 0f, t * halfSpan);

                _fastenerGos[i].SetActive(true);
                _fastenerGos[i].transform.localPosition = new Vector3(step.GhostLocalPos.x, yPos, step.GhostLocalPos.z) + offset;
                _fastenerGos[i].transform.localScale = Vector3.one * pulseScale;
            }
        }

        private void HideFastenerPoints()
        {
            AreFastenerPointsActive = false;
            ActiveFastenerCount = 0;
            for (int i = 0; i < FastenerPoolCount; i++)
                if (_fastenerGos[i] != null && _fastenerGos[i].activeSelf)
                    _fastenerGos[i].SetActive(false);
        }

        private void HideAll()
        {
            IsContactSurfaceLit = false;
            IsOrientationAligned = false;
            AlignmentHint = "";
            if (_contactPadGo != null && _contactPadGo.activeSelf) _contactPadGo.SetActive(false);
            HideFastenerPoints();
        }
    }
}
