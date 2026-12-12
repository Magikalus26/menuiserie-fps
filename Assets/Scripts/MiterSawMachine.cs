using UnityEngine;

namespace MenuiserieFPS
{
    public enum MiterCutMode
    {
        Onglet45 = 0,       // Coupe de precision 45 deg
        TronconnageX2 = 1,  // Debite en 2 traverses precises a 90 deg
        Biseau30 = 2        // Coupe biaisee 30 deg
    }

    /// <summary>
    /// Scie a Onglet (Scie_Onglet) : coupes d'angle 45/30 deg ET tronconnage multi-pieces x2
    /// avec ligne laser de coupe lumineuse sur le plateau. Compatible toutes essences.
    /// </summary>
    public class MiterSawMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static MiterSawMachine Instance { get; private set; }

        public Transform sawArm;   // Onglet_Bras
        public Transform sawBlade; // Onglet_Lame
        public TextMesh statusLabelMesh;
        public GameObject traversePrefab;
        [SerializeField] private float cutDuration = 1.1f;

        public bool IsCutting { get; private set; }
        public MiterCutMode CutMode { get; private set; } = MiterCutMode.Onglet45;
        public bool IsBlueprintGuided { get; private set; }

        private WoodCraftPiece _activePiece;
        private float _timer;
        private Quaternion _armRestRot;
        private GameObject _laserGuide;

        private void Awake()
        {
            Instance = this;
            if (sawArm == null) sawArm = FindDeepChild(transform, "Onglet_Bras");
            if (sawBlade == null) sawBlade = FindDeepChild(transform, "Onglet_Lame");
            if (sawArm != null) _armRestRot = sawArm.localRotation;
            BuildLaserGuide();
            RefreshLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void CycleMode()
        {
            CutMode = (MiterCutMode)(((int)CutMode + 1) % 3);
            RefreshLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
        }

        public void SetBlueprintGuidance(bool active, MiterCutMode mode = MiterCutMode.Onglet45)
        {
            IsBlueprintGuided = active;
            if (active) CutMode = mode;
            RefreshLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "mode")
                return $"MODE ONGLET : {GetModeLabel()} [E]";
            if (IsCutting) return "COUPE EN COURS...";
            if (heldWood != null) return $"COUPER ({GetModeLabel()}) [E]";
            return $"SCIE A ONGLET ({GetModeLabel()}) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsCutting) return false;
            if (actionTag == "mode" || heldWood == null)
            {
                CycleMode();
                return true;
            }
            StartMiterCut(player, heldWood);
            return true;
        }

        public void StartMiterCut(FPSInteractionController player, WoodCraftPiece piece)
        {
            if (piece == null || IsCutting) return;
            player?.ReleaseIfHolding(piece.gameObject);
            _activePiece = piece;
            IsCutting = true;
            _timer = 0f;
            if (piece.Rb != null) { piece.Rb.isKinematic = true; piece.Rb.linearVelocity = Vector3.zero; }
            piece.transform.SetPositionAndRotation(transform.TransformPoint(new Vector3(0f, 0.92f, -0.02f)), transform.rotation);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, transform.position, 0.85f);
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

            float t = Mathf.Clamp01(_timer / cutDuration);
            float armAngle = Mathf.Sin(t * Mathf.PI) * 32f;
            if (sawArm != null) sawArm.localRotation = _armRestRot * Quaternion.Euler(armAngle, 0f, 0f);
            if (sawBlade != null) sawBlade.Rotate(Vector3.right, -2200f * Time.deltaTime, Space.Self);

            if (t >= 1f) FinishCut();
        }

        private void FinishCut()
        {
            IsCutting = false;
            if (sawArm != null) sawArm.localRotation = _armRestRot;

            if (_activePiece != null)
            {
                WoodData srcWd = _activePiece.GetComponent<WoodData>();
                if (srcWd == null) srcWd = _activePiece.gameObject.AddComponent<WoodData>();

                if (CutMode == MiterCutMode.TronconnageX2 && traversePrefab != null)
                {
                    Vector3 basePos = transform.TransformPoint(new Vector3(0f, 0.96f, 0f));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        GameObject go = Instantiate(traversePrefab, basePos + transform.right * (s * 0.16f), transform.rotation);
                        go.name = $"{traversePrefab.name}_Onglet";
                        WoodCraftPiece wcp = go.GetComponent<WoodCraftPiece>();
                        if (wcp == null) wcp = go.AddComponent<WoodCraftPiece>();
                        wcp.pieceType = WoodPieceType.Traverse;
                        wcp.shapedProfileTag = "Traverse";
                        WoodData wd = go.GetComponent<WoodData>();
                        if (wd == null) wd = go.AddComponent<WoodData>();
                        wd.CopyMetadataFrom(srcWd);
                        wd.hasPrecisionCut = true;
                        wd.AdvanceState(WoodState.Usine);
                    }
                    Destroy(_activePiece.gameObject);
                }
                else
                {
                    srcWd.hasPrecisionCut = true;
                    srcWd.isCustomSized = true;
                    srcWd.customCutAngleDeg = CutMode == MiterCutMode.Biseau30 ? 30f : 45f;
                    srcWd.AdvanceState(WoodState.Usine);
                    if (_activePiece.Rb != null) _activePiece.Rb.isKinematic = false;
                }

                _activePiece = null;
                QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
                BlueprintGuidanceSystem.Instance?.NotifyMachineStepPerformed("ScieOnglet", WoodPieceType.Traverse);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.7f);
            }
        }

        private void BuildLaserGuide()
        {
            _laserGuide = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _laserGuide.name = "MiterLaserGuide";
            Destroy(_laserGuide.GetComponent<Collider>());
            _laserGuide.transform.SetParent(transform, false);
            _laserGuide.transform.localPosition = new Vector3(0f, 0.895f, -0.02f);
            _laserGuide.transform.localScale = new Vector3(0.010f, 0.004f, 0.44f);
            Shader s = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s) { enableInstancing = true };
                m.SetColor("_BaseColor", new Color(1.0f, 0.25f, 0.18f, 0.75f));
                _laserGuide.GetComponent<Renderer>().sharedMaterial = m;
            }
        }

        private void RefreshLabel()
        {
            if (_laserGuide != null)
            {
                float rotY = CutMode == MiterCutMode.Onglet45 ? 45f : (CutMode == MiterCutMode.Biseau30 ? 30f : 0f);
                _laserGuide.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
            }
            if (statusLabelMesh != null)
            {
                string tag = IsBlueprintGuided ? " [PLAN]" : "";
                statusLabelMesh.text = $"SCIE A ONGLET{tag}\n{GetModeLabel()}";
            }
        }

        private string GetModeLabel()
        {
            return CutMode == MiterCutMode.Onglet45 ? "ONGLET 45°"
                 : (CutMode == MiterCutMode.TronconnageX2 ? "TRONCONNAGE x2" : "BISEAU 30°");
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
