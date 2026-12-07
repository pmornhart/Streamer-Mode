namespace StreamerMode.Core.Detection;

/// <summary>Rechteck in physischen Pixeln (relativ zum jeweiligen Monitor).</summary>
public readonly record struct PixelRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;

    public static PixelRect Union(PixelRect a, PixelRect b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        return new PixelRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    public PixelRect Inflate(double by) => new(X - by, Y - by, Width + 2 * by, Height + 2 * by);

    public PixelRect Scale(double factor) => new(X * factor, Y * factor, Width * factor, Height * factor);

    public bool IntersectsWith(PixelRect o) =>
        X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;

    /// <summary>Anteil der Fläche von <paramref name="o"/>, der in diesem Rechteck liegt.</summary>
    public double CoverageOf(PixelRect o)
    {
        double w = Math.Min(Right, o.Right) - Math.Max(X, o.X);
        double h = Math.Min(Bottom, o.Bottom) - Math.Max(Y, o.Y);
        if (w <= 0 || h <= 0 || o.Width <= 0 || o.Height <= 0) return 0;
        return w * h / (o.Width * o.Height);
    }
}

/// <summary>Ein von der Texterkennung gefundenes Wort mit Position.</summary>
public sealed record OcrWord(string Text, PixelRect Bounds);

/// <summary>Eine Textzeile aus der Texterkennung.</summary>
public sealed record OcrLine(IReadOnlyList<OcrWord> Words);
