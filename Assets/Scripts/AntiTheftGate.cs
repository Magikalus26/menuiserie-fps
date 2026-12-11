using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Gere les 6 portiques antivol de securite (Portique_Antivol_1 a 6) devant la sortie du grand magasin Brico.
    /// Si le joueur ou un chariot franchit la ligne des portiques avec un article non paye (isPaid == false) :
    /// - Declenche une alarme sonore stridente
    /// - Fait clignoter les 6 bandes LED en rouge vif (via MaterialPropertyBlock, compatible GPU Instancing)
    /// - Verrouille immediatement la porte automatique de sortie tant que l'article n'est pas paye ou repose !
    /// </summary>
    public class AntiTheftGate : MonoBehaviour
    {
        public List<Renderer> ledRenderers = new List<Renderer>();
        public Vector3 securityZoneLocalCenter = new Vector3(4.5f, 1.2f, -7.35f);
        public Vector3 securityZoneSize = new Vector3(9.4f, 2.8f, 2.6f);
        public TextMesh securityStatusLabel;

        public bool IsAlarmLocked { get; private set; }

        private MaterialPropertyBlock _mpb;
        private float _alarmAudioCooldown;
        private float _alarmHoldTimer;
        private FPSInteractionController _player;

        private static readonly Color CalmBlue = new Color(0.12f, 0.52f, 0.96f);
        private static readonly Color AlarmRed = new Color(1.00f, 0.08f, 0.08f);
        private static readonly Color AlarmDark = new Color(0.28f, 0.02f, 0.02f);

        private void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _player = Object.FindAnyObjectByType<FPSInteractionController>();
            ApplyLedColor(CalmBlue, 0.6f);
        }

        private void Update()
        {
            if (_player == null)
                _player = Object.FindAnyObjectByType<FPSInteractionController>();

            bool unpaidInGate = CheckUnpaidInSecurityZone();
            if (unpaidInGate)
            {
                IsAlarmLocked = true;
                _alarmHoldTimer = 1.2f;

                _alarmAudioCooldown -= Time.deltaTime;
                if (_alarmAudioCooldown <= 0f)
                {
                    _alarmAudioCooldown = 0.70f;
                    Vector3 centerW = transform.TransformPoint(securityZoneLocalCenter);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.AntiTheftAlarmClip, centerW, 0.95f);
                }
            }
            else if (_alarmHoldTimer > 0f)
            {
                _alarmHoldTimer -= Time.deltaTime;
                if (_alarmHoldTimer <= 0f)
                    IsAlarmLocked = false;
            }
            else
            {
                IsAlarmLocked = false;
            }

            if (IsAlarmLocked)
            {
                bool strobe = Mathf.FloorToInt(Time.time * 12f) % 2 == 0;
                ApplyLedColor(strobe ? AlarmRed : AlarmDark, strobe ? 2.4f : 0.2f);
                if (securityStatusLabel != null)
                {
                    securityStatusLabel.text = "ALARME ANTIVOL ! ARTICLE NON PAYE\nPASSEZ EN CAISSE AUTO";
                    securityStatusLabel.color = AlarmRed;
                }
            }
            else
            {
                ApplyLedColor(CalmBlue, 0.6f);
                if (securityStatusLabel != null)
                {
                    securityStatusLabel.text = "SORTIE SECURISEE — BONNE ROUTE";
                    securityStatusLabel.color = new Color(0.25f, 0.82f, 0.45f);
                }
            }
        }

        public void ReevaluateImmediate()
        {
            if (!CheckUnpaidInSecurityZone())
            {
                _alarmHoldTimer = 0f;
                IsAlarmLocked = false;
            }
        }

        private bool CheckUnpaidInSecurityZone()
        {
            Vector3 half = securityZoneSize * 0.5f;

            // 1. Verifie tout article physique non paye traversant la zone des 6 portiques
            for (int i = 0; i < BricoMerchandiseItem.ActiveItems.Count; i++)
            {
                BricoMerchandiseItem item = BricoMerchandiseItem.ActiveItems[i];
                if (item == null || item.isPaid) continue;

                Vector3 lp = transform.InverseTransformPoint(item.transform.position) - securityZoneLocalCenter;
                if (Mathf.Abs(lp.x) <= half.x && Mathf.Abs(lp.y) <= half.y && Mathf.Abs(lp.z) <= half.z)
                    return true;
            }

            // 2. Verifie aussi la position du joueur s'il porte un article ou pousse un chariot non paye
            if (_player != null)
            {
                Vector3 plp = transform.InverseTransformPoint(_player.transform.position) - securityZoneLocalCenter;
                if (Mathf.Abs(plp.x) <= half.x && Mathf.Abs(plp.y) <= half.y && Mathf.Abs(plp.z) <= half.z)
                {
                    if (_player.HeldRigidbody != null)
                    {
                        BricoMerchandiseItem held = _player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                        if (held != null && !held.isPaid) return true;
                    }
                    if (_player.PushedCart != null && _player.PushedCart.HasUnpaidItems())
                        return true;
                }
            }

            return false;
        }

        private void ApplyLedColor(Color col, float emissionIntensity)
        {
            if (_mpb == null) return;
            for (int i = 0; i < ledRenderers.Count; i++)
            {
                Renderer r = ledRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor("_BaseColor", col);
                _mpb.SetColor("_EmissionColor", col * emissionIntensity);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
