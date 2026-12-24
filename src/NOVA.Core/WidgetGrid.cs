namespace Nova.Core;

/// <summary>Sitio y tamaño de un widget, en casillas.</summary>
public readonly record struct Cells(int Col, int Row, int Cols, int Rows)
{
    public bool Overlaps(Cells o) => Col < o.Col + o.Cols && o.Col < Col + Cols && Row < o.Row + o.Rows && o.Row < Row + Rows;
}

public enum WidgetSide { Right, Left, Top }

public sealed class GridSize { public int Cols { get; set; } public int Rows { get; set; } }

/// <summary>La cuadrícula puesta en un monitor, en píxeles independientes de la escala.</summary>
/// <param name="Zoom">Cuánto se agranda o se encoge lo que va dentro de cada casilla.</param>
public readonly record struct GridFit(int Cols, int Rows, double StepX, double StepY, double X, double Y, double Zoom)
{
    double Gap => WidgetGrid.Gap * Zoom;
    public (double X, double Y, double Width, double Height) Place(Cells c) => (X + c.Col * StepX, Y + c.Row * StepY, c.Cols * StepX - Gap, c.Rows * StepY - Gap);
}

/// <summary>Cuadrícula invisible de cada monitor. Todos los widgets ocupan casillas enteras: por eso siempre quedan alineados y con la misma separación.</summary>
public static class WidgetGrid
{
    public const double Cell = 80, Gap = 16, Step = Cell + Gap;
    const double Margin = 24;

    public static double Length(int cells) => cells * Step - Gap;

    /// <summary>Casillas de tamaño normal que caben.</summary>
    public static int Count(double length) => Math.Max(2, (int)((length - 2 * Margin + Gap) / Step));

    /// <summary>
    /// Reparte el monitor en casillas; lo que sobra va a partes iguales a los dos bordes. Si se pide otro número de casillas del que cabe, cambian de tamaño:
    /// así el mismo diseño se ve entero y sin pisarse en cualquier pantalla. shortcut: entre una apaisada y una vertical quedan muy estiradas; ahí haría falta un diseño para cada una.
    /// </summary>
    public static GridFit Fit(double width, double height, GridSize? wanted = null)
    {
        int cols = wanted?.Cols ?? Count(width), rows = wanted?.Rows ?? Count(height);
        double x = cols == Count(width) ? Step : (width - 2 * Margin + Gap) / cols, y = rows == Count(height) ? Step : (height - 2 * Margin + Gap) / rows, zoom = Math.Min(x, y) / Step;
        return new(cols, rows, x, y, (width - cols * x + Gap * zoom) / 2, (height - rows * y + Gap * zoom) / 2, zoom);
    }

    public static int At(double position, double origin, double step) => (int)Math.Round((position - origin) / step);

    public static Cells Clamp(Cells c, int cols, int rows)
    {
        int w = Math.Clamp(c.Cols, 1, cols), h = Math.Clamp(c.Rows, 1, rows);
        return new(Math.Clamp(c.Col, 0, cols - w), Math.Clamp(c.Row, 0, rows - h), w, h);
    }

    /// <summary>El hueco libre más cercano al sitio pedido. Si no queda ninguno, el sitio pedido.</summary>
    public static Cells Nearest(Cells wanted, IReadOnlyCollection<Cells> taken, int cols, int rows)
    {
        wanted = Clamp(wanted, cols, rows); var best = wanted; double distance = double.MaxValue;
        for (int row = 0; row <= rows - wanted.Rows; row++)
            for (int col = 0; col <= cols - wanted.Cols; col++)
            {
                var c = wanted with { Col = col, Row = row }; double d = Math.Abs(col - wanted.Col) * 1.5 + Math.Abs(row - wanted.Row); // antes arriba o abajo que a los lados
                if (d < distance && !taken.Any(c.Overlaps)) { best = c; distance = d; }
            }
        return best;
    }

    /// <summary>Los coloca seguidos: en columnas pegadas a un lado, o en filas centradas arriba.</summary>
    public static List<Cells> Arrange(IReadOnlyList<(int Cols, int Rows)> sizes, WidgetSide side, int cols, int rows)
    {
        var done = new List<Cells>(); if (sizes.Count == 0) return done;
        if (side == WidgetSide.Top)
        {
            for (int i = 0, top = 0; i < sizes.Count;)
            {
                int n = 0, width = 0; while (i + n < sizes.Count && (n == 0 || width + sizes[i + n].Cols <= cols)) width += sizes[i + n++].Cols;
                int x = Math.Max(0, (cols - width) / 2), tall = 0;
                for (; n > 0; n--, i++) { done.Add(Clamp(new(x, top, sizes[i].Cols, sizes[i].Rows), cols, rows)); x += sizes[i].Cols; tall = Math.Max(tall, sizes[i].Rows); }
                top += tall;
            }
            return done;
        }
        int edge = 0, y = 0, wide = 0;
        foreach (var (w, h) in sizes)
        {
            if (y > 0 && y + h > rows) { edge += wide; y = wide = 0; }
            done.Add(Clamp(new(side == WidgetSide.Left ? edge : cols - edge - w, y, w, h), cols, rows)); y += h; wide = Math.Max(wide, w);
        }
        return done;
    }
}
