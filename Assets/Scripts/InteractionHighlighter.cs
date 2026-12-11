using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Curseur central minimaliste (point blanc discret qui s'agrandit legerement quand une interaction est possible)
    /// + surbrillance dynamique ultra-legere sur l'objet interactif vise par le Raycast central.
    /// Compatible URP Mobile / SRP Batcher / GPU Instancing via MaterialPropertyBlock (zero instanciation de materiau, 60 FPS iPhone 16e).
    /// </summary>
    public class InteractionHighlighter : MonoBehaviour
    {
        [Header("References")]
        public FPSInteractionController fpsController;

        [Header("Curseur central minimaliste")]
        [SerializeField] private float normalDotSize = 8f;
        [SerializeField] private float hoverDotSize = 14f;
        [SerializeField] private Color normalDotColor = new Color(1f, 1f, 1f, 0.80f);
        [SerializeField] private Color hoverDotColor = new Color(1f, 0.92f, 0.62f, 0.98f);

        [Header("Surbrillance emissive mobile (SRP Batcher safe)")]
        [SerializeField] private Color highlightEmissionColor = new Color(0.24f, 0.19f, 0.08f, 1f);

        public GameObject CurrentHighlightedObject { get; private set; }
        public bool IsInteractionAvailable { get; private set; }
        public bool IsReticleVisible => _reticleCanvas != null && _reticleCanvas.gameObject.activeSelf;

        private Canvas _reticleCanvas;
        private RectTransform _dotRect;
        private Image _dotImage;
        private RectTransform _ringRect;
        private Image _ringImage;

        private readonly List<Renderer> _highlightedRenderers = new List<Renderer>(16);
        private MaterialPropertyBlock _propBlock;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static Sprite _dotSprite;
        private static Sprite _ringSprite;

        private void Awake()
        {
            if (fpsController == null)
                fpsController = FindAnyObjectByType<FPSInteractionController>();

            _propBlock = new MaterialPropertyBlock();
            BuildReticleCanvas();
            SetReticleVisible(false);
        }

        private void OnDisable()
        {
            ClearCurrentHighlight();
        }

        private void LateUpdate()
        {
            if (fpsController == null) return;

            bool gameplayActive = fpsController.GameplayEnabled;
            SetReticleVisible(gameplayActive);

            if (!gameplayActive)
            {
                ClearCurrentHighlight();
                IsInteractionAvailable = false;
                return;
            }

            Collider hitCol = fpsController.CurrentHitCollider;
            GameObject targetObj = ResolveInteractableTarget(hitCol);
            IsInteractionAvailable = targetObj != null || fpsController.CurrentContext.CanGrabOrInteract;

            // Ne surligne pas un objet si on est deja en train de porter autre chose (sauf machine/tiroir/rack)
            if (fpsController.IsHoldingObject && targetObj != null && !IsMachineOrContainer(targetObj))
            {
                targetObj = null;
            }

            UpdateObjectHighlight(targetObj);
            UpdateReticleVisual(IsInteractionAvailable && targetObj != null);
        }

        private GameObject ResolveInteractableTarget(Collider col)
        {
            if (col == null) return null;

            StoreProductItem storeProd = col.GetComponentInParent<StoreProductItem>();
            if (storeProd != null && !storeProd.IsInCart)
            {
                if (storeProd.isOnShelf && storeProd.parentStack != null)
                {
                    StoreProductItem top = storeProd.parentStack.GetTopItem();
                    if (top != null) return top.gameObject;
                }
                return storeProd.gameObject;
            }

            MachineButtonProxy btnProxy = col.GetComponentInParent<MachineButtonProxy>();
            if (btnProxy != null) return btnProxy.gameObject;

            TableSawSwitchProxy sawSwitch = col.GetComponentInParent<TableSawSwitchProxy>();
            if (sawSwitch != null) return sawSwitch.gameObject;

            ScrewSocket socket = col.GetComponentInParent<ScrewSocket>();
            if (socket != null && !socket.IsDriven) return socket.gameObject;

            PowerDrillTool tool = col.GetComponentInParent<PowerDrillTool>();
            if (tool != null && !tool.IsEquipped) return tool.gameObject;

            WoodCraftPiece wood = col.GetComponentInParent<WoodCraftPiece>();
            if (wood != null && !wood.IsSnapped) return wood.gameObject;

            ScrewBoxInteractable box = col.GetComponentInParent<ScrewBoxInteractable>();
            if (box != null) return box.gameObject;

            VarnishPotInteractable pot = col.GetComponentInParent<VarnishPotInteractable>();
            if (pot != null) return pot.gameObject;

            FinishedFurniture furn = col.GetComponentInParent<FinishedFurniture>();
            if (furn != null && !furn.isDelivered) return furn.gameObject;

            IWorkshopMachineInteractable machine = col.GetComponentInParent<IWorkshopMachineInteractable>();
            if (machine is Component comp) return comp.gameObject;

            DiegeticHighlight dh = col.GetComponentInParent<DiegeticHighlight>();
            if (dh != null) return dh.gameObject;

            return null;
        }

        private static bool IsMachineOrContainer(GameObject go)
        {
            if (go.GetComponent<StoreProductItem>() != null) return false;
            return go.GetComponent<MachineButtonProxy>() != null
                || go.GetComponent<IWorkshopMachineInteractable>() != null
                || go.GetComponent<TableSawSwitchProxy>() != null;
        }

        private void UpdateObjectHighlight(GameObject target)
        {
            if (target == CurrentHighlightedObject) return;

            ClearCurrentHighlight();
            CurrentHighlightedObject = target;

            if (CurrentHighlightedObject == null) return;

            Renderer[] renderers = CurrentHighlightedObject.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r is ParticleSystemRenderer || r.GetComponent<TextMesh>() != null)
                    continue;

                r.GetPropertyBlock(_propBlock);
                _propBlock.SetColor(EmissionColorId, highlightEmissionColor);
                r.SetPropertyBlock(_propBlock);
                _highlightedRenderers.Add(r);
            }
        }

        public void ClearCurrentHighlight()
        {
            if (_highlightedRenderers.Count > 0)
            {
                for (int i = 0; i < _highlightedRenderers.Count; i++)
                {
                    Renderer r = _highlightedRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(_propBlock);
                    _propBlock.SetColor(EmissionColorId, Color.black);
                    r.SetPropertyBlock(_propBlock);
                }
                _highlightedRenderers.Clear();
            }
            CurrentHighlightedObject = null;
        }

        private void UpdateReticleVisual(bool interactive)
        {
            if (_dotRect == null || _dotImage == null) return;

            float targetSize = interactive ? hoverDotSize : normalDotSize;
            float currentSize = _dotRect.sizeDelta.x;
            float nextSize = Mathf.Lerp(currentSize, targetSize, Mathf.Clamp01(Time.unscaledDeltaTime * 16f));
            _dotRect.sizeDelta = new Vector2(nextSize, nextSize);

            _dotImage.color = Color.Lerp(_dotImage.color, interactive ? hoverDotColor : normalDotColor, Mathf.Clamp01(Time.unscaledDeltaTime * 16f));

            if (_ringRect != null && _ringImage != null)
            {
                float ringTargetAlpha = interactive ? 0.65f : 0f;
                Color rc = _ringImage.color;
                rc.a = Mathf.Lerp(rc.a, ringTargetAlpha, Mathf.Clamp01(Time.unscaledDeltaTime * 16f));
                _ringImage.color = rc;

                float ringSize = Mathf.Lerp(_ringRect.sizeDelta.x, interactive ? hoverDotSize * 2.0f : normalDotSize * 1.4f, Mathf.Clamp01(Time.unscaledDeltaTime * 16f));
                _ringRect.sizeDelta = new Vector2(ringSize, ringSize);
            }
        }

        private void SetReticleVisible(bool visible)
        {
            if (_reticleCanvas != null && _reticleCanvas.gameObject.activeSelf != visible)
                _reticleCanvas.gameObject.SetActive(visible);
        }

        private void BuildReticleCanvas()
        {
            GameObject canvasGo = new GameObject("CenterReticle_Canvas");
            canvasGo.transform.SetParent(transform, false);

            _reticleCanvas = canvasGo.AddComponent<Canvas>();
            _reticleCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _reticleCanvas.sortingOrder = 45;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1179f, 544f);
            scaler.matchWidthOrHeight = 0.5f;

            // Anneau subtil visible uniquement au survol d'un objet interactif
            GameObject ringGo = new GameObject("Reticle_Ring");
            ringGo.transform.SetParent(canvasGo.transform, false);
            _ringRect = ringGo.AddComponent<RectTransform>();
            _ringRect.anchorMin = new Vector2(0.5f, 0.5f);
            _ringRect.anchorMax = new Vector2(0.5f, 0.5f);
            _ringRect.sizeDelta = new Vector2(normalDotSize * 1.4f, normalDotSize * 1.4f);

            _ringImage = ringGo.AddComponent<Image>();
            _ringImage.sprite = GetRingSprite();
            _ringImage.color = new Color(1f, 0.92f, 0.62f, 0f);
            _ringImage.raycastTarget = false;

            // Point central blanc minimaliste
            GameObject dotGo = new GameObject("Reticle_Dot");
            dotGo.transform.SetParent(canvasGo.transform, false);
            _dotRect = dotGo.AddComponent<RectTransform>();
            _dotRect.anchorMin = new Vector2(0.5f, 0.5f);
            _dotRect.anchorMax = new Vector2(0.5f, 0.5f);
            _dotRect.sizeDelta = new Vector2(normalDotSize, normalDotSize);

            _dotImage = dotGo.AddComponent<Image>();
            _dotImage.sprite = GetDotSprite();
            _dotImage.color = normalDotColor;
            _dotImage.raycastTarget = false;
        }

        private static Sprite GetDotSprite()
        {
            if (_dotSprite != null) return _dotSprite;
            const int size = 32;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float c = (size - 1) * 0.5f;
            float r = size * 0.42f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
                    float a = Mathf.Clamp01((r - d) * 1.2f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            _dotSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return _dotSprite;
        }

        private static Sprite GetRingSprite()
        {
            if (_ringSprite != null) return _ringSprite;
            const int size = 48;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float c = (size - 1) * 0.5f;
            float outerR = size * 0.46f;
            float innerR = size * 0.36f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
                    float a = Mathf.Clamp01((outerR - d) * 1.4f) * Mathf.Clamp01((d - innerR) * 1.4f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            _ringSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return _ringSprite;
        }
    }
}
