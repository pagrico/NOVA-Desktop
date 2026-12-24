using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Nova.Core;
using Nova.Core.Media;
using Windows.Foundation.Collections;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace Nova.App.Media;

/// <summary>El único reproductor de NOVA. Con el motor de Windows: usa la gráfica y responde a las teclas multimedia y al widget. No existe hasta que se reproduce algo.</summary>
static class Player
{
    static MediaPlayer? engine; static MediaPlaybackItem? open; static MediaSource? source; static DispatcherTimer? clock; static int failures; static double resume;
    static readonly List<MediaItem> queue = []; static int index = -1;
    static MediaSettings S => App.Settings.Media; static Dispatcher Ui => Application.Current.Dispatcher;

    public static IReadOnlyList<MediaItem> Queue => queue; public static int Index => index;
    public static MediaItem? Current => index >= 0 && index < queue.Count ? queue[index] : null;
    public static bool Playing { get; private set; }
    /// <summary>Por qué no se puede reproducir lo actual; null si va bien.</summary>
    public static string? Error { get; private set; }
    /// <summary>Cambia lo que suena, o si suena. En el hilo de la interfaz.</summary>
    public static event Action? Changed;
    /// <summary>Cada medio segundo mientras suena.</summary>
    public static event Action? Tick;
    /// <summary>Los subtítulos que tocan ahora.</summary>
    public static event Action<string>? Subtitle;
    public static MediaPlayer Engine => engine ??= Create();

    static MediaPlayer Create()
    {
        var p = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media, Volume = S.Volume }; var c = p.CommandManager; c.NextBehavior.EnablingRule = c.PreviousBehavior.EnablingRule = MediaCommandEnablingRule.Always;
        c.NextReceived += (_, e) => { e.Handled = true; Ui.BeginInvoke(() => Next()); }; c.PreviousReceived += (_, e) => { e.Handled = true; Ui.BeginInvoke(Previous); };
        p.PlaybackSession.PlaybackStateChanged += (s, _) => { bool on = s.PlaybackState is MediaPlaybackState.Playing or MediaPlaybackState.Buffering or MediaPlaybackState.Opening; Ui.BeginInvoke(() => { if (on == Playing) return; Playing = on; if (!on) Remember(); Raise(); }); };
        p.MediaOpened += (s, _) => Ui.BeginInvoke(() => { failures = 0; if (Current is { } now) Library.Seen(now, 0, 0, start: true); if (resume > 0) { s.PlaybackSession.Position = TimeSpan.FromSeconds(resume); resume = 0; } Tracks(); Raise(); });
        p.MediaEnded += (_, _) => Ui.BeginInvoke(() => { if (Current is { } i) Library.Seen(i, 0, 0); Next(auto: true); });
        p.MediaFailed += (_, e) => Ui.BeginInvoke(() => { Log.Info($"No se pudo reproducir: {e.Error}"); Error = File.Exists(Current?.Path) ? "Windows no tiene el códec de este archivo, o está dañado." : "El archivo ya no está ahí, o su disco no está conectado."; Playing = false; Raise(); if (Current?.Kind == MediaKind.Song && ++failures < queue.Count && failures < 20 && index < queue.Count - 1) Next(auto: true); });
        clock = new(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => { if (!Playing) return; if (++ticks % 20 == 0) Remember(); if (ticks % 120 == 0) Library.Save(); Tick?.Invoke(); }, Ui); return p;
    }
    static int ticks;
    static void Raise() => Changed?.Invoke();

    public static double Position => engine?.PlaybackSession.Position.TotalSeconds ?? 0;
    public static double Length => engine?.PlaybackSession.NaturalDuration.TotalSeconds is > 0 and var d ? d : Current?.Seconds ?? 0;
    public static bool IsVideo => Current is { Kind: MediaKind.Movie or MediaKind.Episode or MediaKind.Video };

    public static void Play(IEnumerable<MediaItem> items, int start = 0, bool? shuffle = null)
    {
        Remember(); queue.Clear(); queue.AddRange(items.Where(i => i.Kind != MediaKind.Photo)); if (queue.Count == 0) return; failures = 0; index = Math.Clamp(start, 0, queue.Count - 1); if (shuffle is { } s) S.Shuffle = s;
        if (S.Shuffle && !IsVideo) { var first = queue[index]; if (shuffle == true) first = queue[Random.Shared.Next(queue.Count)]; queue.Remove(first); var rest = queue.ToArray(); Random.Shared.Shuffle(rest); queue.Clear(); queue.Add(first); queue.AddRange(rest); index = 0; }
        Open();
    }
    public static void Enqueue(IEnumerable<MediaItem> items, bool next) { var l = items.Where(i => i.Kind != MediaKind.Photo).ToList(); if (Current is null) { Play(l); return; } if (next) queue.InsertRange(index + 1, l); else queue.AddRange(l); Raise(); }
    public static void Jump(int to) { if (to < 0 || to >= queue.Count) return; Remember(); index = to; failures = 0; Open(); }
    public static void RemoveAt(int i) { if (i == index || i < 0 || i >= queue.Count) return; queue.RemoveAt(i); if (i < index) index--; Raise(); }

    /// <summary>Sin ventana no hay dónde ver un vídeo.</summary>
    public static void OnlySongs() { var now = Current; queue.RemoveAll(i => i.Kind != MediaKind.Song); index = now is null ? -1 : queue.IndexOf(now); }

    static void Open()
    {
        if (Current is not { } i) return; Error = null; Subtitle?.Invoke(""); var p = Engine; open = null; p.Source = null; source?.Dispose();
        source = MediaSource.CreateFromUri(new(i.Path)); if (IsVideo) AddSubtitles(source, i.Path); open = new(source); open.TimedMetadataTracksChanged += (o, _) => Ui.BeginInvoke(() => { if (o == open) Tracks(); });
        var d = open.GetDisplayProperties(); d.Type = IsVideo ? MediaPlaybackType.Video : MediaPlaybackType.Music; if (IsVideo) { d.VideoProperties.Title = i.Title; d.VideoProperties.Subtitle = i.Subtitle; } else { d.MusicProperties.Title = i.Title; d.MusicProperties.Artist = i.Artist; d.MusicProperties.AlbumTitle = i.Album; }
        open.ApplyDisplayProperties(d); if (!IsVideo) _ = ArtAsync(open, i);
        resume = IsVideo && S.Resume && Library.State.Played.TryGetValue(i.Path, out var seen) ? seen.Position : 0; p.Source = open; p.Play(); Playing = true; Raise();
    }
    /// <summary>La carátula, para los controles de Windows y el widget.</summary>
    static async Task ArtAsync(MediaPlaybackItem item, MediaItem i)
    {
        if (await Covers.GetAsync(i, 300) is not System.Windows.Media.Imaging.BitmapSource art || item != open) return;
        try { var s = new InMemoryRandomAccessStream(); await s.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(Clips.ClipboardHistory.Pack(art))); s.Seek(0); var d = item.GetDisplayProperties(); d.Thumbnail = RandomAccessStreamReference.CreateFromStream(s); if (item == open) item.ApplyDisplayProperties(d); } catch (COMException) { }
    }

    public static void Toggle() { if (engine is null || Current is null) return; if (Error is not null) { Open(); return; } if (Playing) Pause(); else engine.Play(); }
    public static void Pause() { if (!Playing) return; engine?.Pause(); Playing = false; Remember(); Library.Save(); Raise(); }
    public static void Seek(double seconds) { if (engine is null || Error is not null) return; engine.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, Length - 0.5))); Tick?.Invoke(); }
    public static void Next(bool auto = false)
    {
        if (Current is null) return; if (auto && S.Repeat == 2 && Error is null) { Open(); return; } if (!auto) Remember();
        if (index < queue.Count - 1) { index++; Open(); } else if (S.Repeat == 1 && queue.Count > 0) { index = 0; Open(); } else if (auto) { if (engine is not null) engine.PlaybackSession.Position = default; Playing = false; Ended?.Invoke(); Raise(); }
    }
    /// <summary>Ha terminado lo último.</summary>
    public static event Action? Ended;
    /// <summary>Como en cualquier reproductor: pasados unos segundos vuelve al principio de la misma.</summary>
    public static void Previous() { if (Position > 4 || index <= 0) Seek(0); else { Remember(); index--; Open(); } }
    public static double Volume { get => S.Volume; set { S.Volume = Math.Clamp(value, 0, 1); if (engine is not null) { engine.Volume = S.Volume; engine.IsMuted = false; } } }
    public static bool Muted { get => engine?.IsMuted ?? false; set { if (engine is not null) engine.IsMuted = value; Raise(); } }
    public static double Speed { get => engine?.PlaybackSession.PlaybackRate ?? 1; set { if (engine is not null) engine.PlaybackSession.PlaybackRate = value; } }

    static void Remember() { if (Current is { } i && engine is not null && Error is null && resume == 0) { double at = Position; if (at > 0) Library.Seen(i, IsVideo ? at : 0, Length); } }
    /// <summary>Lo quita todo y suelta el motor: parado no gasta nada.</summary>
    public static void Stop()
    {
        if (engine is null) return; Remember(); Library.Save(); clock?.Stop(); queue.Clear(); index = -1; Playing = false; Error = null; open = null; engine.Source = null; source?.Dispose(); source = null; engine.Dispose(); engine = null; Subtitle?.Invoke(""); Raise();
    }

    // ---------- Subtítulos y pistas de audio ----------

    static void AddSubtitles(MediaSource to, string video)
    {
        try
        {
            var stem = Path.GetFileNameWithoutExtension(video);
            foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(video)!, "*.srt").Where(f => Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase)).Order().Take(6))
            {
                var bytes = File.ReadAllBytes(f); string text; try { text = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true).ReadToEnd(); } catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); }
                var s = new InMemoryRandomAccessStream(); s.AsStreamForWrite().Write(new UTF8Encoding(true).GetBytes(text)); s.AsStreamForWrite().Flush(); s.Seek(0); var t = TimedTextSource.CreateFromStream(s); var label = Path.GetFileNameWithoutExtension(f)[stem.Length..].Trim('.', ' ', '-', '_'); t.Resolved += (_, e) => { foreach (var k in e.Tracks) k.Label = label.Length > 0 ? label : "Archivo SRT"; }; to.ExternalTimedTextSources.Add(t);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) { Log.Info("Subtítulos: " + ex.Message); }
    }

    /// <summary>Los subtítulos los dibuja NOVA, para que se lean igual en todos los vídeos.</summary>
    static void Tracks()
    {
        if (open is null) return; var chosen = -1; for (int i = 0; i < open.TimedMetadataTracks.Count; i++) { if (open.TimedMetadataTracks.GetPresentationMode((uint)i) == TimedMetadataTrackPresentationMode.ApplicationPresented) chosen = i; }
        if (chosen < 0 && S.Subtitles && open != off && open.TimedMetadataTracks.Count > 0 && open.TimedMetadataTracks[0].TimedMetadataKind is TimedMetadataKind.Caption or TimedMetadataKind.Subtitle) SetSubtitle(0);
    }
    static MediaPlaybackItem? off;
    public static List<(string Name, bool On)> Subtitles() { var l = new List<(string, bool)>(); if (open is null) return l; for (int i = 0; i < open.TimedMetadataTracks.Count; i++) { var t = open.TimedMetadataTracks[i]; l.Add((Name(t.Label, t.Language, "Subtítulos", i), open.TimedMetadataTracks.GetPresentationMode((uint)i) == TimedMetadataTrackPresentationMode.ApplicationPresented)); } return l; }
    public static List<(string Name, bool On)> Voices() { var l = new List<(string, bool)>(); if (open is null) return l; for (int i = 0; i < open.AudioTracks.Count; i++) { var t = open.AudioTracks[i]; l.Add((Name(t.Label, t.Language, "Audio", i), open.AudioTracks.SelectedIndex == i)); } return l; }
    static string Name(string label, string language, string kind, int i) { var l = ""; try { if (language is { Length: > 0 } and not "und") l = System.Globalization.CultureInfo.GetCultureInfo(language).DisplayName; } catch (System.Globalization.CultureNotFoundException) { } return string.Join(" · ", new[] { label, l }.Where(x => x is { Length: > 0 }).Distinct()) is { Length: > 0 } n ? n : $"{kind} {i + 1}"; }
    public static void SetVoice(int i) { if (open is not null) open.AudioTracks.SelectedIndex = i; }
    /// <param name="n">-1: sin subtítulos.</param>
    public static void SetSubtitle(int n)
    {
        if (open is null) return; off = n < 0 ? open : null; Subtitle?.Invoke("");
        for (int i = 0; i < open.TimedMetadataTracks.Count; i++)
        {
            var t = open.TimedMetadataTracks[i]; open.TimedMetadataTracks.SetPresentationMode((uint)i, i == n ? TimedMetadataTrackPresentationMode.ApplicationPresented : TimedMetadataTrackPresentationMode.Disabled); t.CueEntered -= Cue; t.CueExited -= Cue; if (i == n) { t.CueEntered += Cue; t.CueExited += Cue; }
        }
    }
    static void Cue(TimedMetadataTrack t, MediaCueEventArgs e)
    {
        var text = string.Join("\n", t.ActiveCues.OfType<TimedTextCue>().SelectMany(c => c.Lines).Select(l => l.Text)); Ui.BeginInvoke(() => Subtitle?.Invoke(text));
    }
}
