using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Nova.App.Ui;
using Nova.Core.Media;

namespace Nova.App.Media;

/// <summary>Los mandos: qué suena, por dónde va, volumen y pistas. Hay una en la ventana y otra sobre el vídeo a pantalla completa.</summary>
sealed class PlayerBar : UserControl
{
    readonly MediaWindow window; readonly Border cover = new() { Width = 46, Height = 46, CornerRadius = new(8) }; readonly TextBlock title = Make.Text("", 13, bold: true), about = Make.Text("", 12, dim: true), at = Make.Text("0:00", 11.5, dim: true), total = Make.Text("0:00", 11.5, dim: true);
    readonly Slider seek = new() { Maximum = 1, IsMoveToPointEnabled = true, SmallChange = 5, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center }, volume = new() { Maximum = 1, Width = 92, IsMoveToPointEnabled = true, SmallChange = 0.05, LargeChange = 0.1, VerticalAlignment = VerticalAlignment.Center };
    readonly Button play, shuffle, repeat, mute, heart, full, tracks; bool updating, dragging; MediaItem? shown;

    public PlayerBar(MediaWindow window)
    {
        this.window = window; static MediaSettings S() => App.Settings.Media; AutomationProperties.SetName(seek, "Posición"); AutomationProperties.SetName(volume, "Volumen");
        play = Make.Icon("\uE768", "Reproducir o pausar (Espacio)", Player.Toggle, 18); shuffle = Make.Icon("\uE8B1", "Orden aleatorio", () => { S().Shuffle ^= true; App.SaveSettings(); Draw(); }, 13); repeat = Make.Icon("\uE8EE", "Repetir", () => { S().Repeat = (S().Repeat + 1) % 3; App.SaveSettings(); Draw(); }, 13);
        mute = Make.Icon("\uE767", "Silenciar (M)", () => Player.Muted ^= true, 14); heart = Make.Icon("\uEB51", "Favorito", () => { if (Player.Current is { } i) Library.ToggleFavorite(i); Draw(); }, 14); full = Make.Icon("\uE740", "Pantalla completa (F)", window.ToggleFullscreen, 14); tracks = Make.Icon("\uED1E", "Subtítulos, audio y velocidad", () => TrackMenu().OpenBelow(tracks!), 15);
        var queue = Make.Icon("\uE90B", "Lo que viene después", window.ShowQueue, 14); var close = Make.Icon("\uE711", "Dejar de reproducir", () => { window.SetFullscreen(false); Player.Stop(); }, 11);
        var now = new DockPanel { Children = { cover, heart } }; DockPanel.SetDock(cover, Dock.Left); DockPanel.SetDock(heart, Dock.Right); foreach (var t in new[] { title, about }) t.TextTrimming = TextTrimming.CharacterEllipsis; var words = Make.Column(1, title, about); words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new(12, 0, 8, 0); now.Children.Add(words);
        cover.Cursor = words.Cursor = Cursors.Hand; words.Background = System.Windows.Media.Brushes.Transparent; cover.MouseLeftButtonUp += (_, _) => window.ShowPlaying(); words.MouseLeftButtonUp += (_, _) => window.ShowPlaying();
        var buttons = Make.Row(4, shuffle, Make.Icon("\uE892", "Anterior", Player.Previous), play, Make.Icon("\uE893", "Siguiente", () => Player.Next()), repeat); buttons.HorizontalAlignment = HorizontalAlignment.Center;
        var line = new DockPanel { Children = { at, total, seek } }; at.Width = total.Width = 52; at.TextAlignment = TextAlignment.Right; DockPanel.SetDock(at, Dock.Left); DockPanel.SetDock(total, Dock.Right); seek.Margin = new(8, 0, 8, 0); var middle = Make.Column(0, buttons, line); middle.VerticalAlignment = VerticalAlignment.Center;
        var side = Make.Row(2, tracks, queue, mute, volume, full, close); side.HorizontalAlignment = HorizontalAlignment.Right; side.VerticalAlignment = VerticalAlignment.Center;
        var g = new Grid { Margin = new(14, 8, 10, 8) }; foreach (var w in new[] { 1.0, 1.5, 1.0 }) g.ColumnDefinitions.Add(new() { Width = new(w, GridUnitType.Star) }); g.ColumnDefinitions[2].MinWidth = 270; Grid.SetColumn(middle, 1); Grid.SetColumn(side, 2); g.Children.Add(now); g.Children.Add(middle); g.Children.Add(side); Content = g;
        seek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => dragging = true)); seek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => { dragging = false; Player.Seek(seek.Value); }));
        seek.ValueChanged += (_, e) => { if (updating) return; if (dragging) at.Text = MediaWindow.Time(e.NewValue); else Player.Seek(e.NewValue); }; volume.ValueChanged += (_, e) => { if (updating) return; Player.Volume = e.NewValue; Icons(); }; volume.MouseWheel += (_, e) => { Player.Volume += e.Delta > 0 ? 0.05 : -0.05; Draw(); }; volume.LostMouseCapture += (_, _) => App.SaveSettings();
        foreach (var s in new[] { seek, volume }) s.Focusable = false; // las flechas son de la ventana
        Loaded += (_, _) => { Player.Changed += Draw; Player.Tick += Step; Library.Changed += Draw; Draw(); }; Unloaded += (_, _) => { Player.Changed -= Draw; Player.Tick -= Step; Library.Changed -= Draw; };
    }
    static void Set(Button b, string glyph, bool on, string name) { ((TextBlock)b.Content).Text = glyph; ((TextBlock)b.Content).SetResourceReference(ForegroundProperty, on ? "Accent" : "Text"); AutomationProperties.SetName(b, name); b.ToolTip = name; }
    void Icons() => Set(mute, Player.Muted || Player.Volume < 0.005 ? "\uE74F" : Player.Volume < 0.4 ? "\uE993" : "\uE767", false, Player.Muted ? "Quitar el silencio (M)" : "Silenciar (M)");
    public void Draw()
    {
        if (Player.Current is not { } i) return; var s = App.Settings.Media; title.Text = i.Title; about.Text = Player.Error ?? i.Subtitle; about.SetResourceReference(ForegroundProperty, Player.Error is null ? "Dim" : "Accent"); about.ToolTip = Player.Error;
        if (shown != i) { shown = i; Covers.Into(cover, i, 96, MediaWindow.GlyphOf(i.Kind)); }
        Set(play, Player.Playing ? "\uE769" : "\uE768", false, Player.Playing ? "Pausar (Espacio)" : "Reproducir (Espacio)"); Set(shuffle, "\uE8B1", s.Shuffle, s.Shuffle ? "Orden aleatorio: sí" : "Orden aleatorio: no"); Set(repeat, s.Repeat == 2 ? "\uE8ED" : "\uE8EE", s.Repeat > 0, s.Repeat switch { 0 => "Repetir: no", 1 => "Repetir: todo", _ => "Repetir: la misma" }); bool fav = Library.IsFavorite(i); Set(heart, fav ? "\uEB52" : "\uEB51", fav, fav ? "Quitar de favoritos" : "Añadir a favoritos");
        Set(full, window.IsFullscreen ? "\uE73F" : "\uE740", false, window.IsFullscreen ? "Salir de pantalla completa (F)" : "Pantalla completa (F)"); full.Visibility = tracks.Visibility = Player.IsVideo ? Visibility.Visible : Visibility.Collapsed; Icons(); updating = true; volume.Value = Player.Volume; updating = false; Step();
    }
    void Step() { if (dragging) return; updating = true; seek.Maximum = Math.Max(1, Player.Length); seek.Value = Player.Position; updating = false; at.Text = MediaWindow.Time(Player.Position); total.Text = MediaWindow.Time(Player.Length); }

    ContextMenu TrackMenu()
    {
        var subs = Player.Subtitles(); var voices = Player.Voices(); double speed = Player.Speed; var items = new List<object?>();
        items.Add(Make.Item("Sin subtítulos", () => Player.SetSubtitle(-1), check: subs.All(s => !s.On))); for (int n = 0; n < subs.Count; n++) { int k = n; items.Add(Make.Item(subs[k].Name, () => Player.SetSubtitle(k), check: subs[k].On)); }
        if (voices.Count > 1) { items.Add(new Separator()); for (int n = 0; n < voices.Count; n++) { int k = n; items.Add(Make.Item(voices[k].Name, () => Player.SetVoice(k), "\uE8D6", check: voices[k].On)); } }
        items.Add(new Separator()); items.Add(Make.Sub("Velocidad", "\uEC4A", [.. new[] { 0.5, 0.75, 1, 1.25, 1.5, 2 }.Select(v => Make.Item(v == 1 ? "Normal" : $"{v:0.##}×", () => Player.Speed = v, check: Math.Abs(v - speed) < 0.01))])); return Make.Menu([.. items]);
    }
}
