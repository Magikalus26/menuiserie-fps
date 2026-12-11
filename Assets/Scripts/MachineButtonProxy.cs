using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Relai place sur un bouton physique ou une zone d'une machine (ex: CNC_Bouton_Start,
    /// CNC_Selecteur_Motif, Colonne_Levier) pour rediriger l'interaction vers la machine parente.
    /// </summary>
    public class MachineButtonProxy : MonoBehaviour
    {
        public MonoBehaviour targetMachine;
        public string actionTag = "default";

        public IWorkshopMachineInteractable Machine => targetMachine as IWorkshopMachineInteractable;

        private void Awake()
        {
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }
    }
}
