using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Imprimante / Traceur de plans d'architecte diegetique (Atelier_Imprimante_Plans) :
    /// - Selection d'un des 10 meubles sur l'ecran tactile (Imprimante_Ecran_UI) ou boutons physiques
    ///   (Imprimante_Btn_Prev, Imprimante_Btn_Next, Imprimante_Btn_Imprimer).
    /// - Impression physique animee d'une feuille/rouleau Plan_Meuble_Physique sortant de la fente,
    ///   saisissable en main (E) et posable sur Atelier_Pupitre_Plan (E).
    /// - Optimisation 60 FPS iPhone 16e : UI mise a jour UNIQUEMENT sur clic, zero Update inutile.
    /// </summary>
    public class BlueprintPrinterMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static BlueprintPrinterMachine Instance { get; private set; }

        [Header("References 3D (auto-decouvertes depuis le FBX)")]
        public Transform screenQuad;
        public Transform outputSlot;
        public Transform paperRoll;
        public Transform btnPrev;
        public Transform btnNext;
        public Transform btnPrint;
        public GameObject blueprintSheetPrefab;

        public int SelectedIndex { get; private set; }
        public bool IsPrinting { get; private set; }
        public BlueprintSheetItem LastPrintedSheet { get; private set; }

        private Text _uiTitle;
        private Text _uiSpecs;
        private Text _uiStatus;
        private float _printTimer;
        private BlueprintSheetItem _emergingSheet;
        private Vector3 _emergeStartPos;
        private Vector3 _emergeEndPos;
        private Font _font;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            if (screenQuad == null) screenQuad = FindDeep(transform, "Imprimante_Ecran_UI");
            if (outputSlot == null) outputSlot = FindDeep(transform, "Imprimante_Fente_Sortie");
            if (paperRoll == null)  paperRoll  = FindDeep(transform, "Imprimante_Rouleau_Papier");
            if (btnPrev == null)    btnPrev    = FindDeep(transform, "Imprimante_Btn_Prev");
            if (btnNext == null)    btnNext    = FindDeep(transform, "Imprimante_Btn_Next");
            if (btnPrint == null)   btnPrint   = FindDeep(transform, "Imprimante_Btn_Imprimer");

            BindButton(btnPrev,  "prev");
            BindButton(btnNext,  "next");
            BindButton(btnPrint, "print");
            BindButton(screenQuad, "next");

            BuildScreenUI();
            RefreshScreenUI("Pret — Choisissez un meuble");
            enabled = false; // Zero Update tant qu'on n'imprime pas!
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FurnitureBlueprintDef def = FurnitureCatalog.GetByIndex(SelectedIndex);
            if (IsPrinting) return "IMPRESSION DU PLAN EN COURS...";
            if (actionTag == "prev")  return $"PLAN PRECEDENT ({def.DisplayName}) [E]";
            if (actionTag == "next")  return $"PLAN SUIVANT ({def.DisplayName}) [E]";
            if (actionTag == "print") return $"IMPRIMER PLAN : {def.DisplayName.ToUpperInvariant()} [E]";
            return $"IMPRIMER PLAN : {def.DisplayName.ToUpperInvariant()} [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsPrinting) return true;

            if (actionTag == "prev")
            {
                SelectIndex(SelectedIndex - 1);
                return true;
            }
            if (actionTag == "next")
            {
                SelectIndex(SelectedIndex + 1);
                return true;
            }

            // Par defaut ou bouton vert : imprime le plan physique!
            PrintCurrentPlan();
            return true;
        }

        public void SelectIndex(int newIdx)
        {
            int len = FurnitureCatalog.All.Length;
            SelectedIndex = ((newIdx % len) + len) % len;
            RefreshScreenUI("Plan selectionne — Appuyez IMPRIMER");
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
        }

        public BlueprintSheetItem PrintCurrentPlan(bool instant = false)
        {
            if (IsPrinting) return LastPrintedSheet;

            // Nettoie une ancienne feuille encore posee dans le bac de sortie si jamais non ramasse
            if (LastPrintedSheet != null && !LastPrintedSheet.isMountedOnLectern)
            {
                Vector3 slotPos = outputSlot != null ? outputSlot.position : transform.TransformPoint(new Vector3(-0.04f, 0.81f, 0.25f));
                if (Vector3.Distance(LastPrintedSheet.transform.position, slotPos) < 0.60f)
                    Destroy(LastPrintedSheet.gameObject);
            }

            Vector3 startPos;
            MeshFilter slotMf = outputSlot != null ? outputSlot.GetComponent<MeshFilter>() : null;
            if (slotMf != null && slotMf.sharedMesh != null)
                startPos = outputSlot.TransformPoint(slotMf.sharedMesh.bounds.center);
            else
                startPos = transform.TransformPoint(new Vector3(-0.04f, 0.81f, 0.25f));
            Vector3 endPos = startPos + transform.forward * 0.26f + Vector3.up * 0.02f;

            GameObject sheetGo;
            if (blueprintSheetPrefab != null)
            {
                sheetGo = Instantiate(blueprintSheetPrefab, instant ? endPos : startPos, transform.rotation);
            }
            else
            {
                sheetGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sheetGo.transform.SetPositionAndRotation(instant ? endPos : startPos, transform.rotation);
                sheetGo.transform.localScale = new Vector3(0.44f, 0.012f, 0.32f);
                Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (s != null)
                {
                    Material m = new Material(s) { enableInstancing = true };
                    m.SetColor("_BaseColor", new Color(0.10f, 0.34f, 0.68f, 1f));
                    sheetGo.GetComponent<Renderer>().sharedMaterial = m;
                }
            }

            if (sheetGo.GetComponent<Collider>() == null)
            {
                BoxCollider bc = sheetGo.AddComponent<BoxCollider>();
                bc.size = new Vector3(0.46f, 0.06f, 0.34f);
            }
            Rigidbody rb = sheetGo.GetComponent<Rigidbody>();
            if (rb == null) rb = sheetGo.AddComponent<Rigidbody>();
            rb.mass = 0.25f;
            rb.isKinematic = true;
            rb.useGravity = false;

            BlueprintSheetItem item = sheetGo.GetComponent<BlueprintSheetItem>();
            if (item == null) item = sheetGo.AddComponent<BlueprintSheetItem>();
            item.InitializePlan(SelectedIndex);
            LastPrintedSheet = item;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, startPos, 0.8f);

            if (instant)
            {
                IsPrinting = false;
                RefreshScreenUI("Plan imprime ! Prenez-le [E]");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, endPos, 0.65f);
                return item;
            }

            IsPrinting = true;
            _printTimer = 0f;
            _emergingSheet = item;
            _emergeStartPos = startPos;
            _emergeEndPos = endPos;
            RefreshScreenUI("Impression en cours...");
            enabled = true;
            return item;
        }

        private void Update()
        {
            if (!IsPrinting)
            {
                enabled = false;
                return;
            }

            _printTimer += Time.deltaTime;
            float t = Mathf.Clamp01(_printTimer / 0.85f);

            if (paperRoll != null)
                paperRoll.Rotate(Vector3.right, 160f * Time.deltaTime, Space.Self);

            if (_emergingSheet != null)
                _emergingSheet.transform.position = Vector3.Lerp(_emergeStartPos, _emergeEndPos, t);

            if (t >= 1f)
            {
                IsPrinting = false;
                _emergingSheet = null;
                enabled = false;
                RefreshScreenUI("Plan pret ! Prenez [E] -> Pupitre");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, _emergeEndPos, 0.65f);
            }
        }

        private void BindButton(Transform t, string tag)
        {
            if (t == null) return;
            if (t.GetComponent<Collider>() == null)
            {
                BoxCollider bc = t.gameObject.AddComponent<BoxCollider>();
                MeshFilter mf = t.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    bc.center = mf.sharedMesh.bounds.center;
                    bc.size = Vector3.Max(mf.sharedMesh.bounds.size + new Vector3(0.03f, 0.03f, 0.04f), new Vector3(0.10f, 0.08f, 0.08f));
                }
                else
                {
                    bc.size = new Vector3(0.14f, 0.10f, 0.08f);
                }
            }
            MachineButtonProxy proxy = t.GetComponent<MachineButtonProxy>();
            if (proxy == null) proxy = t.gameObject.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = this;
            proxy.actionTag = tag;
        }

        private void BuildScreenUI()
        {
            if (screenQuad == null) return;
            GameObject canvasGo = new GameObject("Imprimante_OS_Canvas");
            canvasGo.transform.SetParent(screenQuad, false);
            Vector3 center = new Vector3(0.43f, 0.96f, 0.27f);
            MeshFilter mf = screenQuad.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                center = mf.sharedMesh.bounds.center + new Vector3(0f, 0.005f, 0.015f);
            canvasGo.transform.localPosition = center;
            canvasGo.transform.localRotation = Quaternion.Euler(22f, 180f, 0f);

            Canvas c = canvasGo.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            RectTransform rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(460f, 290f);
            rt.localScale = Vector3.one * 0.00058f;

            Image bg = canvasGo.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.14f, 0.28f, 0.96f);

            _uiTitle = AddUiText(canvasGo.transform, "Title", new Vector2(0, 96), new Vector2(430, 56), 24, FontStyle.Bold, new Color(0.38f, 0.88f, 1.0f));
            _uiSpecs = AddUiText(canvasGo.transform, "Specs", new Vector2(0, 4), new Vector2(430, 128), 18, FontStyle.Normal, Color.white);
            _uiStatus = AddUiText(canvasGo.transform, "Status", new Vector2(0, -104), new Vector2(430, 54), 19, FontStyle.Bold, new Color(0.42f, 0.98f, 0.56f));
        }

        private void RefreshScreenUI(string statusMsg)
        {
            if (_uiTitle == null) return;
            FurnitureBlueprintDef def = FurnitureCatalog.GetByIndex(SelectedIndex);
            _uiTitle.text = $"TRACEUR PLANS ({SelectedIndex + 1}/10)\n{def.DisplayName}";

            var sb = new StringBuilder();
            sb.Append($"Dim: {def.DimensionsLabel}  |  Base: {def.BasePriceEur} EUR\n");
            sb.Append("Materiaux requis:\n");
            for (int i = 0; i < def.Parts.Length; i++)
                sb.Append($"- {def.Parts[i].Label}\n");
            _uiSpecs.text = sb.ToString();
            _uiStatus.text = statusMsg;
        }

        private Text AddUiText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text txt = go.AddComponent<Text>();
            txt.font = _font;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = col;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            return txt;
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            foreach (Transform c in parent)
            {
                if (c.name == name) return c;
                Transform f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }
    }
}
