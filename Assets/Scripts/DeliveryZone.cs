using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Zone de livraison diegetique avec compteur physique 3D.
    /// Lorsqu'un Tabouret_Termine y est depose, encaisse la vente et met a jour
    /// l'afficheur physique dans le monde (aucun HUD 2D).
    /// </summary>
    public class DeliveryZone : MonoBehaviour
    {
        [Header("Affichage physique 3D")]
        public TextMesh counterTextMesh;
        public Renderer statusLightRenderer;
        public Transform counterBoardTransform;

        public int TotalMoneyEarned { get; private set; }
        public int DeliveredCount { get; private set; }

        private Vector3 _boardRestScale = Vector3.one;
        private float _pulseTimer;

        private void Start()
        {
            if (counterBoardTransform != null)
                _boardRestScale = counterBoardTransform.localScale;
            UpdateCounterDisplay();
        }

        private void Update()
        {
            if (_pulseTimer > 0f && counterBoardTransform != null)
            {
                _pulseTimer -= Time.deltaTime;
                float s = 1f + Mathf.Sin(Mathf.Clamp01(_pulseTimer / 0.4f) * Mathf.PI) * 0.10f;
                counterBoardTransform.localScale = _boardRestScale * s;
                if (_pulseTimer <= 0f)
                    counterBoardTransform.localScale = _boardRestScale;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            FinishedFurniture furniture = other.GetComponentInParent<FinishedFurniture>();
            if (furniture == null || furniture.isDelivered) return;

            DeliverFurniture(furniture);
        }

        private bool _lastWasVarnished;

        public void DeliverFurniture(FinishedFurniture furniture)
        {
            if (furniture == null || furniture.isDelivered) return;

            // Si une commande villageoise correspond, on la valide avec sa recompense majoree (+40 %) !
            if (VillageOrderBoard.Instance != null && VillageOrderBoard.Instance.TryFulfillWithFurniture(furniture))
            {
                DeliveredCount += 1;
                _pulseTimer = 0.4f;
                UpdateCounterDisplay();
                return;
            }

            furniture.isDelivered = true;

            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps != null)
                fps.ReleaseIfHolding(furniture.gameObject);

            TotalMoneyEarned += furniture.saleValue;
            DeliveredCount += 1;
            CareerProgressionManager.Instance?.AddCash(furniture.saleValue, countAsFurnitureSale: true);
            _lastWasVarnished = furniture.isVarnished;
            _pulseTimer = 0.4f;

            UpdateCounterDisplay();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 1.0f);

            if (statusLightRenderer != null)
            {
                Material mat = statusLightRenderer.material;
                mat.SetColor("_BaseColor", new Color(0.15f, 0.95f, 0.35f, 1f));
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", new Color(0.15f, 0.95f, 0.35f, 1f) * 2.2f);
            }

            // Retire le meuble livre apres un court delai pour garder la palette prete pour le suivant
            Destroy(furniture.gameObject, 1.2f);
        }

        private void UpdateCounterDisplay()
        {
            if (counterTextMesh != null)
            {
                string bonusTag = _lastWasVarnished ? " (VERNI +50%)" : "";
                counterTextMesh.text = $"CAISSE ATELIER\n{TotalMoneyEarned} EUR{bonusTag}\nLIVRES : {DeliveredCount}";
            }
        }
    }
}
