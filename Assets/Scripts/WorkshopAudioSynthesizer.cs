using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Synthetiseur audio procedural leger pour fournir des effets sonores diegetiques
    /// (scie sur table, decoupe du bois, visseuse, cliquetis de vis, livraison)
    /// sans dependre de fichiers WAV/OGG externes.
    /// </summary>
    public static class WorkshopAudioSynthesizer
    {
        private static AudioClip _sawLoopClip;
        private static AudioClip _woodCutClip;
        private static AudioClip _drillLoopClip;
        private static AudioClip _screwClickClip;
        private static AudioClip _woodSnapClip;
        private static AudioClip _switchClickClip;
        private static AudioClip _deliveryChimeClip;
        private static AudioClip _hammerHitClip;
        private static AudioClip _woodCrackWarningClip;
        private static AudioClip _questCelebrationMelodyClip;
        private static AudioClip _bookPageFlipClip;

        public static AudioClip SawLoopClip => _sawLoopClip ??= CreateSawLoopClip();
        public static AudioClip WoodCutClip => _woodCutClip ??= CreateWoodCutClip();
        public static AudioClip DrillLoopClip => _drillLoopClip ??= CreateDrillLoopClip();
        public static AudioClip ScrewClickClip => _screwClickClip ??= CreateClickClip("SFX_ScrewClick", 1400f, 0.06f);
        public static AudioClip WoodSnapClip => _woodSnapClip ??= CreateWoodThudClip("SFX_WoodSnap", 220f, 0.11f);
        public static AudioClip SwitchClickClip => _switchClickClip ??= CreateClickClip("SFX_SwitchClick", 750f, 0.05f);
        public static AudioClip DeliveryChimeClip => _deliveryChimeClip ??= CreateChimeClip();
        public static AudioClip HammerHitClip => _hammerHitClip ??= CreateWoodThudClip("SFX_HammerHit", 160f, 0.14f);
        public static AudioClip WoodCrackWarningClip => _woodCrackWarningClip ??= CreateCrackWarningClip();
        public static AudioClip QuestCelebrationMelodyClip => _questCelebrationMelodyClip ??= CreateQuestCelebrationMelodyClip();
        public static AudioClip BookPageFlipClip => _bookPageFlipClip ??= CreateBookPageFlipClip();

        private static AudioClip CreateSawLoopClip()
        {
            const int sampleRate = 22050;
            const float duration = 1.0f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                // Bourdonnement moteur + harmoniques de lame circulaire
                float hum = Mathf.Sin(2f * Mathf.PI * 110f * t) * 0.25f;
                float blade = Mathf.Sin(2f * Mathf.PI * 330f * t) * 0.18f;
                float teeth = Mathf.Sin(2f * Mathf.PI * 880f * t) * 0.08f;
                float noise = (Mathf.PerlinNoise(t * 400f, 0.5f) * 2f - 1f) * 0.08f;
                data[i] = Mathf.Clamp((hum + blade + teeth + noise) * 0.55f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("SFX_SawLoop", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateWoodCutClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.35f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];
            System.Random rng = new System.Random(42);

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Sin(Mathf.PI * (t / duration));
                float pitch = Mathf.Lerp(520f, 240f, t / duration);
                float buzz = Mathf.Sin(2f * Mathf.PI * pitch * t) * 0.35f;
                float grit = ((float)rng.NextDouble() * 2f - 1f) * 0.35f;
                data[i] = Mathf.Clamp((buzz + grit) * env * 0.7f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("SFX_WoodCut", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateDrillLoopClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.5f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float motor = Mathf.Sin(2f * Mathf.PI * 190f * t) * 0.28f;
                float whine = Mathf.Sin(2f * Mathf.PI * 570f * t) * 0.16f;
                float gear = Mathf.Sin(2f * Mathf.PI * 28f * t) * 0.10f;
                data[i] = Mathf.Clamp((motor + whine + gear) * 0.55f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("SFX_DrillLoop", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateClickClip(string name, float freq, float duration)
        {
            const int sampleRate = 22050;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 55f);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.55f;
            }

            AudioClip clip = AudioClip.Create(name, length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateWoodThudClip(string name, float baseFreq, float duration)
        {
            const int sampleRate = 22050;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 28f);
                float freq = Mathf.Lerp(baseFreq, baseFreq * 0.45f, t / duration);
                float body = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.6f;
                float knock = Mathf.Sin(2f * Mathf.PI * (freq * 2.7f) * t) * 0.25f * Mathf.Exp(-t * 60f);
                data[i] = Mathf.Clamp((body + knock) * env, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create(name, length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateChimeClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.55f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float n1 = Mathf.Sin(2f * Mathf.PI * 523.25f * t) * Mathf.Exp(-t * 8f); // Do5
                float n2 = t > 0.10f ? Mathf.Sin(2f * Mathf.PI * 659.25f * (t - 0.10f)) * Mathf.Exp(-(t - 0.10f) * 7f) : 0f; // Mi5
                float n3 = t > 0.20f ? Mathf.Sin(2f * Mathf.PI * 783.99f * (t - 0.20f)) * Mathf.Exp(-(t - 0.20f) * 6f) : 0f; // Sol5
                data[i] = Mathf.Clamp((n1 + n2 + n3) * 0.35f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("SFX_DeliveryChime", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateCrackWarningClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.24f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];
            System.Random rng = new System.Random(99);
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 16f);
                float buzz = Mathf.Sin(2f * Mathf.PI * 145f * t) * 0.45f;
                float snap = ((float)rng.NextDouble() * 2f - 1f) * 0.55f * Mathf.Exp(-t * 35f);
                data[i] = Mathf.Clamp((buzz + snap) * env * 0.75f, -1f, 1f);
            }
            AudioClip clip = AudioClip.Create("SFX_WoodCrackWarning", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>
        /// Melodie joyeuse de felicitation jouee lors de la validation d'une quete dans le Quest Book.
        /// Arpege majeur lumineux (Do5 -> Mi5 -> Sol5 -> La5 -> Do6) + accord final chaleureux.
        /// </summary>
        private static AudioClip CreateQuestCelebrationMelodyClip()
        {
            const int sampleRate = 22050;
            const float duration = 1.45f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];

            // (startTime, frequencyHz, decayRate, amp)
            var notes = new (float start, float freq, float decay, float amp)[]
            {
                (0.00f, 523.25f, 5.5f, 0.24f), // Do5
                (0.11f, 659.25f, 5.5f, 0.24f), // Mi5
                (0.22f, 783.99f, 5.2f, 0.25f), // Sol5
                (0.33f, 880.00f, 5.0f, 0.22f), // La5
                (0.46f, 1046.50f, 2.8f, 0.28f), // Do6 (note finale brillante)
                // Accord final chaleureux Do majeur (Do5 + Mi5 + Sol5)
                (0.46f, 523.25f, 2.6f, 0.16f),
                (0.46f, 659.25f, 2.6f, 0.15f),
                (0.46f, 783.99f, 2.6f, 0.15f),
            };

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float sample = 0f;
                for (int n = 0; n < notes.Length; n++)
                {
                    float nt = t - notes[n].start;
                    if (nt < 0f) continue;
                    float attack = Mathf.Clamp01(nt * 90f);
                    float env = attack * Mathf.Exp(-nt * notes[n].decay);
                    float fundamental = Mathf.Sin(2f * Mathf.PI * notes[n].freq * nt);
                    float harmonic2 = Mathf.Sin(4f * Mathf.PI * notes[n].freq * nt) * 0.28f * Mathf.Exp(-nt * 9f);
                    float harmonic3 = Mathf.Sin(6f * Mathf.PI * notes[n].freq * nt) * 0.10f * Mathf.Exp(-nt * 14f);
                    sample += (fundamental + harmonic2 + harmonic3) * env * notes[n].amp;
                }
                data[i] = Mathf.Clamp(sample, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create("SFX_QuestCelebrationMelody", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateBookPageFlipClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.20f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];
            System.Random rng = new System.Random(123);

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Sin(Mathf.PI * (t / duration)) * Mathf.Exp(-t * 6f);
                float rustle = ((float)rng.NextDouble() * 2f - 1f) * 0.35f;
                float softTone = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(420f, 180f, t / duration) * t) * 0.18f;
                data[i] = Mathf.Clamp((rustle + softTone) * env, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("SFX_BookPageFlip", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
