using UnityEngine;

namespace MenuiserieFPS
{
    public enum BandSawCutMode
    {
        LattesGalbeesX2 = 0, // Debite 2 lattes/traverses galbees (banc / dossier chaise)
        DecoupeCourbe = 1,   // Chantourne / courbe le panneau ou la piece
        RefenteX2 = 2        // Refend une piece epaisse en 2 tablettes
    }

    /// <summary>
    /// Scie a Ruban (Scie_Ruban) : decoupes courbes, lattes galbees x2 et refente en tablettes.
    /// Compatible toutes essences et panneaux, avec repere visuel lumineux sur le plateau.
    /// </summary>
    public class BandSawMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static BandSawMachine Instance { get; private set; }

        public Transform bladeVisual; // Ruban_Lame
        public TextMesh statusLabelMesh;
        public GameObject traversePrefab;
        public GameObject tablettePrefab;
        [SerializeField] private float cutDuration = 1.4f;

        public bool IsCutting { get; private set; }
        public BandSawCutMode CutMode { get; private set; } = BandSawCutMode.LattesGalbeesX2;
        public bool IsBlueprintGuided { get; private set; }

        private WoodCraftPiece _activePiece;
        private float _timer;
        private Vector3 _bladeRestPos;
        private GameObject _curveGuide;

        private void Awake()
        {
            Instance = this;
            if (bladeVisual == null) bladeVisual = FindDeepChild(transform, "Ruban_Lame");
            if (bladeVisual != null) _bladeRestPos = bladeVisual.localPosition;
            BuildCurveGuide();
            RefreshLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void CycleMode()
        {
            CutMode = (BandSawCutMode)(((int)CutMode + 1) % 3);
            RefreshLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
        }

        public void SetBlueprintGuidance(bool active, BandSawCutMode mode = BandSawCutMode.LattesGalbeesX2)
        {
            IsBlueprintGuided = active;
            if (active) CutMode = mode;
            RefreshLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "mode") return $"MODE RUBAN : {GetModeLabel()} [E]";
            if (IsCutting) return "DECOUPE RUBAN...";
            if (heldWood != null) return $"SCIE A RUBAN : {GetModeLabel()} [E]";
            return $"CHANGER MODE RUBAN ({GetModeLabel()}) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsCutting) return false;
            if (actionTag == "mode" || heldWood == null)
            {
                CycleMode();
                return true;
            }
            StartCurvedCut(player, heldWood);
            return true;
        }

        public void StartCurvedCut(FPSInteractionController player, WoodCraftPiece piece)
        {
            if (piece == null || IsCutting) return;
            player?.ReleaseIfHolding(piece.gameObject);
            _activePiece = piece;
            IsCutting = true;
            _timer = 0f;
            if (piece.Rb != null) { piece.Rb.isKinematic = true; piece.Rb.linearVelocity = Vector3.zero; }
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, transform.position, 0.8f);
        }

        public void CompleteImmediateForTest()
        {
            if (IsCutting) FinishCut();
        }

        private void Update()
        {
            if (!IsCutting || _activePiece == null) return;

            float spd = DustExtractorMachine.CurrentSpeedMultiplier;
            DustExtractorMachine.NotifyMachiningWork(Time.deltaTime);
            _timer += Time.deltaTime * spd;

            if (bladeVisual != null)
                bladeVisual.localPosition = _bladeRestPos + new Vector3(0f, Mathf.Sin(Time.time * 45f) * 0.008f, 0f);

            float t = Mathf.Clamp01(_timer / cutDuration);
            Vector3 localPos = new Vector3(0f, 0.96f, Mathf.Lerp(-0.22f, 0.22f, t));
            _activePiece.transform.SetPositionAndRotation(
                transform.TransformPoint(localPos),
                transform.rotation * Quaternion.Euler(0f, Mathf.Sin(t * Mathf.PI) * 18f, 0f));

            if (t >= 1f) FinishCut();
        }

        private void FinishCut()
        {
            IsCutting = false;
            if (bladeVisual != null) bladeVisual.localPosition = _bladeRestPos;

            if (_activePiece != null)
            {
                WoodData srcWd = _activePiece.GetComponent<WoodData>();
                if (srcWd == null) srcWd = _activePiece.gameObject.AddComponent<WoodData>();
                WoodPieceType producedType = _activePiece.pieceType;

                if (CutMode == BandSawCutMode.LattesGalbeesX2 && traversePrefab != null)
                {
                    Vector3 outPos = transform.TransformPoint(new Vector3(0f, 0.98f, 0.24f));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        GameObject go = Instantiate(traversePrefab, outPos + transform.right * (s * 0.14f), transform.rotation);
                        go.name = "Latte_Galbee";
                        WoodCraftPiece wcp = go.GetComponent<WoodCraftPiece>();
                        if (wcp == null) wcp = go.AddComponent<WoodCraftPiece>();
                        wcp.pieceType = WoodPieceType.Traverse;
                        wcp.shapedProfileTag = "LatteGalbee";
                        WoodData wd = go.GetComponent<WoodData>();
                        if (wd == null) wd = go.AddComponent<WoodData>();
                        wd.CopyMetadataFrom(srcWd);
                        wd.MarkCncMachined(CNCMotif.DecoupeCourbe);
                    }
                    producedType = WoodPieceType.Traverse;
                    Destroy(_activePiece.gameObject);
                }
                else if (CutMode == BandSawCutMode.RefenteX2 && tablettePrefab != null)
                {
                    Vector3 outPos = transform.TransformPoint(new Vector3(0f, 0.98f, 0.24f));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        GameObject go = Instantiate(tablettePrefab, outPos + transform.right * (s * 0.20f), transform.rotation);
                        go.name = "Tablette_Refendue";
                        WoodCraftPiece wcp = go.GetComponent<WoodCraftPiece>();
                        if (wcp == null) wcp = go.AddComponent<WoodCraftPiece>();
                        wcp.pieceType = WoodPieceType.Tablette;
                        wcp.shapedProfileTag = "Tablette";
                        WoodData wd = go.GetComponent<WoodData>();
                        if (wd == null) wd = go.AddComponent<WoodData>();
                        wd.CopyMetadataFrom(srcWd);
                        wd.AdvanceState(WoodState.Usine);
                    }
                    producedType = WoodPieceType.Tablette;
                    Destroy(_activePiece.gameObject);
                }
                else
                {
                    srcWd.MarkCncMachined(CNCMotif.DecoupeCourbe);
                    if (_activePiece.Rb != null) _activePiece.Rb.isKinematic = false;
                }

                _activePiece = null;
                QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
                BlueprintGuidanceSystem.Instance?.NotifyMachineStepPerformed("ScieRuban", producedType);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.65f);
            }
        }

        private void BuildCurveGuide()
        {
            _curveGuide = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _curveGuide.name = "BandSawGuideLine";
            Destroy(_curveGuide.GetComponent<Collider>());
            _curveGuide.transform.SetParent(transform, false);
            _curveGuide.transform.localPosition = new Vector3(0f, 0.93f, 0f);
            _curveGuide.transform.localScale = new Vector3(0.012f, 0.004f, 0.44f);
            Shader s = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s) { enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.20f, 0.92f, 0.62f, 0.72f));
                _curveGuide.GetComponent<Renderer>().sharedMaterial = m;
            }
        }

        private void RefreshLabel()
        {
            if (statusLabelMesh != null)
            {
                string tag = IsBlueprintGuided ? " [PLAN]" : "";
                statusLabelMesh.text = $"SCIE A RUBAN{tag}\n{GetModeLabel()}";
            }
        }

        private string GetModeLabel()
        {
            return CutMode == BandSawCutMode.LattesGalbeesX2 ? "2x LATTES GALBEES"
                 : (CutMode == BandSawCutMode.RefenteX2 ? "REFENTE 2x TABLETTES" : "DECOUPE COURBE");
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
