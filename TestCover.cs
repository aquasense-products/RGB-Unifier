#if UPDATETEST
using System.IO;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace RgbZentrale;

/// <summary>Nur Testversion, „--cover-test datei“: spielt einen stummen Titel mit Cover ab und schaut, ob Windows das Bild wirklich herausgibt.</summary>
public static class CoverTest
{
    public static async Task Run(string file)
    {
        var lines = new List<string>();
        void Is(string what, bool ok) => lines.Add((ok ? "ok      " : "FALSCH  ") + what);
        string dir = Path.GetDirectoryName(Path.GetFullPath(file))!, wav = Path.Combine(dir, "stumm.wav"), png = Path.Combine(dir, "cover.png");
        try
        {
            using (var w = new NAudio.Wave.WaveFileWriter(wav, new NAudio.Wave.WaveFormat(8000, 16, 1))) w.Write(new byte[8000 * 2 * 20], 0, 8000 * 2 * 20);
            using (var bmp = new System.Drawing.Bitmap(200, 200))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp)) { g.Clear(System.Drawing.Color.Red); g.FillRectangle(System.Drawing.Brushes.Blue, 100, 0, 100, 200); }
                bmp.Save(png);
            }
            using var player = new MediaPlayer { IsMuted = true };
            var item = new MediaPlaybackItem(MediaSource.CreateFromStorageFile(await StorageFile.GetFileFromPathAsync(wav)));
            var show = item.GetDisplayProperties();
            show.Type = Windows.Media.MediaPlaybackType.Music;
            show.MusicProperties.Title = "RGBU Testtitel";
            show.Thumbnail = RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(png));
            item.ApplyDisplayProperties(show);
            player.Source = item;
            player.Play();

            NowTrack? track = null;
            for (int i = 0; i < 20 && track?.Key.EndsWith("RGBU Testtitel") != true; i++) { await Task.Delay(300); track = await NowPlaying.ReadAsync(); }
            if (track != null && !track.Key.EndsWith("RGBU Testtitel")) lines.Add("        es läuft gerade etwas anderes, das hat Vorrang");
            Is("Titel kommt von Windows", track?.Key.EndsWith("RGBU Testtitel") == true);
            var image = track == null ? null : await track.Cover();
            Is($"Cover kommt von Windows ({image?.Length ?? 0} Byte)", image?.Length > 0);
            using var colors = new CoverColors();
            await Task.Delay(4500);
            var (a, b) = colors.Apply((1, 2, 3), (1, 2, 3));
            Is($"Farben {a} und {b}", a.G < 60 && b.G < 60 && a != b);
        }
        catch (Exception ex) { Is(ex.ToString(), false); }
        File.WriteAllLines(file, lines);
    }
}
#endif
