using Nova.Core;

namespace Nova.Tests;

public class NoticeTests
{
    [Theory] [InlineData(23, 8, 23, true)] [InlineData(23, 8, 3, true)] [InlineData(23, 8, 8, false)] [InlineData(14, 16, 15, true)] [InlineData(14, 16, 16, false)] [InlineData(9, 9, 9, false)]
    public void Las_horas_tranquilas_pueden_cruzar_la_medianoche(int from, int to, int hour, bool quiet) => Assert.Equal(quiet, new NoticeSettings { QuietHours = true, QuietFrom = from, QuietTo = to }.IsQuiet(hour));

    [Fact]
    public void Cada_aplicacion_manda_salvo_en_no_molestar()
    {
        var s = new NoticeSettings { Apps = { ["a"] = new() { Mode = NoticeMode.HistoryOnly }, ["b"] = new() { Mode = NoticeMode.Private } } };
        Assert.Equal([NoticeMode.HistoryOnly, NoticeMode.Private, NoticeMode.Show], new[] { "a", "b", "nueva" }.Select(x => s.ModeOf(x, 12)));
        s.HideText = true; Assert.Equal(NoticeMode.Private, s.ModeOf("nueva", 12)); Assert.Equal(NoticeMode.HistoryOnly, s.ModeOf("a", 12));
        s.Quiet = true; Assert.Equal(NoticeMode.HistoryOnly, s.ModeOf("b", 12));
    }

    [Fact]
    public void Dice_cuando_llego()
    {
        var now = new DateTime(2026, 12, 23, 10, 0, 0);
        Assert.Equal("ahora", NoticeSettings.Ago(now.AddSeconds(-20), now)); Assert.Equal("hace 5 min", NoticeSettings.Ago(now.AddMinutes(-5), now));
        Assert.Equal("7:30", NoticeSettings.Ago(now.AddHours(-2.5), now)); Assert.Equal("ayer, 22:15", NoticeSettings.Ago(new(2026, 12, 22, 22, 15, 0), now));
    }
}
