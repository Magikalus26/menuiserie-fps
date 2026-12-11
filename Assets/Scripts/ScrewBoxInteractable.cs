using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Boite de vis (Boite_Vis) ou de clous (Boite_Clous) manipulable sur l'etabli.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class ScrewBoxInteractable : MonoBehaviour
    {
        public bool isScrewBox = true;
        public GameObject fastenerPrefab;

        private void Awake()
        {
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }
    }
}
