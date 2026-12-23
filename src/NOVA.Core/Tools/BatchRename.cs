using System.Text.RegularExpressions;

namespace Nova.Core.Tools;

public enum CaseChange { None, Lower, Upper, Title }

public sealed record RenameOptions(string Find = "", string Replace = "", bool Regex = false, string Prefix = "", string Suffix = "", string NewExtension = "", CaseChange Case = CaseChange.None, string Pattern = "", int Start = 1);
public sealed record RenameStep(string From, string To, string? Error)
{
    public bool Changes => From != To;
    public string FromName => Path.GetFileName(From);
    public string ToName => Path.GetFileName(To);
}

public static class BatchRename
{
    /// <summary>Calcula el resultado sin tocar el disco. <c>{n}</c>, <c>{n:000}</c>, <c>{nombre}</c> y <c>{fecha}</c> funcionan en Pattern.</summary>
    public static List<RenameStep> Plan(IReadOnlyList<string> paths, RenameOptions o)
    {
        Regex? regex = null;
        if (o.Find.Length > 0)
            regex = new Regex(o.Regex ? o.Find : Regex.Escape(o.Find), RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));
        var replacement = o.Regex ? o.Replace : o.Replace.Replace("$", "$$");
        var steps = new List<RenameStep>(paths.Count);
        for (int i = 0; i < paths.Count; i++)
        {
            var path = paths[i];
            bool dir = Directory.Exists(path);
            var stem = dir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
            var ext = dir ? "" : Path.GetExtension(path);
            if (regex is not null) stem = regex.Replace(stem, replacement);
            stem = o.Case switch { CaseChange.Lower => stem.ToLower(), CaseChange.Upper => stem.ToUpper(), CaseChange.Title => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(stem.ToLower()), _ => stem };
            if (o.Pattern.Length > 0)
            {
                int number = o.Start + i;
                var date = File.GetLastWriteTime(path);
                var original = stem;
                stem = System.Text.RegularExpressions.Regex.Replace(o.Pattern, @"\{n(?::(0+))?\}|\{nombre\}|\{fecha\}", m =>
                    m.Value == "{nombre}" ? original : m.Value == "{fecha}" ? date.ToString("yyyy-MM-dd") : number.ToString(m.Groups[1].Success ? m.Groups[1].Value : "0"));
            }
            stem = o.Prefix + stem + o.Suffix;
            if (!dir && o.NewExtension.Trim() is { Length: > 0 } ne) ext = "." + ne.TrimStart('.');
            var name = stem + ext;
            string? error = name.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "Contiene caracteres no permitidos"
                : string.IsNullOrWhiteSpace(stem) ? "El nombre queda vacío" : name.EndsWith('.') || name.EndsWith(' ') ? "No puede acabar en punto o espacio" : null;
            steps.Add(new(path, error is null ? Path.Combine(Path.GetDirectoryName(path)!, name) : path, error));
        }
        var sources = steps.Select(s => s.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taken = steps.GroupBy(s => s.To, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. steps.Select(s => s.Error is null && taken.Contains(s.To) ? s with { Error = "Nombre repetido" }
            : s.Error is null && s.Changes && !sources.Contains(s.To) && (File.Exists(s.To) || Directory.Exists(s.To)) ? s with { Error = "Ya existe" } : s)];
    }

    /// <summary>En dos pasos, para que "a→b, b→a" funcione. Si algo falla, deshace lo ya hecho.</summary>
    public static void Apply(IReadOnlyList<RenameStep> steps)
    {
        if (steps.FirstOrDefault(s => s.Error is not null) is { } bad) throw new InvalidOperationException($"{bad.FromName}: {bad.Error}");
        var done = new Stack<(string From, string To)>();
        void Move(string from, string to)
        {
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
            done.Push((from, to));
        }
        try
        {
            var staged = steps.Where(s => s.Changes).Select(s => (Temp: Path.Combine(Path.GetDirectoryName(s.From)!, $".nova-{Guid.NewGuid():N}"), Step: s)).ToList();
            foreach (var (temp, step) in staged) Move(step.From, temp);
            foreach (var (temp, step) in staged) Move(temp, step.To);
        }
        catch
        {
            while (done.TryPop(out var m)) if (Directory.Exists(m.To)) Directory.Move(m.To, m.From); else File.Move(m.To, m.From);
            throw;
        }
    }
}
