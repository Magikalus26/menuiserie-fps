using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Trigger physique place sur la zone de lame pour detecter le passage du bois brut.
    /// </summary>
    public class SawBladeTrigger : MonoBehaviour
    {
        public TableSawMachine machine;

        private void OnTriggerEnter(Collider other) => TryCut(other);
        private void OnTriggerStay(Collider other) => TryCut(other);

        private void TryCut(Collider other)
        {
            if (machine == null || !machine.IsRunning) return;
            WoodCraftPiece piece = other.GetComponentInParent<WoodCraftPiece>();
            if (piece != null)
                machine.HandleWoodEnteredBlade(piece);
        }
    }
}
