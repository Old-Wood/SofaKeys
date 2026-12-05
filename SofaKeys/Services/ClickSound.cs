using System;
using System.IO;
using System.Windows.Media;

namespace SofaKeys.Services
{
    /// <summary>
    /// Short key click. The sound is generated once and saved to the app's local folder,
    /// then played from a small pool of players so fast typing doesn't cut clicks off.
    /// </summary>
    internal sealed class ClickSound
    {
        private readonly MediaPlayer[] _players = new MediaPlayer[4];
        private int _next;
        private bool _ready;

        public ClickSound()
        {
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SofaKeys");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "click.wav");
                if (!File.Exists(path)) File.WriteAllBytes(path, BuildWav());
                var uri = new Uri(path);
                for (int i = 0; i < _players.Length; i++)
                {
                    _players[i] = new MediaPlayer();
                    _players[i].Open(uri);
                }
                _ready = true;
            }
            catch
            {
                _ready = false;
            }
        }

        public void Play(double volume)
        {
            if (!_ready || volume <= 0) return;
            try
            {
                var p = _players[_next];
                _next = (_next + 1) % _players.Length;
                p.Volume = volume;
                p.Position = TimeSpan.Zero;
                p.Play();
            }
            catch
            {
                // Sound is a nicety; never let it break typing.
            }
        }

        /// <summary>A 35 ms soft "tock": a short decaying tone with a little noise. 16-bit mono, 44.1 kHz.</summary>
        private static byte[] BuildWav()
        {
            const int rate = 44100;
            int samples = rate * 35 / 1000;
            var rng = new Random(7);
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            int dataBytes = samples * 2;
            w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(dataBytes);
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate;
                double env = Math.Exp(-t * 160);
                double tone = Math.Sin(2 * Math.PI * 1700 * t) * 0.55 + Math.Sin(2 * Math.PI * 520 * t) * 0.35;
                double noise = (rng.NextDouble() * 2 - 1) * 0.25 * Math.Exp(-t * 400);
                short s = (short)(Math.Clamp((tone + noise) * env, -1, 1) * 22000);
                w.Write(s);
            }
            w.Flush();
            return ms.ToArray();
        }
    }
}
