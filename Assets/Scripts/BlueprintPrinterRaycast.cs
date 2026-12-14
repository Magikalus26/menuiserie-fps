using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Precision exacte du curseur sur chaque bouton de Atelier_Imprimante_Plans :
    /// - Supprime tout BoxCollider global recouvrant l'ecran ou les boutons.
    /// - Donne a chaque bouton (Btn_Meuble_Prev, Btn_Meuble_Next, Btn_Imprimer + les 10 boutons de
    ///   selection de meubles) son propre BoxCollider individuel avance en Z (+0.005 m) sur le layer DiegeticUI.
    /// - Lance un Physics.Raycast dedie sur DiegeticUI (PC viseur & tactile iPhone 16e) avec surbrillance
    ///   de couleur + relief (+0.004 m) sur la cible exacte avant le clic [E] / tap.
    /// - Optimisation 60 FPS iPhone 16e : zero allocation par frame.
    /// </summary>
    public class BlueprintPrinterRaycast : MonoBehaviour
    {
        public static BlueprintPrinterRaycast Instance { get; private set; }

        public const string DiegeticUiLayerName = "DiegeticUI";
        public const int FallbackDiegeticUiLayer = 8;

        public BlueprintPrinterMachine printerMachine;
        public float maxInteractDistance = 3.8f;

        public DiegeticPrinterButton HoveredButton { get; private set; }
        public int RegisteredButtonCount => _buttons.Count;
        public int DiegeticLayerIndex { get; private set; }

        private readonly List<DiegeticPrinterButton> _buttons = new List<DiegeticPrinterButton>(16);
        private int _diegeticLayerMask;
        private FPSInteractionController _fps;

        private void Awake()
        {
            Instance = this;
            if (printerMachine == null) printerMachine = GetComponent<BlueprintPrinterMachine>();

            int layer = LayerMask.NameToLayer(DiegeticUiLayerName);
            DiegeticLayerIndex = layer >= 0 ? layer : FallbackDiegeticUiLayer;
            _diegeticLayerMask = 1 << DiegeticLayerIndex;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public static int ResolveDiegeticLayer()
        {
            int l = LayerMask.NameToLayer(DiegeticUiLayerName);
            return l >= 0 ? l : FallbackDiegeticUiLayer;
        }

        /// <summary>
        /// Supprime tout collider global qui recouvrirait la zone des boutons/ecran de l'imprimante
        /// et enregistre chaque bouton individuel avec son propre BoxCollider avance en Z (+0.005 m).
        /// </summary>
        public void ConfigureAllIndividualButtons(
            Transform btnPrev, Transform btnNext, Transform btnPrint,
            Transform screenCanvasRoot, Image[] furnitureCellImages)
        {
            if (_diegeticLayerMask == 0)
            {
                int layer = LayerMask.NameToLayer(DiegeticUiLayerName);
                DiegeticLayerIndex = layer >= 0 ? layer : FallbackDiegeticUiLayer;
                _diegeticLayerMask = 1 << DiegeticLayerIndex;
            }
            _buttons.Clear();

            // 1. Supprime tout BoxCollider global sur la racine de l'imprimante qui couvrirait la console haute (> 0.72 m)!
            BoxCollider[] rootCols = GetComponents<BoxCollider>();
            for (int i = 0; i < rootCols.Length; i++)
            {
                if (rootCols[i].center.y + rootCols[i].size.y * 0.5f > 0.74f)
                    Destroy(rootCols[i]);
            }
            // Ajoute uniquement un collider bas de chassis (Y = 0..0.70m) pour la collision joueur sans JAMAIS bloquer les boutons!
            if (GetComponents<BoxCollider>().Length == 0)
            {
                BoxCollider baseCol = gameObject.AddComponent<BoxCollider>();
                baseCol.center = new Vector3(0f, 0.35f, 0f);
                baseCol.size = new Vector3(1.26f, 0.70f, 0.58f);
            }

            // Supprime tout collider global sur l'ecran lui-meme pour qu'il n'intercepte jamais les 10 boutons!
            if (printerMachine != null && printerMachine.screenQuad != null)
            {
                Collider[] scrCols = printerMachine.screenQuad.GetComponents<Collider>();
                for (int i = 0; i < scrCols.Length; i++) Destroy(scrCols[i]);
                MachineButtonProxy oldP = printerMachine.screenQuad.GetComponent<MachineButtonProxy>();
                if (oldP != null) Destroy(oldP);
            }

            // 2. Boutons physiques individuels : Btn_Meuble_Prev, Btn_Meuble_Next, Btn_Imprimer
            RegisterPhysicalButton(btnPrev,  "Btn_Meuble_Prev", "prev",  -1, new Color(0.16f, 0.56f, 0.90f));
            RegisterPhysicalButton(btnNext,  "Btn_Meuble_Next", "next",  -1, new Color(0.16f, 0.56f, 0.90f));
            RegisterPhysicalButton(btnPrint, "Btn_Imprimer",    "print", -1, new Color(0.16f, 0.78f, 0.34f));

            // 3. 10 boutons tactiles individuels sur l'ecran (2 colonnes x 5 lignes), chacun avance en Z (+0.005 m)!
            if (screenCanvasRoot != null && furnitureCellImages != null)
            {
                for (int i = 0; i < furnitureCellImages.Length; i++)
                {
                    Image img = furnitureCellImages[i];
                    if (img == null) continue;
                    RegisterScreenFurnitureButton(img, i);
                }
            }
        }

        private void RegisterPhysicalButton(Transform t, string canonicalName, string actionTag, int furnitureIdx, Color baseCol)
        {
            if (t == null) return;
            t.gameObject.name = canonicalName;
            t.gameObject.layer = DiegeticLayerIndex;

            // Remplace tout ancien collider par un BoxCollider ajuste exactement a la geometrie + avance en Z (+0.005 m)
            Collider[] oldCols = t.GetComponents<Collider>();
            for (int i = 0; i < oldCols.Length; i++) Destroy(oldCols[i]);

            BoxCollider bc = t.gameObject.AddComponent<BoxCollider>();
            MeshFilter mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                Bounds b = mf.sharedMesh.bounds;
                bc.center = b.center + new Vector3(0f, 0f, 0.005f);
                bc.size = new Vector3(
                    Mathf.Max(b.size.x, 0.055f),
                    Mathf.Max(b.size.y, 0.045f),
                    Mathf.Max(b.size.z, 0.022f));
            }
            else
            {
                bc.center = new Vector3(0f, 0f, 0.005f);
                bc.size = new Vector3(0.08f, 0.055f, 0.025f);
            }

            MachineButtonProxy proxy = t.GetComponent<MachineButtonProxy>();
            if (proxy == null) proxy = t.gameObject.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = printerMachine;
            proxy.actionTag = actionTag;

            DiegeticPrinterButton btn = t.GetComponent<DiegeticPrinterButton>();
            if (btn == null) btn = t.gameObject.AddComponent<DiegeticPrinterButton>();
            btn.InitializePhysical(printerMachine, actionTag, furnitureIdx, baseCol);
            _buttons.Add(btn);
        }

        private void RegisterScreenFurnitureButton(Image img, int furnitureIndex)
        {
            GameObject go = img.gameObject;
            go.name = $"Btn_Select_Meuble_{furnitureIndex + 1:00}";
            go.layer = DiegeticLayerIndex;

            Collider[] oldCols = go.GetComponents<Collider>();
            for (int i = 0; i < oldCols.Length; i++) Destroy(oldCols[i]);

            RectTransform rt = img.rectTransform;
            // En espace local Canvas (echelle ~0.00058), +0.005m monde correspond a ~8.6 unites locales devant la face (-Z du Canvas tourne a 180 deg)
            float zAdvanceLocal = -0.005f / Mathf.Max(0.0001f, rt.lossyScale.z);
            float thicknessLocal = 0.014f / Mathf.Max(0.0001f, rt.lossyScale.z);

            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 0f, zAdvanceLocal);
            bc.size = new Vector3(rt.sizeDelta.x * 0.94f, rt.sizeDelta.y * 0.90f, thicknessLocal);

            string tag = $"select_{furnitureIndex}";
            MachineButtonProxy proxy = go.GetComponent<MachineButtonProxy>();
            if (proxy == null) proxy = go.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = printerMachine;
            proxy.actionTag = tag;

            DiegeticPrinterButton btn = go.GetComponent<DiegeticPrinterButton>();
            if (btn == null) btn = go.AddComponent<DiegeticPrinterButton>();
            btn.InitializeScreenButton(printerMachine, tag, furnitureIndex, img);
            _buttons.Add(btn);
        }

        private void LateUpdate()
        {
            if (_fps == null) _fps = FindAnyObjectByType<FPSInteractionController>();
            if (_fps == null || !_fps.GameplayEnabled || _fps.playerCamera == null)
            {
                SetHoveredButton(null);
                return;
            }

            Ray ray = new Ray(_fps.playerCamera.transform.position, _fps.playerCamera.transform.forward);
            UpdateHoverFromRay(ray);
        }

        public DiegeticPrinterButton UpdateHoverFromRay(Ray ray)
        {
            DiegeticPrinterButton hitBtn = null;
            if (Physics.Raycast(ray, out RaycastHit hit, maxInteractDistance, _diegeticLayerMask, QueryTriggerInteraction.Collide))
            {
                hitBtn = hit.collider.GetComponent<DiegeticPrinterButton>();
            }
            SetHoveredButton(hitBtn);
            return hitBtn;
        }

        public bool TryTapScreenPoint(Camera cam, Vector2 screenPos)
        {
            if (cam == null) return false;
            DiegeticPrinterButton btn = UpdateHoverFromRay(cam.ScreenPointToRay(screenPos));
            if (btn != null)
            {
                btn.Activate();
                return true;
            }
            return false;
        }

        public bool TryActivateHoveredButton()
        {
            if (HoveredButton == null) return false;
            HoveredButton.Activate();
            return true;
        }

        public string GetHoveredLabel()
        {
            if (HoveredButton == null) return "";
            return HoveredButton.GetLabel();
        }

        public void RefreshSelectionVisuals(int selectedIndex)
        {
            for (int i = 0; i < _buttons.Count; i++)
                if (_buttons[i] != null)
                    _buttons[i].SetSelectedState(_buttons[i].FurnitureIndex == selectedIndex);
        }

        private void SetHoveredButton(DiegeticPrinterButton next)
        {
            if (HoveredButton == next) return;
            if (HoveredButton != null) HoveredButton.SetHovered(false);
            HoveredButton = next;
            if (HoveredButton != null) HoveredButton.SetHovered(true);
        }
    }

    /// <summary>
    /// Bouton individuel de l'imprimante a plans avec retour visuel immediat au survol (couleur + relief).
    /// </summary>
    public class DiegeticPrinterButton : MonoBehaviour
    {
        public BlueprintPrinterMachine Printer { get; private set; }
        public string ActionTag { get; private set; }
        public int FurnitureIndex { get; private set; } = -1;
        public bool IsHovered { get; private set; }
        public bool IsSelected { get; private set; }

        private Image _uiImage;
        private Renderer _meshRenderer;
        private Vector3 _restLocalPos;
        private Color _baseColor;
        private MaterialPropertyBlock _mpb;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        public void InitializePhysical(BlueprintPrinterMachine printer, string tag, int furnIdx, Color baseCol)
        {
            Printer = printer;
            ActionTag = tag;
            FurnitureIndex = furnIdx;
            _baseColor = baseCol;
            _restLocalPos = transform.localPosition;
            _meshRenderer = GetComponent<Renderer>();
            _mpb = new MaterialPropertyBlock();
            ApplyVisualState();
        }

        public void InitializeScreenButton(BlueprintPrinterMachine printer, string tag, int furnIdx, Image img)
        {
            Printer = printer;
            ActionTag = tag;
            FurnitureIndex = furnIdx;
            _uiImage = img;
            _restLocalPos = transform.localPosition;
            _baseColor = new Color(0.10f, 0.24f, 0.44f, 0.94f);
            ApplyVisualState();
        }

        public void SetHovered(bool hovered)
        {
            if (IsHovered == hovered) return;
            IsHovered = hovered;
            ApplyVisualState();
        }

        public void SetSelectedState(bool selected)
        {
            IsSelected = selected;
            ApplyVisualState();
        }

        public void Activate()
        {
            if (Printer == null) return;
            if (FurnitureIndex >= 0)
            {
                Printer.SelectIndex(FurnitureIndex);
                return;
            }
            Printer.Interact(null, null, ActionTag);
        }

        public string GetLabel()
        {
            if (Printer == null) return "";
            if (FurnitureIndex >= 0)
            {
                FurnitureBlueprintDef def = FurnitureCatalog.GetByIndex(FurnitureIndex);
                return $"SELECTIONNER : {def.DisplayName.ToUpperInvariant()} [E]";
            }
            return Printer.GetActionLabel(null, ActionTag);
        }

        private void ApplyVisualState()
        {
            if (_uiImage != null)
            {
                if (IsHovered)
                    _uiImage.color = new Color(1.00f, 0.72f, 0.14f, 0.98f); // Survol dore vif immediat
                else if (IsSelected)
                    _uiImage.color = new Color(0.18f, 0.76f, 0.42f, 0.96f); // Meuble actif vert
                else
                    _uiImage.color = _baseColor;

                // Relief avant subtil au survol (+0.004 m monde)
                float zPop = IsHovered ? (-0.004f / Mathf.Max(0.0001f, transform.lossyScale.z)) : 0f;
                transform.localPosition = _restLocalPos + new Vector3(0f, 0f, zPop);
                return;
            }

            if (_meshRenderer != null)
            {
                if (_mpb == null) _mpb = new MaterialPropertyBlock();
                _meshRenderer.GetPropertyBlock(_mpb);
                Color c = IsHovered ? new Color(1.00f, 0.80f, 0.18f) : _baseColor;
                _mpb.SetColor(BaseColorId, c);
                _mpb.SetColor(EmissionColorId, IsHovered ? c * 0.65f : Color.black);
                _meshRenderer.SetPropertyBlock(_mpb);

                // Relief physique (+0.004 m) au survol
                transform.localPosition = _restLocalPos + (IsHovered ? new Vector3(0f, 0f, 0.004f) : Vector3.zero);
            }
        }
    }
}
