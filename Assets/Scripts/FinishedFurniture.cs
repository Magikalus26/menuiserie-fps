using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Marqueur de meuble termine (Tabouret, Table Basse Sculptee, Commode Massive).
    /// Supporte la finition progressive au vernis (Pinceau_Finition + Pot_Vernis) :
    /// passe a l'etat "Verni" avec un rendu satine plus riche et augmente le prix de vente de +50 %.
    /// </summary>
    public class FinishedFurniture : MonoBehaviour
    {
        public string furnitureName = "Tabouret_Termine";
        public int saleValue = 120;
        public bool isDelivered;

        [Header("Finition au Vernis & Qualite metier")]
        public WoodState finishState = WoodState.Ponce;
        public float qualityMultiplier = 1.0f;
        public bool wasSandedBeforeVarnish;
        [Range(0f, 1f)] public float varnishProgress;
        public bool isVarnished;

        private int _unvarnishedSaleValue;
        private bool _basePriceCaptured;
        private MaterialPropertyBlock _mpb;

        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        /// <summary>
        /// Fait progresser le vernissage (0 -> 1) via MaterialPropertyBlock (conserve SRP Batcher & GPU Instancing).
        /// Retourne true a l'instant ou la finition "Verni" est terminee (+50 % sur saleValue).
        /// </summary>
        public bool ApplyVarnishProgress(float delta)
        {
            if (isVarnished) return false;

            if (!_basePriceCaptured)
            {
                _unvarnishedSaleValue = saleValue;
                _basePriceCaptured = true;
            }

            varnishProgress = Mathf.Clamp01(varnishProgress + delta);
            ApplyVarnishVisual(varnishProgress);

            if (varnishProgress >= 1f)
            {
                isVarnished = true;
                finishState = WoodState.Verni;
                // Regle metier : le vernis ne donne son bonus maximal (+50 %) que si le meuble a ete ponce avant !
                float varnishBonus = wasSandedBeforeVarnish ? 1.50f : 1.15f;
                saleValue = Mathf.RoundToInt(_unvarnishedSaleValue * varnishBonus);
                qualityMultiplier *= varnishBonus;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.9f);
                return true;
            }

            return false;
        }

        private void ApplyVarnishVisual(float progress)
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();

            MeshRenderer[] renderers = GetComponentsInChildren<MeshRenderer>(false);
            float smoothness = Mathf.Lerp(0.42f, 0.78f, progress);
            // Subtile profondeur ambree satinee sans transparence couteuse ni duplication de materiau
            Color warmSheen = new Color(0.11f, 0.055f, 0.01f, 1f) * progress;

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null || !mr.enabled) continue;
                mr.GetPropertyBlock(_mpb);
                _mpb.SetFloat(SmoothnessId, smoothness);
                _mpb.SetColor(EmissionColorId, warmSheen);
                mr.SetPropertyBlock(_mpb);
            }
        }
    }
}
