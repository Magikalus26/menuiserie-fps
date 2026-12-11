using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Carte mains-libres physique du Renault Trafic 2026 (Carte_Demarrage_Trafic).
    /// Suit la regle stricte Single-Hand : posee sur l'etabli ou la caravane, ramassable avec E
    /// mains vides, puis inseree physiquement dans Trafic_Lecteur_Carte (ou posee avec A).
    /// </summary>
    public class TraficKeyCardItem : MonoBehaviour
    {
        public bool IsInsertedInVehicle { get; private set; }
        public bool IsHeldInHand { get; private set; }

        private Collider[] _colliders;
        private Rigidbody _rb;

        private void Awake()
        {
            _colliders = GetComponentsInChildren<Collider>(true);
            _rb = GetComponent<Rigidbody>();
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public void PickUpToHand(Transform holdPoint)
        {
            IsInsertedInVehicle = false;
            IsHeldInHand = true;
            if (_rb != null)
            {
                _rb.isKinematic = true;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            SetCollidersEnabled(false);

            transform.SetParent(holdPoint, false);
            // Positionne la carte bien visible en main FPS (en bas a droite)
            transform.localPosition = new Vector3(-0.04f, 0.03f, 0.04f);
            transform.localRotation = Quaternion.Euler(22f, 165f, -12f);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
        }

        public void PlaceInWorld(Vector3 worldPos, Quaternion worldRot)
        {
            IsInsertedInVehicle = false;
            IsHeldInHand = false;
            transform.SetParent(null, true);
            transform.SetPositionAndRotation(worldPos, worldRot);
            if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.useGravity = true;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            SetCollidersEnabled(true);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, worldPos, 0.4f);
        }

        public void InsertIntoSlot(Transform cardSlotPoint)
        {
            IsInsertedInVehicle = true;
            IsHeldInHand = false;
            if (_rb != null)
            {
                _rb.isKinematic = true;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            SetCollidersEnabled(false);
            transform.SetParent(cardSlotPoint, false);
            transform.localPosition = new Vector3(0f, 0f, -0.025f);
            transform.localRotation = Quaternion.Euler(0f, 0f, 0f);
        }

        private void SetCollidersEnabled(bool enabled)
        {
            if (_colliders == null) return;
            for (int i = 0; i < _colliders.Length; i++)
                if (_colliders[i] != null) _colliders[i].enabled = enabled;
        }
    }
}
