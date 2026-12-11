using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Caisse de sortie diegetique du Supermarche (Supermarche_Caisse_1..3).
    /// - Depose d'un article tenu en main OU d'un panier complet sur le tapis roulant (E).
    /// - Scan laser vert + bip sonore + liste des articles & total sur l'ecran tactile 3D.
    /// - Paiement reel sur le terminal TPE (E ou clic ecran) : debite le joueur, passe les
    ///   articles en isPaid = true et les transfere dans la zone d'ensachage inox.
    /// - Optimisation iPhone 16e : rafraichissement UI plafonne a 20 FPS uniquement a < 6.5 m.
    /// </summary>
    public class SupermarketCheckout : MonoBehaviour, IWorkshopMachineInteractable
    {
        public int checkoutIndex = 1;
        public Transform screenQuad;
        public Transform tpeTransform;

        private readonly List<SupermarketItem> _beltItems = new List<SupermarketItem>();
        private readonly List<SupermarketItem> _baggedItems = new List<SupermarketItem>();

        private Canvas _screenCanvas;
        private Text _headerText;
        private Text _listText;
        private Text _totalText;
        private Text _statusText;
        private Image _statusBg;
        private Button _payButton;

        private bool _dirtyUi = true;
        private float _uiTimer;
        private float _statusResetTimer;
        private string _statusMessage = "POSEZ VOS ARTICLES (E)";
        private Color _statusColor = new Color(0.11f, 0.42f, 0.24f, 1f);
        private Transform _playerTf;

        public int ScannedCount => _beltItems.Count;
        public int TotalEur
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _beltItems.Count; i++)
                    if (_beltItems[i] != null) sum += _beltItems[i].priceEur;
                return sum;
            }
        }

        private void Start()
        {
            BuildDiegeticScreen();
            AttachTpeProxy();
            RefreshScreenContent();
        }

        private void Update()
        {
            if (_statusResetTimer > 0f)
            {
                _statusResetTimer -= Time.deltaTime;
                if (_statusResetTimer <= 0f)
                {
                    _statusMessage = _beltItems.Count > 0 ? "TOUCHEZ LE TPE POUR PAYER" : "POSEZ VOS ARTICLES (E)";
                    _statusColor = new Color(0.11f, 0.42f, 0.24f, 1f);
                    _dirtyUi = true;
                }
            }

            if (_screenCanvas == null) return;

            if (_playerTf == null)
            {
                FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
                if (fps != null) _playerTf = fps.transform;
            }

            float distSq = _playerTf != null
                ? (_playerTf.position - transform.position).sqrMagnitude
                : 0f;

            bool near = distSq < 144f; // 12m (couvre les 3 caisses sans cout hors magasin)
            if (_screenCanvas.gameObject.activeSelf != near)
                _screenCanvas.gameObject.SetActive(near);

            if (!near) return;

            // Plafonnement strict a 20 FPS (0.05s) pour iPhone 16e
            _uiTimer += Time.deltaTime;
            if (_dirtyUi && _uiTimer >= 0.05f)
            {
                _uiTimer = 0f;
                _dirtyUi = false;
                RefreshScreenContent();
            }
        }

        private void AttachTpeProxy()
        {
            if (tpeTransform == null) return;
            BoxCollider bc = tpeTransform.GetComponent<BoxCollider>();
            if (bc == null)
            {
                bc = tpeTransform.gameObject.AddComponent<BoxCollider>();
                MeshFilter mf = tpeTransform.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    bc.center = mf.sharedMesh.bounds.center;
                    bc.size = mf.sharedMesh.bounds.size + new Vector3(0.08f, 0.08f, 0.08f);
                }
                else
                {
                    bc.size = new Vector3(0.22f, 0.18f, 0.24f);
                }
            }

            MachineButtonProxy proxy = tpeTransform.GetComponent<MachineButtonProxy>();
            if (proxy == null) proxy = tpeTransform.gameObject.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = this;
            proxy.actionTag = "pay_tpe";
        }

        private void BuildDiegeticScreen()
        {
            if (screenQuad == null) return;
            Renderer rend = screenQuad.GetComponent<Renderer>();
            if (rend == null) return;

            Bounds wb = rend.bounds;
            float w = 0.44f;
            float h = 0.30f;

            // Place le Canvas directement en enfant de la caisse, 8 mm devant la dalle vers le client (+transform.forward)
            GameObject go = new GameObject($"SuperCheckoutScreen_UI_{checkoutIndex}");
            go.transform.SetParent(transform, true);
            go.transform.position = wb.center + transform.forward * 0.012f;
            // Un Canvas Unity regarde vers son -Z local => LookRotation(-transform.forward) oriente l'ecran vers +transform.forward !
            go.transform.rotation = Quaternion.LookRotation(-transform.forward, transform.up);
            go.transform.localScale = new Vector3(w / 520f, h / 360f, 0.001f);

            _screenCanvas = go.AddComponent<Canvas>();
            _screenCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform crt = _screenCanvas.GetComponent<RectTransform>();
            crt.sizeDelta = new Vector2(520f, 360f);
            go.AddComponent<GraphicRaycaster>();

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Fond sombre OS caisse supermarche
            Image bg = go.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.11f, 0.15f, 1f);

            // Barre superieure verte
            GameObject topBar = CreatePanel(go.transform, "TopBar", new Vector2(0f, 148f), new Vector2(520f, 64f), new Color(0.08f, 0.48f, 0.25f, 1f));
            _headerText = CreateText(topBar.transform, font, $"SUPER MARCHE  |  CAISSE 0{checkoutIndex}", 22, TextAnchor.MiddleCenter, Color.white, Vector2.zero, new Vector2(500f, 52f));

            // Zone liste articles
            GameObject listBox = CreatePanel(go.transform, "ListBox", new Vector2(0f, 24f), new Vector2(492f, 168f), new Color(0.09f, 0.15f, 0.20f, 1f));
            _listText = CreateText(listBox.transform, font, "", 19, TextAnchor.UpperLeft, new Color(0.90f, 0.96f, 0.94f, 1f), new Vector2(0f, 0f), new Vector2(468f, 152f));

            // Bandeau Total + Bouton Payer
            GameObject totalBar = CreatePanel(go.transform, "TotalBar", new Vector2(-95f, -92f), new Vector2(298f, 52f), new Color(0.11f, 0.18f, 0.24f, 1f));
            _totalText = CreateText(totalBar.transform, font, "TOTAL : 0 EUR", 24, TextAnchor.MiddleLeft, new Color(1f, 0.85f, 0.25f, 1f), new Vector2(12f, 0f), new Vector2(276f, 44f));

            GameObject payGo = CreatePanel(go.transform, "PayBtn", new Vector2(150f, -92f), new Vector2(180f, 52f), new Color(0.92f, 0.46f, 0.08f, 1f));
            _payButton = payGo.AddComponent<Button>();
            _payButton.onClick.AddListener(() => TryProcessPayment());
            CreateText(payGo.transform, font, "PAYER (TPE)", 20, TextAnchor.MiddleCenter, Color.white, Vector2.zero, new Vector2(170f, 44f));

            // Barre statut inferieure
            GameObject stBar = CreatePanel(go.transform, "StatusBar", new Vector2(0f, -150f), new Vector2(492f, 44f), _statusColor);
            _statusBg = stBar.GetComponent<Image>();
            _statusText = CreateText(stBar.transform, font, _statusMessage, 19, TextAnchor.MiddleCenter, Color.white, Vector2.zero, new Vector2(472f, 38f));

            // Collider interaction sur l'ecran pour clic/E rapide
            BoxCollider sc = screenQuad.GetComponent<BoxCollider>();
            if (sc == null)
            {
                sc = screenQuad.gameObject.AddComponent<BoxCollider>();
                sc.center = Vector3.zero;
                sc.size = new Vector3(w, h, 0.06f);
            }
            MachineButtonProxy sProxy = screenQuad.GetComponent<MachineButtonProxy>();
            if (sProxy == null) sProxy = screenQuad.gameObject.AddComponent<MachineButtonProxy>();
            sProxy.targetMachine = this;
            sProxy.actionTag = "pay_tpe";
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = col;
            return go;
        }

        private static Text CreateText(Transform parent, Font font, string content, int fontSize, TextAnchor align, Color color, Vector2 pos, Vector2 size)
        {
            GameObject go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text txt = go.AddComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = align;
            txt.color = color;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            return txt;
        }

        public string GetActionLabel(WoodCraftPiece heldPiece, string actionTag)
        {
            if (actionTag == "pay_tpe")
            {
                return _beltItems.Count > 0
                    ? $"PAYER {TotalEur} EUR SUR TPE (E)"
                    : $"CAISSE 0{checkoutIndex} - POSEZ VOS ARTICLES D'ABORD";
            }

            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps != null && fps.HeldObject != null)
            {
                SupermarketItem heldItem = fps.HeldObject.GetComponent<SupermarketItem>();
                if (heldItem != null && !heldItem.isPaid)
                    return $"SCANNER {heldItem.itemName} ({heldItem.priceEur} EUR)";

                SupermarketBasket heldBasket = fps.HeldObject.GetComponent<SupermarketBasket>();
                if (heldBasket != null && heldBasket.items.Count > 0)
                    return $"VIDER PANIER SUR TAPIS ({heldBasket.items.Count} ART.)";
            }

            if (_beltItems.Count > 0)
                return $"PAYER {TotalEur} EUR ({_beltItems.Count} ART.)";

            return $"CAISSE 0{checkoutIndex} - DEPOSER ARTICLES (E)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldPiece, string actionTag)
        {
            if (player == null) return false;

            if (actionTag == "pay_tpe")
            {
                return TryProcessPayment();
            }

            // 1. Si le joueur tient un produit alimentaire non paye -> depose + scan sur tapis
            if (player.HeldObject != null)
            {
                SupermarketItem item = player.HeldObject.GetComponent<SupermarketItem>();
                if (item != null && !item.isPaid)
                {
                    player.ReleaseHeldObject();
                    AcceptAndScanItem(item);
                    return true;
                }

                // 2. Si le joueur tient un panier -> vide tous ses articles non payes sur le tapis + scan
                SupermarketBasket basket = player.HeldObject.GetComponent<SupermarketBasket>();
                if (basket != null && basket.items.Count > 0)
                {
                    List<SupermarketItem> unloaded = basket.UnloadAllItems();
                    int added = 0;
                    for (int i = 0; i < unloaded.Count; i++)
                    {
                        if (unloaded[i] != null && !unloaded[i].isPaid)
                        {
                            AcceptAndScanItem(unloaded[i]);
                            added++;
                        }
                    }
                    if (added > 0) return true;
                }
            }

            // 3. Mains libres devant la caisse avec articles scannes -> paiement rapide
            if (_beltItems.Count > 0)
            {
                return TryProcessPayment();
            }

            _statusMessage = "TENEZ UN ARTICLE OU PANIER (E)";
            _statusColor = new Color(0.16f, 0.36f, 0.56f, 1f);
            _statusResetTimer = 2.5f;
            _dirtyUi = true;
            return true;
        }

        public void AcceptAndScanItem(SupermarketItem item)
        {
            if (item == null || _beltItems.Contains(item)) return;

            item.NotifyTakenFromShelf();
            item.isScanned = true;
            item.isOnBelt = true;
            item.currentCheckout = this;
            _beltItems.Add(item);

            if (item.Rb != null)
            {
                item.Rb.isKinematic = true;
                item.Rb.useGravity = false;
            }

            // Positionne proprement sur le tapis roulant (local Blender Y=-0.46 => Unity local Z=+0.46, Y=0.96)
            int idx = _beltItems.Count - 1;
            int col = idx % 2;
            int row = idx / 2;
            Vector3 localSlot = new Vector3(
                (col == 0 ? -0.13f : 0.13f),
                1.00f,
                0.88f - (row % 5) * 0.24f);

            item.transform.SetParent(transform, false);
            item.transform.localPosition = localSlot;
            item.transform.localRotation = Quaternion.identity;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position + Vector3.up, 0.7f);
            _statusMessage = $"SCANNE : {item.itemName.ToUpper()} ({item.priceEur} EUR)";
            _statusColor = new Color(0.10f, 0.52f, 0.30f, 1f);
            _statusResetTimer = 2.5f;
            _dirtyUi = true;
        }

        public void RemoveItemFromBelt(SupermarketItem item)
        {
            if (_beltItems.Remove(item))
            {
                item.isOnBelt = false;
                item.isScanned = false;
                item.currentCheckout = null;
                _dirtyUi = true;
            }
            _baggedItems.Remove(item);
        }

        public bool TryProcessPayment()
        {
            if (_beltItems.Count == 0)
            {
                _statusMessage = "AUCUN ARTICLE A PAYER";
                _statusColor = new Color(0.45f, 0.36f, 0.12f, 1f);
                _statusResetTimer = 2.0f;
                _dirtyUi = true;
                return false;
            }

            int total = TotalEur;
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null || !career.TrySpendCardOrCash(total))
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position + Vector3.up, 0.75f);
                _statusMessage = $"PAIEMENT REFUSE ({total} EUR)";
                _statusColor = new Color(0.72f, 0.14f, 0.14f, 1f);
                _statusResetTimer = 3.0f;
                _dirtyUi = true;
                return false;
            }

            career.RecordBankTransaction($"-{total} EUR Supermarche ({_beltItems.Count} art.)");
            career.SaveCareerToPrefs();

            // Passe tous les articles en isPaid = true et les place en zone d'ensachage inox (Blender +Y = Unity -Z!)
            for (int i = 0; i < _beltItems.Count; i++)
            {
                SupermarketItem it = _beltItems[i];
                if (it == null) continue;
                it.isPaid = true;
                it.isOnBelt = false;
                it.currentCheckout = null;
                int bi = _baggedItems.Count;
                _baggedItems.Add(it);

                int c = bi % 3;
                int r = (bi / 3) % 3;
                it.transform.SetParent(transform, false);
                it.transform.localPosition = new Vector3(
                    -0.22f + c * 0.22f,
                    1.00f,
                    -0.78f - r * 0.18f);
                it.transform.localRotation = Quaternion.identity;
            }
            _beltItems.Clear();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position + Vector3.up, 0.75f);
            _statusMessage = $"PAYE {total} EUR ! RECUPEREZ VOS ARTICLES";
            _statusColor = new Color(0.08f, 0.62f, 0.28f, 1f);
            _statusResetTimer = 4.0f;
            _dirtyUi = true;
            return true;
        }

        public void RefreshScreenNow()
        {
            if (_screenCanvas != null && !_screenCanvas.gameObject.activeSelf)
                _screenCanvas.gameObject.SetActive(true);
            _dirtyUi = false;
            RefreshScreenContent();
        }

        private void RefreshScreenContent()
        {
            if (_listText == null || _totalText == null || _statusText == null) return;

            int solde = CareerProgressionManager.Instance != null
                ? CareerProgressionManager.Instance.cash + CareerProgressionManager.Instance.bankBalance
                : 0;
            if (_headerText != null)
                _headerText.text = $"CAISSE 0{checkoutIndex}   |   SOLDE : {solde} EUR";

            if (_beltItems.Count == 0)
            {
                _listText.text = "  Bienvenue au Super Marche du Village !\n\n  1. Prenez vos produits en rayon (E)\n  2. Posez-les sur le tapis (E)\n  3. Reglez sur le TPE (E)\n  4. Mangez avec E pour +NRJ & Boost Atelier !";
            }
            else
            {
                StringBuilder sb = new StringBuilder();
                int start = Mathf.Max(0, _beltItems.Count - 6);
                for (int i = start; i < _beltItems.Count; i++)
                {
                    SupermarketItem it = _beltItems[i];
                    if (it == null) continue;
                    sb.AppendLine($"  - {it.itemName,-22} {it.priceEur,3} EUR");
                }
                if (start > 0) sb.Insert(0, $"  (+{start} autre(s) article(s)...)\n");
                _listText.text = sb.ToString();
            }

            _totalText.text = $"TOTAL : {TotalEur} EUR";
            _statusText.text = _statusMessage;
            if (_statusBg != null) _statusBg.color = _statusColor;
        }
    }
}
