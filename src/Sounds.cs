using System;
using System.IO;
using System.Media;
using System.Threading;

namespace BubbleBar
{
    /// <summary>
    /// The sounds a reminder can make. They are calculated here instead of being shipped as recordings, so there is nothing to
    /// download or license. They follow the Windows volume, and Bubble Bar has its own slider in the volume mixer.
    /// </summary>
    static class Sounds
    {
        const int Rate = 44100;

        /// <param name="name">pop, bell or off.</param>
        public static void Play(string name)
        {
            if (name == "off") return;
            // Played on its own thread and waited for there: the sound has to stay in memory until it is over.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { using (var p = new SoundPlayer(new MemoryStream(Wave(name)))) p.PlaySync(); }
                catch (Exception) { }       // no speakers: the card is still on the screen
            });
        }

        /// <summary>The finished sound as a wave file.</summary>
        public static byte[] Wave(string name) { return Pack(name == "bell" ? Bell() : Pop()); }

        /// <summary>Three bubbles coming up, each smaller, higher and softer than the one before.</summary>
        static double[][] Pop()
        {
            var s = Silence(0.75);
            Bubble(s, 0.030, 392, 0.046, 1.00, 0.42);
            Bubble(s, 0.125, 587, 0.038, 0.80, 0.62);
            Bubble(s, 0.205, 880, 0.030, 0.50, 0.50);
            return Finish(s, 0.16, 0.50);
        }

        /// <summary>A bubble, then two warm notes going up, like the bell on a counter when an order is ready.</summary>
        static double[][] Bell()
        {
            var s = Silence(1.7);
            Bubble(s, 0.030, 440, 0.036, 0.55, 0.5);
            Chime(s, 0.085, 783.99, 0.85, 0.42);        // G5
            Chime(s, 0.235, 1046.50, 1.00, 0.58);       // C6
            return Finish(s, 0.22, 0.50);
        }

        static double[][] Silence(double seconds) { int n = (int)(seconds * Rate); return new[] { new double[n], new double[n] }; }

        /// <summary>A real bubble is one pure tone that slides up while it dies away. The slide is what the ear hears as "pop".</summary>
        static void Bubble(double[][] s, double at, double pitch, double ring, double loud, double side)
        {
            int from = (int)(at * Rate); double phase = 0;
            for (int i = 0; from + i < s[0].Length; i++)
            {
                double t = (double)i / Rate;
                if (t > ring * 9) break;
                phase += 2 * Math.PI * pitch * (1 + 1.15 * (1 - Math.Exp(-t / (ring * 1.1)))) / Rate;
                double v = loud * Rise(t, 0.0025) * Math.Exp(-t / ring) * (Math.Sin(phase) + 0.12 * Math.Sin(2 * phase));
                s[0][from + i] += v * Math.Sqrt(1 - side); s[1][from + i] += v * Math.Sqrt(side);
            }
        }

        static void Chime(double[][] s, double at, double pitch, double loud, double side)
        {
            // How high each part of the note is, how loud, and how long it rings. The high parts fade first, which keeps it soft.
            var parts = new[] { new[] { 1, 1, 0.34 }, new[] { 1.003, 0.35, 0.30 }, new[] { 2, 0.22, 0.17 }, new[] { 3.01, 0.10, 0.09 }, new[] { 5.4, 0.04, 0.035 } };
            int from = (int)(at * Rate);
            for (int i = 0; from + i < s[0].Length; i++)
            {
                double t = (double)i / Rate, v = 0;
                foreach (var p in parts) v += p[1] * Math.Exp(-t / p[2]) * Math.Sin(2 * Math.PI * pitch * p[0] * t);
                v *= 0.6 * loud * Rise(t, 0.004);
                s[0][from + i] += v * Math.Sqrt(1 - side); s[1][from + i] += v * Math.Sqrt(side);
            }
        }

        /// <summary>A soft start, so there is no click.</summary>
        static double Rise(double t, double length) { return t >= length ? 1 : 0.5 - 0.5 * Math.Cos(Math.PI * t / length); }

        /// <summary>Adds a little room around the sound, sets how loud it is, and fades the very end to nothing.</summary>
        static double[][] Finish(double[][] s, double room, double peak)
        {
            var delays = new[] { new[] { 1116, 1277, 1422, 1617 }, new[] { 1139, 1300, 1445, 1640 } };
            double top = 0;
            for (int c = 0; c < 2; c++)
            {
                var dry = (double[])s[c].Clone();
                foreach (int d in delays[c])
                {
                    var loop = new double[d]; double soft = 0;
                    for (int i = 0; i < dry.Length; i++)
                    {
                        double heard = loop[i % d];
                        soft += 0.45 * (heard - soft);
                        loop[i % d] = dry[i] + 0.66 * soft;
                        s[c][i] += room * 0.5 * heard;
                    }
                }
                foreach (var v in s[c]) top = Math.Max(top, Math.Abs(v));
            }
            int end = (int)(0.08 * Rate);
            foreach (var side in s)
                for (int i = 0; i < side.Length; i++) side[i] *= peak / top * Math.Min(1, (double)(side.Length - 1 - i) / end);
            return s;
        }

        static byte[] Pack(double[][] s)
        {
            int size = s[0].Length * 4;
            var m = new MemoryStream(); var w = new BinaryWriter(m);
            w.Write("RIFF".ToCharArray()); w.Write(36 + size); w.Write("WAVEfmt ".ToCharArray());
            w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(size);
            for (int i = 0; i < s[0].Length; i++) { w.Write((short)(s[0][i] * 32767)); w.Write((short)(s[1][i] * 32767)); }
            return m.ToArray();
        }
    }
}
