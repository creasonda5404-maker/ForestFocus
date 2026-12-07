using System;
using System.Collections.Generic;
using System.IO;

namespace ForestFocus.Audio
{
    public enum SoundTheme { ForestChimes, SoftMarimba, MorningGarden }

    public enum SoundEvent { SessionStart, IntervalComplete, BreakComplete, HourMilestone, SessionEnd, TimerDone }

    /// <summary>
    /// Original, locally synthesized sound identity (no samples, no external assets).
    /// Additive synthesis with soft raised-cosine attacks and exponential releases, a gentle low-pass,
    /// a small Schroeder reverb for warmth, and peak normalization to a comfortable -7 dBFS so nothing clips.
    /// </summary>
    public static class SoundSynth
    {
        public const int SampleRate = 44100;
        public const double TargetPeak = 0.45; // about -7 dBFS before user volume

        private sealed class Voice
        {
            public double[] Ratios;
            public double[] Amps;
            public double[] Decays;     // seconds (time constant)
            public double Attack;       // seconds
            public double MalletNoise;  // soft transient amount
            public double MalletDecay;
            public double Vibrato;      // cents
            public double Reverb;       // wet mix
            public double LowPassHz;
            public double Breeze;       // airy texture amount
        }

        private static Voice VoiceFor(SoundTheme t)
        {
            switch (t)
            {
                case SoundTheme.SoftMarimba:
                    return new Voice
                    {
                        Ratios = new[] { 1.0, 3.93, 9.8 },
                        Amps = new[] { 1.0, 0.22, 0.035 },
                        Decays = new[] { 0.55, 0.16, 0.05 },
                        Attack = 0.004, MalletNoise = 0.05, MalletDecay = 0.012,
                        Vibrato = 0, Reverb = 0.14, LowPassHz = 4200, Breeze = 0,
                    };
                case SoundTheme.MorningGarden:
                    return new Voice
                    {
                        Ratios = new[] { 1.0, 2.0, 3.0, 4.16 },
                        Amps = new[] { 1.0, 0.28, 0.08, 0.035 },
                        Decays = new[] { 1.2, 0.7, 0.4, 0.22 },
                        Attack = 0.012, MalletNoise = 0.0, MalletDecay = 0.01,
                        Vibrato = 4, Reverb = 0.26, LowPassHz = 5200, Breeze = 0.035,
                    };
                default: // ForestChimes: hollow wooden/bamboo chime with light inharmonic partials
                    return new Voice
                    {
                        Ratios = new[] { 1.0, 2.76, 5.40, 8.93 },
                        Amps = new[] { 1.0, 0.30, 0.08, 0.025 },
                        Decays = new[] { 1.1, 0.55, 0.25, 0.12 },
                        Attack = 0.006, MalletNoise = 0.025, MalletDecay = 0.008,
                        Vibrato = 0, Reverb = 0.22, LowPassHz = 4800, Breeze = 0,
                    };
            }
        }

        private static int RootFor(SoundTheme t)
        {
            switch (t)
            {
                case SoundTheme.SoftMarimba: return 60;   // C4 - marimba sounds warm low
                case SoundTheme.MorningGarden: return 74; // D5 - glassy but not shrill
                default: return 69;                       // A4
            }
        }

        private struct N
        {
            public double T; public int Semi; public double Gain;
            public N(double t, int semi, double gain) { T = t; Semi = semi; Gain = gain; }
        }

        private static N[] Score(SoundEvent e)
        {
            switch (e)
            {
                case SoundEvent.SessionStart: // delicate, optimistic two-note rise (a fifth)
                    return new[] { new N(0.00, 0, 0.75), new N(0.17, 7, 1.0) };
                case SoundEvent.IntervalComplete: // peaceful, softly descending invitation to rest
                    return new[] { new N(0.00, 12, 0.85), new N(0.34, 9, 0.75), new N(0.70, 4, 0.7) };
                case SoundEvent.BreakComplete: // warm three-note rising reward + faint shimmer
                    return new[] { new N(0.00, 4, 0.72), new N(0.13, 7, 0.84), new N(0.26, 12, 1.0), new N(0.27, 19, 0.12) };
                case SoundEvent.HourMilestone: // short celebratory melody resolving IV -> I
                    return new[]
                    {
                        new N(0.00, 0, 0.7), new N(0.14, 4, 0.75), new N(0.28, 7, 0.8), new N(0.42, 12, 0.9),
                        new N(0.70, 5, 0.45), new N(0.70, 9, 0.5), new N(0.71, 12, 0.55),
                        new N(1.15, 4, 0.5), new N(1.15, 7, 0.55), new N(1.16, 12, 0.7), new N(1.17, 16, 0.2),
                    };
                case SoundEvent.TimerDone: // the free timer and reminders: a soft bell, down and back up, that asks without pressing
                    return new[] { new N(0.00, 12, 0.8), new N(0.24, 7, 0.62), new N(0.48, 12, 0.9), new N(0.49, 19, 0.1) };
                default: // SessionEnd: warm descending close settling on a soft low chord
                    return new[]
                    {
                        new N(0.00, 7, 0.7), new N(0.24, 4, 0.65), new N(0.48, 2, 0.6),
                        new N(0.78, -12, 0.35), new N(0.79, 0, 0.6), new N(0.80, 4, 0.45), new N(0.81, 7, 0.35),
                    };
            }
        }

        private static double MidiToHz(int midi) { return 440.0 * Math.Pow(2, (midi - 69) / 12.0); }

        /// <summary>Render a normalized mono buffer (peak = TargetPeak).</summary>
        public static float[] Render(SoundTheme theme, SoundEvent ev)
        {
            Voice v = VoiceFor(theme);
            int root = RootFor(theme);
            N[] score = Score(ev);
            double maxDecay = 0;
            foreach (double d in v.Decays) maxDecay = Math.Max(maxDecay, d);
            double last = 0;
            foreach (N n in score) last = Math.Max(last, n.T);
            double length = last + maxDecay * 3.2 + 0.4;
            var buf = new double[(int)(length * SampleRate)];
            var rng = new Random(1234 + (int)theme * 17 + (int)ev);

            foreach (N n in score)
            {
                double f = MidiToHz(root + n.Semi);
                AddNote(buf, v, f, n.T, n.Gain, rng);
            }
            if (v.Breeze > 0) AddBreeze(buf, v.Breeze, rng);

            LowPass(buf, v.LowPassHz);
            if (v.Reverb > 0) Reverb(buf, v.Reverb);
            HighPass(buf, 60);

            // trim trailing near-silence, fade out tail
            double peak = 0;
            for (int i = 0; i < buf.Length; i++) peak = Math.Max(peak, Math.Abs(buf[i]));
            if (peak <= 0) peak = 1;
            int end = buf.Length;
            double floor = peak * 0.004;
            while (end > SampleRate / 2 && Math.Abs(buf[end - 1]) < floor) end--;
            end = Math.Min(buf.Length, end + SampleRate / 20);
            int fade = Math.Min(end, (int)(0.12 * SampleRate));
            var outBuf = new float[end];
            double g = TargetPeak / peak;
            for (int i = 0; i < end; i++)
            {
                double s = buf[i] * g;
                int fromEnd = end - i;
                if (fromEnd < fade) s *= 0.5 - 0.5 * Math.Cos(Math.PI * fromEnd / fade);
                outBuf[i] = (float)s;
            }
            return outBuf;
        }

        private static void AddNote(double[] buf, Voice v, double f, double t0, double gain, Random rng)
        {
            int start = (int)(t0 * SampleRate);
            for (int p = 0; p < v.Ratios.Length; p++)
            {
                double pf = f * v.Ratios[p];
                if (pf > 9000) continue; // never anything shrill
                double amp = v.Amps[p] * gain;
                if (pf > 3500) amp *= 3500 / pf; // gentle extra roll-off on high partials
                double tau = v.Decays[p] * (p == 0 ? 1.0 : Math.Max(0.5, 600.0 / Math.Max(600.0, pf / v.Ratios[p] * 1.0)));
                int len = (int)(tau * 6.5 * SampleRate);
                double phase = rng.NextDouble() * 0.2;
                double w = 2 * Math.PI * pf / SampleRate;
                for (int i = 0; i < len; i++)
                {
                    int idx = start + i;
                    if (idx >= buf.Length) break;
                    double t = (double)i / SampleRate;
                    double att = t < v.Attack ? 0.5 - 0.5 * Math.Cos(Math.PI * t / v.Attack) : 1.0;
                    double env = att * Math.Exp(-t / tau);
                    double vib = v.Vibrato > 0 ? Math.Sin(2 * Math.PI * 5.0 * t) * (Math.Pow(2, v.Vibrato / 1200.0) - 1) * Math.Min(1, t / 0.3) : 0;
                    phase += w * (1 + vib);
                    buf[idx] += amp * env * Math.Sin(phase);
                }
            }
            if (v.MalletNoise > 0)
            {
                // soft wooden "tok": low-passed noise burst with a smooth envelope
                int len = (int)(v.MalletDecay * 6 * SampleRate);
                double lp = 0, a = 0.18;
                for (int i = 0; i < len; i++)
                {
                    int idx = start + i;
                    if (idx >= buf.Length) break;
                    double t = (double)i / SampleRate;
                    double att = t < 0.0015 ? t / 0.0015 : 1.0;
                    lp += a * ((rng.NextDouble() * 2 - 1) - lp);
                    buf[idx] += v.MalletNoise * gain * att * Math.Exp(-t / v.MalletDecay) * lp * 3;
                }
            }
        }

        private static void AddBreeze(double[] buf, double amount, Random rng)
        {
            // very quiet, slowly swelling airy texture (filtered noise) under the melody
            double b1 = 0, b2 = 0;
            int n = buf.Length;
            for (int i = 0; i < n; i++)
            {
                double white = rng.NextDouble() * 2 - 1;
                b1 += 0.02 * (white - b1);
                b2 += 0.02 * (b1 - b2);
                double env = Math.Sin(Math.PI * Math.Min(1.0, i / (n * 0.8)));
                buf[i] += amount * env * env * b2 * 6;
            }
        }

        private static void LowPass(double[] buf, double hz)
        {
            double rc = 1.0 / (2 * Math.PI * hz), dt = 1.0 / SampleRate, a = dt / (rc + dt);
            double y = 0, y2 = 0;
            for (int i = 0; i < buf.Length; i++)
            {
                y += a * (buf[i] - y);
                y2 += a * (y - y2); // two poles for a soft 12 dB/oct slope
                buf[i] = y2;
            }
        }

        private static void HighPass(double[] buf, double hz)
        {
            double rc = 1.0 / (2 * Math.PI * hz), dt = 1.0 / SampleRate, a = rc / (rc + dt);
            double prevX = 0, y = 0;
            for (int i = 0; i < buf.Length; i++)
            {
                double x = buf[i];
                y = a * (y + x - prevX);
                prevX = x;
                buf[i] = y;
            }
        }

        private static void Reverb(double[] buf, double wet)
        {
            int[] combMs = { 297, 371, 411, 437 };
            double[] fb = { 0.80, 0.78, 0.76, 0.74 };
            var outp = new double[buf.Length];
            for (int c = 0; c < combMs.Length; c++)
            {
                int d = combMs[c] * SampleRate / 10000;
                var line = new double[d];
                int pos = 0; double damp = 0;
                for (int i = 0; i < buf.Length; i++)
                {
                    double y = line[pos];
                    damp = y * 0.6 + damp * 0.4;
                    line[pos] = buf[i] + damp * fb[c];
                    pos = (pos + 1) % d;
                    outp[i] += y * 0.25;
                }
            }
            int[] apMs = { 50, 17 };
            foreach (int ms in apMs)
            {
                int d = ms * SampleRate / 10000;
                var line = new double[d];
                int pos = 0;
                for (int i = 0; i < outp.Length; i++)
                {
                    double bufOut = line[pos];
                    double x = outp[i];
                    line[pos] = x + bufOut * 0.5;
                    outp[i] = bufOut - x * 0.5;
                    pos = (pos + 1) % d;
                }
            }
            for (int i = 0; i < buf.Length; i++) buf[i] = buf[i] * (1 - wet * 0.5) + outp[i] * wet;
        }

        /// <summary>16-bit PCM mono WAV. gain is applied linearly and hard-limited to avoid any clipping.</summary>
        public static byte[] ToWav(float[] samples, double gain)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                int dataLen = samples.Length * 2;
                w.Write(new[] { 'R', 'I', 'F', 'F' });
                w.Write(36 + dataLen);
                w.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(SampleRate);
                w.Write(SampleRate * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(new[] { 'd', 'a', 't', 'a' });
                w.Write(dataLen);
                for (int i = 0; i < samples.Length; i++)
                {
                    double s = samples[i] * gain;
                    if (s > 0.98) s = 0.98;
                    if (s < -0.98) s = -0.98;
                    w.Write((short)Math.Round(s * 32767));
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        public static double PeakOf(float[] s)
        {
            double p = 0;
            foreach (float x in s) p = Math.Max(p, Math.Abs(x));
            return p;
        }
    }
}

