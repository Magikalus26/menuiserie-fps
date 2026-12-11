using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Relai place sur Bouton_Marche_Arret pour capter le clic / appui joueur.
    /// </summary>
    public class TableSawSwitchProxy : MonoBehaviour
    {
        public TableSawMachine machine;

        public void Press()
        {
            machine?.TogglePower();
        }
    }
}
