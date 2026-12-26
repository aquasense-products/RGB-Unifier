using System.IO;
using System.Windows;

namespace RgbZentrale;

/// <summary>Seit 1.12: Favoriten der Reihe nach abspielen, Farben eines eigenen Effekts aus einem Bild.</summary>
public partial class MainWindow
{
    // ======================================================================
    // Favoriten abwechseln
    // ======================================================================

    private string _loopKey = "";       // Effekt, dessen Zeit gerade läuft
    private DateTime _loopSince;
    private static readonly Random Dice = new();

    private List<string> LoopKeys() => AllKeys().Where(IsFavorite).ToList();

    /// <summary>Jede Sekunde. Wer selbst einen Effekt wählt, sieht ihn die volle Zeit; Pausen (Licht aus, Bearbeiten …) zählen nicht mit.</summary>
    private void LoopTick(DateTime now)
    {
        bool pause = !_settings.FavoritesLoop || _engine.Off || _engine.Active != null || _editing != null || _picking || _target != null;
        if (pause || CurrentKey != _loopKey || now < _loopSince)
        {
            _loopKey = CurrentKey;
            _loopSince = now;
            return;
        }
        if ((now - _loopSince).TotalMinutes < _settings.FavoritesLoopMinutes) return;
        var keys = LoopKeys();
        if (keys.Count < 2) return;

        int i = keys.IndexOf(CurrentKey);
        if (_settings.FavoritesLoopShuffle) keys.Remove(CurrentKey);
        string next = _settings.FavoritesLoopShuffle ? keys[Dice.Next(keys.Count)] : keys[(i + 1) % keys.Count];
        Checkpoint();   // eigene Änderungen von eben bleiben ein Schritt …
        PickTile(next);
        Rebase();       // … der Wechsel selbst ist keiner, sonst wäre „Rückgängig“ nach einem Abend voll davon
        _loopKey = CurrentKey;
        _loopSince = now;
    }

    private void Loop_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.FavoritesLoop = LoopCheck.IsChecked == true;
        _settings.FavoritesLoopShuffle = LoopShuffleCheck.IsChecked == true;
        LoopToUi();
        SaveSoon();
    }

    private void LoopMinutes_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LoopMinutesValue == null) return;
        LoopMinutesValue.Text = $"{e.NewValue:0} min";
        if (_loading) return;
        _settings.FavoritesLoopMinutes = (int)e.NewValue;
        SaveSoon();
    }

    private void LoopToUi()
    {
        bool was = _loading;
        _loading = true;
        LoopCheck.IsChecked = _settings.FavoritesLoop;
        LoopShuffleCheck.IsChecked = _settings.FavoritesLoopShuffle;
        LoopSlider.Value = _settings.FavoritesLoopMinutes = Math.Clamp(_settings.FavoritesLoopMinutes, 1, 60);
        LoopMinutesValue.Text = $"{LoopSlider.Value:0} min";
        LoopOptions.Visibility = _settings.FavoritesLoop ? Visibility.Visible : Visibility.Collapsed;
        int n = LoopKeys().Count;
        LoopStatus.Text = n < 2 ? Loc.T("Dafür brauchst du mindestens zwei Favoriten: auf einer Effekt-Kachel den Stern anklicken.")
            : Loc.F($"{n} Favoriten wechseln sich ab. Wählst du selbst einen Effekt, läuft er erst die volle Zeit.");
        _loading = was;
    }

    // ======================================================================
    // Farben aus einem Bild
    // ======================================================================

    /// <summary>Bild auswählen und seine Farben übernehmen. false = abgebrochen oder nicht lesbar.</summary>
    private bool ColorsFromImage(CustomEffect effect)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Farben aus einem Bild"), Filter = Loc.T("Bilder") + "|" + ImagePalette.Filter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        return dialog.ShowDialog(this) == true && UseImage(effect, dialog.FileName);
    }

    private bool UseImage(CustomEffect effect, string file)
    {
        try
        {
            effect.Colors = ImagePalette.FromFile(file, CustomEffect.MaxColors);
            return true;
        }
        catch (Exception ex)
        {
            DiagLog.Add("Farben aus Bild", ex);
            ShowOsd(Loc.T("Das Bild ließ sich nicht lesen."), Path.GetFileName(file));
            return false;
        }
    }
}
