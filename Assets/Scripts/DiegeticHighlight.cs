using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Interface commune pour tous les objets manipulables ou interactifs
    /// par le controleur FPS (bois, outils, boutons, boites, vis).
    /// </summary>
    public interface IDiegeticInteractable
    {
        void SetHighlighted(bool highlighted);
    }

    /// <summary>
    /// Composant utilitaire qui applique un leger surlignage emissif diegetique
    /// lorsque le joueur regarde un objet interactif (aucun HUD 2D requis).
    /// </summary>
    public class DiegeticHighlight : MonoBehaviour, IDiegeticInteractable
    {
        [SerializeField] private Color highlightEmission = new Color(0.22f, 0.18f, 0.08f, 1f);

        private Renderer[] _renderers;
        private MaterialPropertyBlock _propBlock;
        private bool _isHighlighted;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _propBlock = new MaterialPropertyBlock();
        }

        public void SetHighlighted(bool highlighted)
        {
            if (_isHighlighted == highlighted) return;
            _isHighlighted = highlighted;

            if (_renderers == null || _renderers.Length == 0)
                _renderers = GetComponentsInChildren<Renderer>(true);
            if (_propBlock == null)
                _propBlock = new MaterialPropertyBlock();

            Color targetColor = highlighted ? highlightEmission : Color.black;
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_propBlock);
                _propBlock.SetColor(EmissionColorId, targetColor);
                r.SetPropertyBlock(_propBlock);
            }
        }
    }
}
