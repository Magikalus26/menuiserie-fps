using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Caisse automatique diegetique (Caisse_Auto_1 a 5) dans Magasin_Brico_Grand.
    /// Scanne automatiquement les articles tenus, poses sur Caisse_Plateau_Scan ou presents dans le Chariot,
    /// affiche le ticket + boutons Payer Carte / Payer Especes sur Caisse_Ecran_UI (World Space Canvas),
    /// emet un bip scanner et pilote le voyant mat Caisse_Voyant_Etat (vert libre, bleu en cours, rouge alerte).
    /// </summary>
    public class SelfCheckoutMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public int checkoutNumber = 1;
        public BricoStoreManager storeManager;
        public Transform scanTrayPoint;
        public Transform screenMount;
        public Renderer statusLampRenderer;
        public float scanRadius = 2.15f;

        private readonly List<BricoMerchandiseItem> _scannedItems = new List<BricoMerchandiseItem>();
        private readonly HashSet<BricoMerchandiseItem> _beepedItems = new HashSet<BricoMerchandiseItem>();
        private MaterialPropertyBlock _lampMpb;

        private Text _screenHeaderText;
        private Text _screenItemsText;
        private Text _screenTotalText;
        private Text _screenStatusText;

        private float _alertFlashTimer;
        private float _paidFlashTimer;
        private float _scanTickTimer;
        private int _currentTotal;

        private static readonly Color LampGreen = new Color(0.14f, 0.88f, 0.34f);
        private static readonly Color LampBlue  = new Color(0.14f, 0.56f, 0.98f);
        private static readonly Color LampRed   = new Color(0.96f, 0.16f, 0.14f);

        private void Start()
        {
            _lampMpb = new MaterialPropertyBlock();
            BuildDiegeticScreenUI();
            SetLampColor(LampGreen);
        }

        private void Update()
        {
            if (_alertFlashTimer > 0f) _alertFlashTimer -= Time.deltaTime;
            if (_paidFlashTimer > 0f) _paidFlashTimer -= Time.deltaTime;

            // Scan leger 5x/sec (zero impact FPS sur iPhone 16e!)
            _scanTickTimer -= Time.deltaTime;
            if (_scanTickTimer <= 0f)
            {
                _scanTickTimer = 0.20f;
                RefreshScannedItems();
            }

            if (_alertFlashTimer > 0f)
            {
                bool blink = Mathf.FloorToInt(Time.time * 8f) % 2 == 0;
                SetLampColor(blink ? LampRed : new Color(0.3f, 0.05f, 0.05f));
            }
            else if (_paidFlashTimer > 0f)
            {
                SetLampColor(LampGreen);
            }
            else if (_scannedItems.Count > 0)
            {
                SetLampColor(LampBlue);
            }
            else
            {
                SetLampColor(LampGreen);
            }
        }

        private void RefreshScannedItems()
        {
            _scannedItems.Clear();
            _currentTotal = 0;

            Vector3 scanOrigin = scanTrayPoint != null ? scanTrayPoint.position : transform.position;
            bool newlyBeeped = false;

            for (int i = 0; i < BricoMerchandiseItem.ActiveItems.Count; i++)
            {
                BricoMerchandiseItem item = BricoMerchandiseItem.ActiveItems[i];
                if (item == null || item.isPaid) continue;

                float dist = Vector3.Distance(item.transform.position, scanOrigin);
                if (dist <= scanRadius)
                {
                    _scannedItems.Add(item);
                    _currentTotal += item.price;

                    if (_beepedItems.Add(item))
                        newlyBeeped = true;
                }
            }

            if (newlyBeeped)
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.ScannerBeepClip, scanOrigin, 0.72f);

            UpdateScreenText();
        }

        private void UpdateScreenText()
        {
            if (_screenItemsText == null) return;

            if (_paidFlashTimer > 0f && _scannedItems.Count == 0)
            {
                _screenItemsText.text = "PAIEMENT ACCEPTE !\nMerci pour votre visite.\nPortiques de sortie deverrouilles.";
                _screenTotalText.text = "TOTAL : 0 EUR";
                _screenStatusText.text = "STATUT : PAYE (VERT)";
                _screenStatusText.color = LampGreen;
                return;
            }

            if (_scannedItems.Count == 0)
            {
                _screenItemsText.text = "Approchez un article\nou garez votre chariot\nsur la zone de scan.";
                _screenTotalText.text = "TOTAL : 0 EUR";
                _screenStatusText.text = "CAISSE LIBRE";
                _screenStatusText.color = LampGreen;
                return;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int maxShow = Mathf.Min(_scannedItems.Count, 5);
            for (int i = 0; i < maxShow; i++)
                sb.AppendLine($"• {_scannedItems[i].displayName} — {_scannedItems[i].price} €");
            if (_scannedItems.Count > maxShow)
                sb.AppendLine($"  (+{_scannedItems.Count - maxShow} autres articles)");

            _screenItemsText.text = sb.ToString();
            _screenTotalText.text = $"TOTAL : {_currentTotal} EUR";

            if (_alertFlashTimer > 0f)
            {
                _screenStatusText.text = "FONDS INSUFFISANTS !";
                _screenStatusText.color = LampRed;
            }
            else
            {
                _screenStatusText.text = "APPUYEZ [E] SUR TPE / ECRAN POUR PAYER";
                _screenStatusText.color = new Color(0.45f, 0.85f, 1.0f);
            }
        }

        public bool TryPay(bool useCard)
        {
            RefreshScannedItems();
            if (_scannedItems.Count == 0)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
                return true;
            }

            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null) return false;

            bool paid = useCard ? career.TrySpendCardOrCash(_currentTotal) : career.TrySpendCash(_currentTotal);
            if (!paid)
            {
                _alertFlashTimer = 2.2f;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.85f);
                UpdateScreenText();
                return true;
            }

            for (int i = 0; i < _scannedItems.Count; i++)
                _scannedItems[i].MarkPaid(storeManager);

            _scannedItems.Clear();
            _currentTotal = 0;
            _paidFlashTimer = 3.2f;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.9f);
            UpdateScreenText();
            return true;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FPSInteractionController player = Object.FindAnyObjectByType<FPSInteractionController>();
            if (actionTag == "tray" && player != null && player.HeldRigidbody != null
                && player.HeldRigidbody.GetComponent<BricoMerchandiseItem>() != null)
            {
                return $"POSER ARTICLE SUR PLATEAU SCAN #{checkoutNumber} [E]";
            }

            RefreshScannedItems();
            if (_scannedItems.Count == 0)
                return $"CAISSE AUTO #{checkoutNumber} (LIBRE)";
            if (actionTag == "tpe")
                return $"PAYER CARTE SANS CONTACT ({_currentTotal} EUR) [E]";
            return $"PAYER CAISSE #{checkoutNumber} ({_currentTotal} EUR) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            // Poser proprement l'article tenu en main sur le plateau de scan de la caisse avec E (ou A)
            if (actionTag == "tray" && player != null && player.HeldRigidbody != null)
            {
                BricoMerchandiseItem heldMerch = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (heldMerch != null)
                {
                    player.ReleaseHeldObject();
                    Vector3 dropPos = (scanTrayPoint != null ? scanTrayPoint.position : transform.position)
                        + new Vector3(Random.Range(-0.12f, 0.12f), 0.14f, Random.Range(-0.12f, 0.12f));
                    heldMerch.transform.position = dropPos;
                    if (heldMerch.Rb != null)
                    {
                        heldMerch.Rb.linearVelocity = Vector3.zero;
                        heldMerch.Rb.angularVelocity = Vector3.zero;
                    }
                    RefreshScannedItems();
                    return true;
                }
            }

            bool useCard = actionTag == "tpe" || actionTag == "card" || actionTag == "default";
            return TryPay(useCard);
        }

        private void SetLampColor(Color c)
        {
            if (statusLampRenderer == null || _lampMpb == null) return;
            statusLampRenderer.GetPropertyBlock(_lampMpb);
            _lampMpb.SetColor("_BaseColor", c);
            _lampMpb.SetColor("_EmissionColor", c * 1.4f);
            statusLampRenderer.SetPropertyBlock(_lampMpb);
        }

        private void BuildDiegeticScreenUI()
        {
            Transform host = screenMount != null ? screenMount : transform;

            GameObject canvasGo = new GameObject($"CaisseUI_{checkoutNumber}");
            canvasGo.transform.SetParent(host, false);
            // Positionne plaque sur la face avant de Caisse_Ecran_UI
            canvasGo.transform.localPosition = new Vector3(0f, 0f, -0.022f);
            canvasGo.transform.localRotation = Quaternion.Euler(-18f, 0f, 0f);
            canvasGo.transform.localScale = Vector3.one * 0.0012f;

            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            RectTransform rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(360f, 260f);

            Image bg = canvasGo.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.11f, 0.16f, 0.96f);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _screenHeaderText = CreateUiText(canvasGo.transform, font, $"BRICO CAISSE AUTO #{checkoutNumber}", 22, FontStyle.Bold,
                new Color(0.98f, 0.78f, 0.12f), new Vector2(0f, 102f), new Vector2(340f, 36f));

            _screenItemsText = CreateUiText(canvasGo.transform, font, "", 16, FontStyle.Normal,
                new Color(0.92f, 0.95f, 0.98f), new Vector2(0f, 14f), new Vector2(334f, 128f));
            _screenItemsText.alignment = TextAnchor.UpperLeft;

            _screenTotalText = CreateUiText(canvasGo.transform, font, "TOTAL : 0 EUR", 22, FontStyle.Bold,
                Color.white, new Vector2(0f, -68f), new Vector2(340f, 34f));

            _screenStatusText = CreateUiText(canvasGo.transform, font, "CAISSE LIBRE", 15, FontStyle.Bold,
                LampGreen, new Vector2(0f, -104f), new Vector2(340f, 32f));

            UpdateScreenText();
        }

        private static Text CreateUiText(Transform parent, Font font, string content, int size, FontStyle style, Color color, Vector2 pos, Vector2 sz)
        {
            GameObject go = new GameObject("Txt");
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = sz;
            Text t = go.AddComponent<Text>();
            t.font = font;
            t.text = content;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleCenter;
            return t;
        }
    }
}
