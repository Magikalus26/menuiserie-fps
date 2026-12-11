using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Scie a Ruban (Scie_Ruban) : realise des decoupes courbes/chantournees sur les pieces de bois.
    /// Ralentie si Aspirateur_Copeaux est eteint et que la sciure s'accumule.
    /// </summary>
    public class BandSawMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public Transform bladeVisual; // Ruban_Lame
        public TextMesh statusLabelMesh;
        [SerializeField] private float cutDuration = 1.6f;

        public bool IsCutting { get; private set; }
        private WoodCraftPiece _activePiece;
        private float _timer;
        private Vector3 _bladeRestPos;

        private void Awake()
        {
            if (bladeVisual == null) bladeVisual = FindDeepChild(transform, "Ruban_Lame");
            if (bladeVisual != null) _bladeRestPos = bladeVisual.localPosition;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsCutting) return "DECOUPE COURBE...";
            if (heldWood != null) return "DECOUPER COURBE (RUBAN)";
            return "SCIE A RUBAN";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsCutting || heldWood == null) return false;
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
            _activePiece.transform.SetPositionAndRotation(transform.TransformPoint(localPos), transform.rotation * Quaternion.Euler(0f, Mathf.Sin(t * Mathf.PI) * 18f, 0f));

            if (t >= 1f) FinishCut();
        }

        private void FinishCut()
        {
            IsCutting = false;
            if (bladeVisual != null) bladeVisual.localPosition = _bladeRestPos;

            if (_activePiece != null)
            {
                WoodData wd = _activePiece.GetComponent<WoodData>() ?? _activePiece.gameObject.AddComponent<WoodData>();
                wd.MarkCncMachined(CNCMotif.DecoupeCourbe);
                if (_activePiece.Rb != null) _activePiece.Rb.isKinematic = false;
                _activePiece = null;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.65f);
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
