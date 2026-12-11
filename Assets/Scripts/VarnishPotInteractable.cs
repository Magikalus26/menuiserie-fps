using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Marqueur interactif place sur Pot_Vernis pour permettre de tremper Pinceau_Finition.
    /// </summary>
    public class VarnishPotInteractable : MonoBehaviour
    {
        public Material matVernisBrillant;

        private void Awake()
        {
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }
    }
}
