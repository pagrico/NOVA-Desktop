namespace Nova.Core;

public enum NoticeCorner { TopRight, TopLeft, BottomRight, BottomLeft }
/// <summary>Private: se avisa sin enseñar el contenido. HistoryOnly: no sale en pantalla.</summary>
public enum NoticeMode { Show, Private, HistoryOnly }

public sealed class NoticeApp
{
    public string Name { get; set; } = "";
    public NoticeMode Mode { get; set; }
}

public sealed class NoticeSettings
{
    public bool Enabled { get; set; } = true;
    public NoticeCorner Corner { get; set; }
    /// <summary>0: hasta que se cierren.</summary>
    public int Seconds { get; set; } = 6;
    public bool HideText { get; set; }
    /// <summary>Campana con las pendientes junto al reloj del dock.</summary>
    public bool Bell { get; set; } = true;
    public bool Quiet { get; set; }
    public bool QuietHours { get; set; }
    /// <summary>Con un juego o un vídeo a pantalla completa en el monitor de los avisos.</summary>
    public bool QuietFullscreen { get; set; } = true;
    public int QuietFrom { get; set; } = 23;
    public int QuietTo { get; set; } = 8;
    /// <summary>Por identificador de aplicación de Windows. Se llena con las que van avisando.</summary>
    public Dictionary<string, NoticeApp> Apps { get; set; } = [];

    public bool IsQuiet(int hour) => Quiet || QuietHours && (QuietFrom <= QuietTo ? hour >= QuietFrom && hour < QuietTo : hour >= QuietFrom || hour < QuietTo);

    public NoticeMode ModeOf(string app, int hour)
    {
        if (IsQuiet(hour)) return NoticeMode.HistoryOnly;
        var mode = Apps.GetValueOrDefault(app)?.Mode ?? NoticeMode.Show;
        return mode == NoticeMode.Show && HideText ? NoticeMode.Private : mode;
    }

    public static string Ago(DateTime then, DateTime now) => (now - then) switch
    {
        { TotalMinutes: < 1 } => "ahora", { TotalMinutes: < 60 } d => $"hace {(int)d.TotalMinutes} min",
        _ when then.Date == now.Date => then.ToString("H:mm"), _ when then.Date == now.Date.AddDays(-1) => $"ayer, {then:H:mm}", _ => then.ToString("d MMM"),
    };
}
