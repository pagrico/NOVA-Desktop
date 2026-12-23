using System.Windows;
using System.Windows.Controls;
using Nova.App.Files;
using Nova.App.Shell;
using Nova.App.Ui;
using Nova.Core;

namespace Nova.App.Desktop;

/// <summary>Historial de notificaciones, agrupado por aplicación. Lo que se borra aquí se borra también en Windows.</summary>
sealed class NoticePanel : SidePanel
{
    const int Few = 3;
    static NoticeSettings S => App.Settings.Notices;
    readonly StackPanel tools = new() { Orientation = Orientation.Horizontal }, list = new(); readonly HashSet<string> whole = [];

    public NoticePanel() : base("NOVA Notificaciones")
    {
        var title = Make.Text("Notificaciones", 22, bold: true); title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        content.Children.Add(Make.Sides(title, tools)); content.Children.Add(list);
        IsVisibleChanged += (_, _) => { if (IsVisible) Notices.MarkRead(); else whole.Clear(); };
    }

    public override void Refresh() => _ = Section(Load);

    async Task Load()
    {
        var all = await Toasts.ReadAsync(); foreach (var n in all ?? []) Notices.Remember(n);
        var groups = (all ?? []).GroupBy(n => n.App.Length > 0 ? n.App : n.AppName).ToList(); var images = new Dictionary<string, System.Windows.Media.ImageSource?>();
        foreach (var g in groups) images[g.Key] = await Notices.ImageAsync(g.First());
        bool quiet = S.IsQuiet(DateTime.Now.Hour);
        Fill(tools, $"{S.Quiet}|{quiet}|{groups.Count > 0}", Tools); Fill(list, $"{all is null}|{quiet}|{DateTime.Now:HH:mm}|{string.Join(",", whole)}|{string.Join(",", (all ?? []).Select(n => n.Id))}", Build);

        IEnumerable<UIElement> Tools()
        {
            if (groups.Count > 0) { var clear = Make.Button("Borrar todo", () => Remove(all!), ""); clear.Padding = new(8, 5, 8, 5); clear.Content = Make.Text("Borrar todo", 12.5, dim: true); yield return clear; }
            var bell = Make.Icon(S.Quiet ? "\uE7ED" : "\uEA8F", S.Quiet ? "Quitar No molestar" : "No molestar", () => { S.Quiet = !S.Quiet; App.SaveSettings(); Refresh(); }); if (S.Quiet) ((TextBlock)bell.Content).Res(TextBlock.ForegroundProperty, "Accent"); yield return bell;
            yield return Make.Icon("\uE713", "Ajustes de notificaciones", () => Go(() => App.ShowSettings("Notificaciones")));
        }

        IEnumerable<UIElement> Build()
        {
            if (all is null)
            {
                var ask = Make.Button("Abrir los permisos de Windows", () => Go(() => Launch.Open("ms-settings:privacy-notifications"))); ask.HorizontalAlignment = HorizontalAlignment.Left; ask.Margin = new(0, 10, 0, 0);
                yield return Note("Windows no deja que NOVA lea las notificaciones."); yield return ask; yield break;
            }
            if (quiet) yield return Note(S.Quiet ? "No molestar está activado: llegan aquí sin salir en pantalla." : $"Horas tranquilas hasta las {S.QuietTo}:00: llegan aquí sin salir en pantalla.");
            if (groups.Count == 0) { yield return Note("No tienes notificaciones."); yield break; }
            foreach (var g in groups) yield return Group(g.Key, [.. g], images[g.Key]);
        }
    }

    static TextBlock Note(string text) { var t = Make.Text(text, 12.5, dim: true, wrap: true); t.Margin = new(0, 12, 0, 0); return t; }
    void Remove(IEnumerable<Notice> which) => _ = Section(async () => { await Toasts.RemoveAsync(which.Select(n => n.Id).ToList()); await Load(); });

    Border Group(string key, List<Notice> items, System.Windows.Media.ImageSource? image)
    {
        var name = items[0].AppName; var clear = Make.Icon("\uE711", $"Borrar las de {name}", () => Remove(items), 10); clear.Padding = new(6);
        var head = Make.Sides(Make.Text(items.Count > 1 ? $"{name}  ·  {items.Count}" : name, 12, dim: true), clear); head.Margin = new(8, 0, 0, 0); var rows = Make.Column(0, head);
        foreach (var n in items.Take(whole.Contains(key) ? int.MaxValue : Few))
        {
            var when = Make.Text(NoticeSettings.Ago(n.When, DateTime.Now), 11, dim: true); when.VerticalAlignment = VerticalAlignment.Top; when.Margin = new(6, 9, 8, 0);
            rows.Children.Add(Make.Sides(Notices.Body(name, image, n.Title, n.Text, 3, Notices.CanLaunch(n) ? () => Go(() => _ = Notices.Open(n)) : null), when));
        }
        if (items.Count > Few && !whole.Contains(key)) { var more = Make.Button($"Ver {items.Count - Few} más", () => { whole.Add(key); Refresh(); }, ""); more.Padding = new(8, 5, 8, 5); more.HorizontalAlignment = HorizontalAlignment.Left; more.Content = Make.Text($"Ver {items.Count - Few} más", 12, dim: true); rows.Children.Add(more); }
        var card = new Border { Child = rows, Padding = new(6, 6, 6, 8), Margin = new(0, 10, 0, 0) }.Res(Border.BackgroundProperty, "Raised").Res(Border.CornerRadiusProperty, "Radius"); if (items[0].App.Length > 0) card.ContextMenu = Notices.Options(items[0].App); return card;
    }
}
