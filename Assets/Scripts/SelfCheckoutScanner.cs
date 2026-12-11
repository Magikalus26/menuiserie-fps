using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Scanner laser physique d'une caisse automatique (Caisse_Scanner_Vitre).
    /// Permet le scan reel un par un :
    /// - Methode 1 (En main) : viser la vitre laser avec E / tap iPhone, ou approcher physiquement l'objet de la zone laser.
    /// - Methode 2 (Plateau de depose / Chariot) : poser un article sur Caisse_Plateau_Scan puis cliquer "Scanner l'article pose" ou scanner devant la vitre.
    /// Flash vert laser via MaterialPropertyBlock (SRP Batcher / GPU Instancing safe) + bip sonore + isScanned = true.
    /// </summary>
    public class SelfCheckoutScanner : MonoBehaviour, IWorkshopMachineInteractable
    {
        public SelfCheckoutOS checkoutOS;
        public Renderer laserGlassRenderer;
        public Transform depositTrayPoint;
        public float proximityScanRadius = 0.36f;
        public float trayScanRadius = 0.52f;
        public float cartScanRadius = 2.25f;

        private MaterialPropertyBlock _laserMpb;
        private float _greenFlashTimer;
        private float _redErrorTimer;
        private float _proximityPollTimer;
        private FPSInteractionController _player;

        private static readonly Color LaserStandbyRed = new Color(0.88f, 0.12f, 0.10f);
        private static readonly Color LaserScanGreen  = new Color(0.10f, 0.98f, 0.36f);
        private static readonly Color LaserErrorRed   = new Color(1.00f, 0.04f, 0.04f);

        private void Awake()
        {
            _laserMpb = new MaterialPropertyBlock();
            if (laserGlassRenderer == null)
                laserGlassRenderer = GetComponent<Renderer>();
        }

        private void Start()
        {
            _player = Object.FindAnyObjectByType<FPSInteractionController>();
            ApplyLaserColor(LaserStandbyRed, 0.65f);
        }

        private void Update()
        {
            if (_greenFlashTimer > 0f)
            {
                _greenFlashTimer -= Time.deltaTime;
                ApplyLaserColor(LaserScanGreen, 2.6f);
            }
            else if (_redErrorTimer > 0f)
            {
                _redErrorTimer -= Time.deltaTime;
                ApplyLaserColor(LaserErrorRed, 2.4f);
            }
            else
            {
                ApplyLaserColor(LaserStandbyRed, 0.55f);
            }

            // Detection de proximite legere (10 Hz, uniquement si le joueur est a moins de 3.8 m -> 60 FPS iPhone 16e!)
            _proximityPollTimer -= Time.deltaTime;
            if (_proximityPollTimer > 0f) return;
            _proximityPollTimer = 0.10f;

            if (_player == null)
                _player = Object.FindAnyObjectByType<FPSInteractionController>();
            if (_player == null || checkoutOS == null) return;

            if ((_player.transform.position - transform.position).sqrMagnitude > 3.8f * 3.8f)
                return;

            // Ne declenche pas de scan pendant un traitement TPE ou un ticket valide
            if (checkoutOS.CurrentState == CheckoutOSState.TRAITEMENT_TPE
                || checkoutOS.CurrentState == CheckoutOSState.TICKET_VALIDE)
                return;

            // Methode 1b : l'objet tenu en main passe physiquement dans le faisceau laser au-dessus de la vitre
            if (_player.HeldRigidbody != null)
            {
                BricoMerchandiseItem held = _player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (IsScannable(held))
                {
                    float d = Vector3.Distance(held.transform.position, transform.position);
                    if (d <= proximityScanRadius)
                    {
                        TryScanItem(held);
                    }
                }
            }
        }

        public bool IsScannable(BricoMerchandiseItem item)
        {
            if (item == null || item.isPaid || item.isScanned) return false;
            StoreProductItem sp = item as StoreProductItem;
            if (sp != null && sp.isOnShelf) return false;
            return true;
        }

        public bool TryScanItem(BricoMerchandiseItem item)
        {
            if (checkoutOS == null || !IsScannable(item))
                return false;

            if (checkoutOS.CurrentState == CheckoutOSState.TRAITEMENT_TPE
                || checkoutOS.CurrentState == CheckoutOSState.TICKET_VALIDE)
                return false;

            item.isScanned = true;
            item.ScannedByCheckout = checkoutOS;
            item.RefreshBadge();

            _greenFlashTimer = 0.42f;
            ApplyLaserColor(LaserScanGreen, 2.8f);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.ScannerBeepClip, transform.position, 0.80f);

            checkoutOS.RegisterScannedItem(item);
            return true;
        }

        /// <summary>
        /// Scanne le prochain article non scanne pose sur Caisse_Plateau_Scan ou present dans le chariot proche.
        /// Appele par le bouton OS "Scanner l'article pose" ou en appuyant sur E devant la vitre mains libres.
        /// </summary>
        public bool ScanNextTrayOrCartItem()
        {
            BricoMerchandiseItem candidate = FindNextTrayItem();
            if (candidate == null)
                candidate = FindNextNearbyCartItem();

            if (candidate != null)
                return TryScanItem(candidate);

            _redErrorTimer = 0.35f;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
            checkoutOS?.SetTransientFeedback("Posez un article sur le plateau ou passez-le devant le laser.");
            return false;
        }

        public int CountUnscannedTrayOrCartItems()
        {
            int count = 0;
            Vector3 trayPos = depositTrayPoint != null ? depositTrayPoint.position : transform.position;
            float traySq = trayScanRadius * trayScanRadius;
            float cartSq = cartScanRadius * cartScanRadius;

            for (int i = 0; i < BricoMerchandiseItem.ActiveItems.Count; i++)
            {
                BricoMerchandiseItem item = BricoMerchandiseItem.ActiveItems[i];
                if (!IsScannable(item)) continue;

                if (item.IsInCart)
                {
                    if ((item.transform.position - transform.position).sqrMagnitude <= cartSq)
                        count++;
                }
                else if ((item.transform.position - trayPos).sqrMagnitude <= traySq)
                {
                    count++;
                }
            }
            return count;
        }

        private BricoMerchandiseItem FindNextTrayItem()
        {
            Vector3 trayPos = depositTrayPoint != null ? depositTrayPoint.position : transform.position;
            float bestSq = trayScanRadius * trayScanRadius;
            BricoMerchandiseItem best = null;

            for (int i = 0; i < BricoMerchandiseItem.ActiveItems.Count; i++)
            {
                BricoMerchandiseItem item = BricoMerchandiseItem.ActiveItems[i];
                if (!IsScannable(item) || item.IsInCart) continue;
                float sq = (item.transform.position - trayPos).sqrMagnitude;
                if (sq <= bestSq)
                {
                    bestSq = sq;
                    best = item;
                }
            }
            return best;
        }

        private BricoMerchandiseItem FindNextNearbyCartItem()
        {
            float maxSq = cartScanRadius * cartScanRadius;
            for (int i = 0; i < BricoMerchandiseItem.ActiveItems.Count; i++)
            {
                BricoMerchandiseItem item = BricoMerchandiseItem.ActiveItems[i];
                if (!IsScannable(item) || !item.IsInCart) continue;
                if ((item.transform.position - transform.position).sqrMagnitude <= maxSq)
                    return item;
            }
            return null;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FPSInteractionController player = _player != null ? _player : Object.FindAnyObjectByType<FPSInteractionController>();
            if (player != null && player.HeldRigidbody != null)
            {
                BricoMerchandiseItem held = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (held != null)
                {
                    if (held.isPaid) return $"{held.displayName} (DEJA PAYE)";
                    if (held.isScanned) return $"{held.displayName} (DEJA SCANNE)";
                    return $"SCANNER {held.displayName} ({held.price} EUR) [E]";
                }
            }

            int waiting = CountUnscannedTrayOrCartItems();
            if (waiting > 0)
                return $"SCANNER ARTICLE POSE / CHARIOT ({waiting}) [E]";

            return "SCANNER LASER (APPROCHEZ UN ARTICLE) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;
            _player = player;

            // 1. Article tenu en main -> scan laser immediat!
            if (player.HeldRigidbody != null)
            {
                BricoMerchandiseItem held = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (held != null)
                {
                    if (held.isPaid || held.isScanned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
                        return true;
                    }
                    return TryScanItem(held);
                }
            }

            // 2. Chariot pousse ou articles poses sur le plateau de depose -> scan un par un!
            return ScanNextTrayOrCartItem();
        }

        private void ApplyLaserColor(Color col, float emission)
        {
            if (laserGlassRenderer == null || _laserMpb == null) return;
            laserGlassRenderer.GetPropertyBlock(_laserMpb);
            _laserMpb.SetColor("_BaseColor", col);
            _laserMpb.SetColor("_EmissionColor", col * emission);
            laserGlassRenderer.SetPropertyBlock(_laserMpb);
        }
    }
}
