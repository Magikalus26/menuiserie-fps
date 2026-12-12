using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Scie a Onglet (Scie_Onglet) : realise des coupes precises a 45 degres.
    /// Abaisse reellement le bras articule (Onglet_Bras) et fait tourner la lame (Onglet_Lame).
    /// Ralentie si Aspirateur_Copeaux est eteint et que la sciure s'accumule.
    /// </summary>
    public class MiterSawMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public Transform sawArm;   // Onglet_Bras
        public Transform sawBlade; // Onglet_Lame
        public TextMesh statusLabelMesh;
        [SerializeField] private float cutDuration = 1.2f;

        public bool IsCutting { get; private set; }
        private WoodCraftPiece _activePiece;
        private float _timer;
        private Quaternion _armRestRot;

        private void Awake()
        {
            if (sawArm == null) sawArm = FindDeepChild(transform, "Onglet_Bras");
            if (sawBlade == null) sawBlade = FindDeepChild(transform, "Onglet_Lame");
            if (sawArm != null) _armRestRot = sawArm.localRotation;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsCutting) return "COUPE ONGLET 45°...";
            if (heldWood != null) return "COUPER A 45° (ONGLET)";
            return "SCIE A ONGLET 45°";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsCutting || heldWood == null) return false;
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
                WoodData wd = _activePiece.GetComponent<WoodData>() ?? _activePiece.gameObject.AddComponent<WoodData>();
                wd.hasPrecisionCut = true;
                wd.isCustomSized = true;
                wd.customCutAngleDeg = 45f;
                wd.AdvanceState(WoodState.Usine);

                if (_activePiece.Rb != null) _activePiece.Rb.isKinematic = false;
                _activePiece = null;
                QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.7f);
            }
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
