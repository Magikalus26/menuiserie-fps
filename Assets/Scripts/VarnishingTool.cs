using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Outil de finition au vernis (Pinceau_Finition) :
    /// 1) Trempe le pinceau dans Pot_Vernis (les poils Pinceau_Poils prennent la teinte ambree Mat_Vernis_Brillant).
    /// 2) Maintenir le clic gauche (ou glisser le doigt sur iPhone 16e) sur un meuble termine
    ///    bascule progressivement son rendu vers une finition vernie satinee (etat "Verni"),
    ///    augmentant son prix de vente de +50 % a la livraison.
    /// </summary>
    public class VarnishingTool : MonoBehaviour
    {
        [Header("Visuel poils du pinceau")]
        public Renderer bristlesRenderer; // Pinceau_Poils
        public Material dryBristlesMaterial;
        public Material wetVarnishMaterial; // Mat_Vernis_Brillant

        [Header("Parametres de vernissage")]
        [SerializeField] private float varnishRatePerSecond = 0.48f; // ~2.1s pour vernir un meuble complet

        public bool IsLoadedWithVarnish { get; private set; }
        public float VarnishCharge { get; private set; } // 0..1

        private Vector3 _restLocalPos;
        private Quaternion _restLocalRot;
        private bool _hasRestPose;
        private float _dipAnimTimer;

        private void Awake()
        {
            if (bristlesRenderer == null)
            {
                Transform poils = FindDeepChild(transform, "Pinceau_Poils");
                if (poils != null) bristlesRenderer = poils.GetComponent<Renderer>();
            }
            if (bristlesRenderer != null && dryBristlesMaterial == null)
                dryBristlesMaterial = bristlesRenderer.sharedMaterial;
        }

        public void CaptureEquippedRestPose()
        {
            _restLocalPos = transform.localPosition;
            _restLocalRot = transform.localRotation;
            _hasRestPose = true;
        }

        /// <summary>
        /// Trempe le pinceau dans Pot_Vernis : la pointe prend la teinte ambree brillante.
        /// </summary>
        public void DipInVarnish(Material potVarnishMat = null)
        {
            if (potVarnishMat != null)
                wetVarnishMaterial = potVarnishMat;

            IsLoadedWithVarnish = true;
            VarnishCharge = 1.0f;
            _dipAnimTimer = 0.28f;

            if (bristlesRenderer != null && wetVarnishMaterial != null)
                bristlesRenderer.sharedMaterial = wetVarnishMaterial;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.55f);
        }

        /// <summary>
        /// Applique progressivement le vernis sur un meuble termine (FinishedFurniture).
        /// </summary>
        public bool ApplyVarnishContinuous(FinishedFurniture furniture, float dt)
        {
            if (!IsLoadedWithVarnish || furniture == null || furniture.isVarnished)
                return false;

            if (!_hasRestPose) CaptureEquippedRestPose();

            // Animation fluide de va-et-vient du pinceau
            float wave = Mathf.Sin(Time.time * 12f);
            transform.localPosition = _restLocalPos + new Vector3(wave * 0.045f, Mathf.Abs(wave) * 0.012f, 0.02f);
            transform.localRotation = _restLocalRot * Quaternion.Euler(wave * 10f, 0f, wave * 8f);

            bool completedNow = furniture.ApplyVarnishProgress(varnishRatePerSecond * dt);
            VarnishCharge = Mathf.Max(0f, VarnishCharge - dt * 0.25f);

            if (completedNow)
            {
                // Une fois le meuble completement verni, le pinceau se decharge proprement
                IsLoadedWithVarnish = false;
                VarnishCharge = 0f;
                if (bristlesRenderer != null && dryBristlesMaterial != null)
                    bristlesRenderer.sharedMaterial = dryBristlesMaterial;
                ResetBrushPose();
            }

            return completedNow;
        }

        public void ResetBrushPose()
        {
            if (_hasRestPose)
            {
                transform.localPosition = _restLocalPos;
                transform.localRotation = _restLocalRot;
            }
        }

        private void Update()
        {
            if (_dipAnimTimer > 0f && _hasRestPose)
            {
                _dipAnimTimer -= Time.deltaTime;
                float t = 1f - Mathf.Clamp01(_dipAnimTimer / 0.28f);
                float dip = Mathf.Sin(t * Mathf.PI);
                transform.localPosition = _restLocalPos + new Vector3(0f, -0.08f * dip, 0.04f * dip);
                transform.localRotation = _restLocalRot * Quaternion.Euler(35f * dip, 0f, 0f);
                if (_dipAnimTimer <= 0f)
                    ResetBrushPose();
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
