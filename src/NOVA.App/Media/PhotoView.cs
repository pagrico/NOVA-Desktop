using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nova.App.Ui;
using Nova.Core;
using Nova.Core.Files;
using Nova.Core.Media;

namespace Nova.App.Media;

/// <summary>Una foto a lo grande, con las de al lado ya preparadas.</summary>
sealed class PhotoView : Grid
{
    const int Limit = 3200;
    readonly MediaWindow window; readonly IReadOnlyList<MediaItem> photos; readonly ZoomPicture picture = new(); readonly TextBlock name = Make.Text("", 13, bold: true), about = Make.Text("", 12, dim: true), failed = Make.Text("", 14, dim: true); readonly Border bar; readonly Button heart, slides; readonly DispatcherTimer show, idle;
    readonly Dictionary<int, Task<(BitmapImage Image, int W, int H, int Turn)>> ready = []; int at;

    public PhotoView(MediaWindow window, IReadOnlyList<MediaItem> photos, int start)
    {
        (this.window, this.photos, at) = (window, photos, start); heart = Make.Icon("\uEB51", "Favorito", Favorite); slides = Make.Icon("\uE768", "Presentación (S)", Slides);
        failed.HorizontalAlignment = HorizontalAlignment.Center; failed.VerticalAlignment = VerticalAlignment.Center; var info = Make.Column(1, name, about); info.VerticalAlignment = VerticalAlignment.Center; info.Margin = new(14, 0, 20, 0); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var buttons = Make.Row(2, Make.Icon("\uE76B", "Anterior", () => Move(-1)), slides, Make.Icon("\uE76C", "Siguiente", () => Move(1)), Make.Icon("\uE71F", "Alejar", () => picture.Zoom(1 / 1.3)), Make.Icon("\uE8A3", "Acercar", () => picture.Zoom(1.3)), Make.Icon("\uE7AD", "Girar la vista (R)", picture.Turn), heart, Make.Icon("\uE740", "Pantalla completa (F)", window.ToggleFullscreen), Make.Icon("\uE712", "Más", () => { if (photos.Count > 0) window.PhotoMenu(photos[at]).IsOpen = true; }));
        bar = new() { Child = Make.Sides(info, buttons), Padding = new(6), CornerRadius = new(12), Margin = new(16, 8, 16, 14), VerticalAlignment = VerticalAlignment.Bottom }; bar.Res(Border.BackgroundProperty, "Panel"); picture.Margin = new(12, 0, 12, 74); Children.Add(picture); Children.Add(failed); Children.Add(bar);
        show = new(TimeSpan.FromSeconds(Math.Clamp(App.Settings.Media.SlideSeconds, 1, 60)), DispatcherPriority.Background, (_, _) => Move(1), Dispatcher); show.Stop(); idle = new(TimeSpan.FromSeconds(2.5), DispatcherPriority.Background, (_, _) => { if (!window.IsFullscreen || bar.IsMouseOver) return; bar.Visibility = Visibility.Hidden; Cursor = Cursors.None; idle!.Stop(); }, Dispatcher); idle.Stop();
        MouseMove += (_, e) => { var p = e.GetPosition(this); if (p == last) return; last = p; Wake(); }; window.FullscreenChanged += Full; ContextMenu = new(); ContextMenuOpening += (_, e) => { e.Handled = true; if (photos.Count > 0) window.PhotoMenu(photos[at]).IsOpen = true; }; Library.Changed += Heart; _ = LoadAsync(); Full();
    }
    Point last;
    void Wake() { bar.Visibility = Visibility.Visible; Cursor = null; idle.Stop(); if (window.IsFullscreen) idle.Start(); }
    void Full() { picture.Margin = window.IsFullscreen ? new(0) : new(12, 0, 12, 74); Background = window.IsFullscreen ? Brushes.Black : Brushes.Transparent; Wake(); }
    public void Stop() { show.Stop(); idle.Stop(); window.FullscreenChanged -= Full; Library.Changed -= Heart; ready.Clear(); }

    void Move(int by) { if (photos.Count < 2) return; at = (at + by + photos.Count) % photos.Count; if (show.IsEnabled) { show.Stop(); show.Start(); } _ = LoadAsync(); }
    void Slides() { if (show.IsEnabled) show.Stop(); else show.Start(); ((TextBlock)slides.Content).Text = show.IsEnabled ? "\uE769" : "\uE768"; }
    void Favorite() { if (photos.Count > 0) Library.ToggleFavorite(photos[at]); }
    void Heart() { if (photos.Count == 0) return; bool on = Library.IsFavorite(photos[at]); ((TextBlock)heart.Content).Text = on ? "\uEB52" : "\uEB51"; ((TextBlock)heart.Content).SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "Text"); }

    Task<(BitmapImage Image, int W, int H, int Turn)> Get(int i) { if (!ready.TryGetValue(i, out var t)) { var path = photos[i].Path; ready[i] = t = Task.Run(() => Pictures.Load(path, Limit)); _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted); } return t; }
    async Task LoadAsync()
    {
        if (photos.Count == 0) return; int mine = at; var i = photos[mine]; name.Text = i.Title; about.Text = $"{mine + 1:N0} de {photos.Count:N0}"; Heart();
        try
        {
            var (image, w, h, turn) = await Get(mine); if (mine != at) return; failed.Text = ""; picture.Show(image, turn); if (turn is 90 or 270) (w, h) = (h, w); about.Text = string.Join("  ·  ", (string[])[$"{mine + 1:N0} de {photos.Count:N0}", i.Date.ToString("d MMM yyyy, HH:mm"), $"{w} × {h}", Format.Size(i.Size)]);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (mine != at) return; Log.Info($"Foto: {ex.Message}"); picture.Show(null, 0); failed.Text = "Windows no puede leer esta foto."; }
        // Las de al lado; las demás se sueltan.
        foreach (var k in ready.Keys.Where(k => Math.Min(Math.Abs(k - at), photos.Count - Math.Abs(k - at)) > 1).ToList()) ready.Remove(k); if (photos.Count > 1) { _ = Get((at + 1) % photos.Count); _ = Get((at - 1 + photos.Count) % photos.Count); }
    }
    /// <returns>true si la tecla se ha usado.</returns>
    public bool HandleKey(Key k)
    {
        switch (k)
        {
            case Key.Right or Key.PageDown: Move(1); return true; case Key.Left or Key.PageUp: Move(-1); return true; case Key.Home: at = 0; _ = LoadAsync(); return true; case Key.End: at = Math.Max(0, photos.Count - 1); _ = LoadAsync(); return true;
            case Key.OemPlus or Key.Add: picture.Zoom(1.3); return true; case Key.OemMinus or Key.Subtract: picture.Zoom(1 / 1.3); return true; case Key.R: picture.Turn(); return true; case Key.S: Slides(); return true; default: return false;
        }
    }
}
