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
        private static AudioClip _carDoorLatchClip;
        private static AudioClip _cardInsertClip;
        private static AudioClip _engineStarterClip;
        private static AudioClip _engineIdleLoopClip;
        private static AudioClip _radioStation1ChillClip;
        private static AudioClip _radioStation2RockClip;
        private static AudioClip _radioStation3SynthClip;
        private static AudioClip _scannerBeepClip;
        private static AudioClip _antiTheftAlarmClip;

        public static AudioClip SawLoopClip => _sawLoopClip != null ? _sawLoopClip : (_sawLoopClip = CreateSawLoopClip());
        public static AudioClip WoodCutClip => _woodCutClip != null ? _woodCutClip : (_woodCutClip = CreateWoodCutClip());
        public static AudioClip DrillLoopClip => _drillLoopClip != null ? _drillLoopClip : (_drillLoopClip = CreateDrillLoopClip());
        public static AudioClip ScrewClickClip => _screwClickClip != null ? _screwClickClip : (_screwClickClip = CreateClickClip("SFX_ScrewClick", 1400f, 0.06f));
        public static AudioClip WoodSnapClip => _woodSnapClip != null ? _woodSnapClip : (_woodSnapClip = CreateWoodThudClip("SFX_WoodSnap", 220f, 0.11f));
        public static AudioClip SwitchClickClip => _switchClickClip != null ? _switchClickClip : (_switchClickClip = CreateClickClip("SFX_SwitchClick", 750f, 0.05f));
        public static AudioClip DeliveryChimeClip => _deliveryChimeClip != null ? _deliveryChimeClip : (_deliveryChimeClip = CreateChimeClip());
        public static AudioClip HammerHitClip => _hammerHitClip != null ? _hammerHitClip : (_hammerHitClip = CreateWoodThudClip("SFX_HammerHit", 160f, 0.14f));
        public static AudioClip WoodCrackWarningClip => _woodCrackWarningClip != null ? _woodCrackWarningClip : (_woodCrackWarningClip = CreateCrackWarningClip());
        public static AudioClip QuestCelebrationMelodyClip => _questCelebrationMelodyClip != null ? _questCelebrationMelodyClip : (_questCelebrationMelodyClip = CreateQuestCelebrationMelodyClip());
        public static AudioClip BookPageFlipClip => _bookPageFlipClip != null ? _bookPageFlipClip : (_bookPageFlipClip = CreateBookPageFlipClip());
        public static AudioClip CarDoorLatchClip => _carDoorLatchClip != null ? _carDoorLatchClip : (_carDoorLatchClip = CreateCarDoorLatchClip());
        public static AudioClip CardInsertClip => _cardInsertClip != null ? _cardInsertClip : (_cardInsertClip = CreateCardInsertClip());
        public static AudioClip EngineStarterClip => _engineStarterClip != null ? _engineStarterClip : (_engineStarterClip = CreateEngineStarterClip());
        public static AudioClip EngineIdleLoopClip => _engineIdleLoopClip != null ? _engineIdleLoopClip : (_engineIdleLoopClip = CreateEngineIdleLoopClip());
        public static AudioClip RadioStation1ChillClip => _radioStation1ChillClip != null ? _radioStation1ChillClip : (_radioStation1ChillClip = CreateRadioChillClip());
        public static AudioClip RadioStation2RockClip => _radioStation2RockClip != null ? _radioStation2RockClip : (_radioStation2RockClip = CreateRadioRockClip());
        public static AudioClip RadioStation3SynthClip => _radioStation3SynthClip != null ? _radioStation3SynthClip : (_radioStation3SynthClip = CreateRadioSynthClip());
        public static AudioClip ScannerBeepClip => _scannerBeepClip != null ? _scannerBeepClip : (_scannerBeepClip = CreateScannerBeepClip());
        public static AudioClip AntiTheftAlarmClip => _antiTheftAlarmClip != null ? _antiTheftAlarmClip : (_antiTheftAlarmClip = CreateAntiTheftAlarmClip());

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

        private static AudioClip CreateCarDoorLatchClip()
        {
            const int sr = 22050;
            const float dur = 0.28f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                float latchClick = Mathf.Sin(2f * Mathf.PI * 980f * t) * Mathf.Exp(-t * 65f) * 0.35f;
                float heavyThud = t > 0.045f
                    ? Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(115f, 48f, (t - 0.045f) / 0.22f) * (t - 0.045f)) * Mathf.Exp(-(t - 0.045f) * 18f) * 0.70f
                    : 0f;
                data[i] = Mathf.Clamp(latchClick + heavyThud, -0.95f, 0.95f);
            }
            AudioClip clip = AudioClip.Create("SFX_CarDoorLatch", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateCardInsertClip()
        {
            const int sr = 22050;
            const float dur = 0.42f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                float lockClick = Mathf.Sin(2f * Mathf.PI * 1250f * t) * Mathf.Exp(-t * 70f) * 0.40f;
                float beep1 = t > 0.09f ? Mathf.Sin(2f * Mathf.PI * 660f * (t - 0.09f)) * Mathf.Exp(-(t - 0.09f) * 18f) * 0.25f : 0f;
                float beep2 = t > 0.19f ? Mathf.Sin(2f * Mathf.PI * 880f * (t - 0.19f)) * Mathf.Exp(-(t - 0.19f) * 14f) * 0.28f : 0f;
                data[i] = Mathf.Clamp(lockClick + beep1 + beep2, -0.95f, 0.95f);
            }
            AudioClip clip = AudioClip.Create("SFX_CardInsert", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateEngineStarterClip()
        {
            const int sr = 22050;
            const float dur = 0.90f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                if (t < 0.52f)
                {
                    // Demarreur electrique cadence
                    float pulse = 0.55f + 0.45f * Mathf.Sin(2f * Mathf.PI * 6.5f * t);
                    float crank = (Mathf.Sin(2f * Mathf.PI * 165f * t) * 0.35f + Mathf.Sin(2f * Mathf.PI * 330f * t) * 0.18f) * pulse;
                    data[i] = Mathf.Clamp(crank * 0.75f, -0.95f, 0.95f);
                }
                else
                {
                    // Prise moteur douce vers ralenti
                    float kt = (t - 0.52f) / 0.38f;
                    float f = Mathf.Lerp(115f, 64f, kt);
                    float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(kt * 0.85f + 0.15f));
                    float rumble = Mathf.Sin(2f * Mathf.PI * f * t) * 0.45f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.22f;
                    data[i] = Mathf.Clamp(rumble * env * 0.75f, -0.95f, 0.95f);
                }
            }
            AudioClip clip = AudioClip.Create("SFX_EngineStarter", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateEngineIdleLoopClip()
        {
            const int sr = 22050;
            const float dur = 1.0f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                float f0 = 58f;
                float s = Mathf.Sin(2f * Mathf.PI * f0 * t) * 0.32f
                        + Mathf.Sin(2f * Mathf.PI * (f0 * 2f) * t) * 0.18f
                        + Mathf.Sin(2f * Mathf.PI * (f0 * 3f) * t) * 0.08f
                        + Mathf.Sin(2f * Mathf.PI * 14f * t) * 0.06f;
                data[i] = Mathf.Clamp(s * 0.55f, -0.95f, 0.95f);
            }
            AudioClip clip = AudioClip.Create("SFX_EngineIdle", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        // Station 1 : "Village FM 98.4 - Chill/Cosy" (accords doux piano electrique + basse chaude)
        private static AudioClip CreateRadioChillClip()
        {
            const int sr = 22050;
            const float dur = 4.0f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            float[][] chords = {
                new[] { 261.63f, 329.63f, 392.00f, 493.88f }, // Cmaj7
                new[] { 220.00f, 261.63f, 329.63f, 392.00f }, // Am7
                new[] { 174.61f, 220.00f, 261.63f, 329.63f }, // Fmaj7
                new[] { 196.00f, 246.94f, 293.66f, 392.00f }  // G6
            };
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                int bar = Mathf.Clamp(Mathf.FloorToInt(t), 0, 3);
                float bt = t - bar;
                float env = Mathf.Clamp01(bt * 16f) * Mathf.Exp(-bt * 1.45f);
                float s = 0f;
                float[] ch = chords[bar];
                for (int n = 0; n < ch.Length; n++)
                    s += Mathf.Sin(2f * Mathf.PI * ch[n] * t) * 0.12f;
                // Basse douce + petite melodie cosy
                s += Mathf.Sin(2f * Mathf.PI * (ch[0] * 0.5f) * t) * 0.18f * Mathf.Exp(-bt * 1.2f);
                float melNote = ch[(Mathf.FloorToInt(t * 2f) + bar) % ch.Length] * 2f;
                float mt = (t * 2f) % 1f;
                s += Mathf.Sin(2f * Mathf.PI * melNote * t) * 0.08f * Mathf.Exp(-mt * 4.5f);
                data[i] = Mathf.Clamp(s * (0.65f + 0.35f * env), -0.9f, 0.9f);
            }
            AudioClip clip = AudioClip.Create("Radio_VillageFM_Chill", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        // Station 2 : "Atelier Rock 102.8" (riff guitare power-chords + rythme rock entrainant)
        private static AudioClip CreateRadioRockClip()
        {
            const int sr = 22050;
            const float dur = 4.0f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            float[] riff = { 110f, 110f, 130.81f, 146.83f, 110f, 110f, 164.81f, 146.83f };
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                int step = Mathf.FloorToInt(t * 2f) % riff.Length;
                float st = (t * 2f) % 1f;
                float f = riff[step];
                // Power chord sature legerement (soft clip tanh)
                float raw = Mathf.Sin(2f * Mathf.PI * f * t) + 0.7f * Mathf.Sin(2f * Mathf.PI * f * 1.5f * t) + 0.45f * Mathf.Sin(2f * Mathf.PI * f * 2f * t);
                float guitar = (float)System.Math.Tanh(raw * 1.6) * 0.24f * Mathf.Exp(-st * 2.2f);
                // Kick sur les temps pairs, snare sec sur les impairs
                float beat = (t * 2f) % 1f;
                float kick = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(110f, 45f, beat * 4f) * beat) * Mathf.Exp(-beat * 18f) * 0.30f;
                data[i] = Mathf.Clamp(guitar + kick, -0.9f, 0.9f);
            }
            AudioClip clip = AudioClip.Create("Radio_AtelierRock", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        // Station 3 : "Nuit Synth 106.5" (synthwave 80s : basse pulsee + arpege retro)
        private static AudioClip CreateRadioSynthClip()
        {
            const int sr = 22050;
            const float dur = 4.0f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            float[] arp = { 220f, 261.63f, 329.63f, 440f, 329.63f, 261.63f, 293.66f, 349.23f };
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                int bar = Mathf.FloorToInt(t) % 4;
                float bassF = bar < 2 ? 55f : (bar == 2 ? 65.41f : 73.42f);
                float pulseT = (t * 4f) % 1f;
                // Basse dent-de-scie douce
                float saw = ((t * bassF) % 1f) * 2f - 1f;
                float bass = saw * 0.16f * Mathf.Exp(-pulseT * 3.8f);
                // Arpege synthwave cristallin
                int aIdx = Mathf.FloorToInt(t * 4f) % arp.Length;
                float aF = arp[aIdx] * (bar >= 2 ? 1.122f : 1f);
                float lead = (Mathf.Sin(2f * Mathf.PI * aF * t) + 0.35f * Mathf.Sin(4f * Mathf.PI * aF * t)) * 0.14f * Mathf.Exp(-pulseT * 5.0f);
                // Nappe analogique
                float pad = Mathf.Sin(2f * Mathf.PI * (bassF * 4f) * t) * 0.08f;
                data[i] = Mathf.Clamp(bass + lead + pad, -0.9f, 0.9f);
            }
            AudioClip clip = AudioClip.Create("Radio_NuitSynth", len, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
        private static AudioClip CreateScannerBeepClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.11f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Min(1f, t * 80f) * Mathf.Clamp01((duration - t) * 45f);
                data[i] = Mathf.Sin(2f * Mathf.PI * 2450f * t) * env * 0.45f;
            }
            AudioClip clip = AudioClip.Create("SFX_ScannerBeep", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateAntiTheftAlarmClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.60f;
            int length = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                // Double bip strident de portique antivol (2800 Hz -> 3400 Hz)
                bool pulse = (t < 0.24f) || (t > 0.30f && t < 0.54f);
                float freq = ((int)(t * 16f) % 2 == 0) ? 2850f : 3450f;
                float sig = pulse ? (Mathf.Sin(2f * Mathf.PI * freq * t) * 0.55f + Mathf.Sin(2f * Mathf.PI * freq * 2f * t) * 0.15f) : 0f;
                data[i] = Mathf.Clamp(sig, -1f, 1f);
            }
            AudioClip clip = AudioClip.Create("SFX_AntiTheftAlarm", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
