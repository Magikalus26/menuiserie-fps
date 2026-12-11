using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Portes coulissantes automatiques du grand magasin Brico (entree toujours libre, sortie verrouillee si alarme antivol).
    /// </summary>
    public class BricoAutomaticDoor : MonoBehaviour
    {
        public Transform leftLeaf;
        public Transform rightLeaf;
        public bool isExitDoor;
        public AntiTheftGate linkedAntiTheftGate;
        public float triggerRadius = 3.6f;
        public float slideOffsetX = 1.48f;
        public float slideSpeed = 5.5f;

        private Vector3 _leftClosed;
        private Vector3 _rightClosed;
        private FPSInteractionController _player;
        private float _openAmount;

        private void Start()
        {
            if (leftLeaf != null) _leftClosed = leftLeaf.localPosition;
            if (rightLeaf != null) _rightClosed = rightLeaf.localPosition;
            _player = Object.FindAnyObjectByType<FPSInteractionController>();
        }

        private void Update()
        {
            if (_player == null)
                _player = Object.FindAnyObjectByType<FPSInteractionController>();

            bool locked = isExitDoor && linkedAntiTheftGate != null && linkedAntiTheftGate.IsAlarmLocked;
            bool shouldOpen = false;
            if (!locked && _player != null)
            {
                float dist = Vector3.Distance(_player.transform.position, transform.position);
                shouldOpen = dist <= triggerRadius;
            }

            float target = shouldOpen ? 1f : 0f;
            _openAmount = Mathf.MoveTowards(_openAmount, target, Time.deltaTime * (locked ? slideSpeed * 2.0f : slideSpeed));

            if (leftLeaf != null)
                leftLeaf.localPosition = _leftClosed + new Vector3(-slideOffsetX * _openAmount, 0f, 0f);
            if (rightLeaf != null)
                rightLeaf.localPosition = _rightClosed + new Vector3(slideOffsetX * _openAmount, 0f, 0f);
        }
    }
}
