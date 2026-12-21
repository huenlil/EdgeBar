namespace EdgeBar.Core;

public enum CoreDisplay { Auto = 0, Columns = 1, Matrix = 2 }

public readonly record struct MatrixGrid(int Count, int Rows, int Columns, double Cell, double Gap, double Width, double Height, double X, double Y, bool Fits,
    double TailOffset = 0, bool Spread = false, double CellHeight = 0)
{
    public static readonly MatrixGrid Empty = new(0, 0, 0, 0, 0, 0, 0, 0, 0, true);
    public double Pitch => Cell + Gap;
    public double Tall => CellHeight > 0 ? CellHeight : Cell;
    public double RowPitch => Tall + Gap;

    public (double X, double Y) Origin(int index)
    {
        int longColumns = Spread ? Count % Columns : 0;
        int full = longColumns * Rows;
        int stride = Spread && index >= full ? Rows - 1 : Rows;
        int offset = stride == Rows ? index : index - full;
        int column = offset / stride + (stride == Rows ? 0 : longColumns);
        return (X + column * Pitch, Y + offset % stride * RowPitch + (column == Columns - 1 ? TailOffset : 0));
    }

    public int CellAt(double x, double y)
    {
        if (Count == 0 || Rows == 0 || Pitch <= 0 || RowPitch <= 0 || !double.IsFinite(x) || !double.IsFinite(y)) return -1;
        double px = x - X, py = y - Y;
        if (px < 0 || py < 0 || px >= Width || py >= Height) return -1;
        int column = Math.Min((int)(px / Pitch), Columns - 1);
        int shortBefore = Spread ? Math.Max(0, column - Count % Columns) : 0;
        int start = column * Rows - shortBefore;
        int rows = Spread && column >= Count % Columns ? Rows - 1 : Math.Min(Rows, Count - start);
        if (column == Columns - 1) py -= TailOffset;
        return py >= 0 && py < rows * RowPitch - Gap ? start + Math.Min((int)(py / RowPitch), rows - 1) : -1;
    }
}

public static class CoreMatrix
{
    public const int MaxPreferredColumns = 64;
    public static int NormalizeColumns(int columns) => columns is >= 0 and <= MaxPreferredColumns ? columns : 0;
    public const double ReadableColumn = 2;
    public const int Steps = 8;
    public const double IdleAlpha = .22;

    public static int Step(double share) => (int)Math.Round(Math.Clamp(double.IsFinite(share) ? share : 0, 0, 1) * (Steps - 1));
    public static byte Alpha(int step) => (byte)Math.Round(255 * (IdleAlpha + (1 - IdleAlpha) * Math.Clamp(step, 0, Steps - 1) / (Steps - 1)));

    public const double LeastColumnDip = 1;
    public static bool Use(CoreDisplay display, double columnDip, double pixelsPerDip) =>
        Use(display, columnDip * pixelsPerDip) || display == CoreDisplay.Auto && columnDip < LeastColumnDip;

    public static bool Use(CoreDisplay display, double columnDevicePixels) => display switch
    {
        CoreDisplay.Matrix => true,
        CoreDisplay.Columns => false,
        _ => columnDevicePixels < ReadableColumn
    };

    public static int GapPixels(int pitch) => pitch < 3 ? 0 : pitch < 8 ? 1 : (int)Math.Round(pitch / 7d);

    public static MatrixGrid Fit(int count, double width, double height, double dpi, double maxCell = double.PositiveInfinity, int minPitch = 1,
        int preferredColumns = 0)
    {
        if (count <= 0) return MatrixGrid.Empty;
        if (!double.IsFinite(dpi) || dpi <= 0) dpi = 1;
        minPitch = Math.Max(1, minPitch);
        int wp = Pixels(width, dpi), hp = Pixels(height, dpi);
        int capCell = double.IsFinite(maxCell) ? Math.Max(1, Pixels(maxCell, dpi)) : int.MaxValue;
        int columnsWanted = Math.Min(count, NormalizeColumns(preferredColumns));
        MatrixGrid? largest = null, balanced = null;
        for (int pitch = Math.Min(Math.Min(wp, hp), capCell) * 2; pitch >= minPitch; pitch--)
        {
            int gap = GapPixels(pitch), cell = pitch - gap;
            if (cell > capCell || cell > hp || cell > wp) continue;
            int maxRows = Math.Min(count, (hp + gap) / pitch);
            int maxCols = Math.Min(count, (wp + gap) / pitch);
            if (maxRows == 0 || maxCols == 0 || maxRows * (long)maxCols < count) continue;
            if (columnsWanted > 0 && cell >= 2 && columnsWanted <= maxCols)
            {
                int rowsWanted = DivideUp(count, columnsWanted);
                if (rowsWanted <= maxRows)
                    return Make(count, rowsWanted, columnsWanted, pitch, gap, dpi, hp, fits: true, spread: count % columnsWanted != 0);
            }
            if (largest is null)
            {
                int columns = DivideUp(count, maxRows);
                largest = Make(count, DivideUp(count, columns), columns, pitch, gap, dpi, hp, fits: true);
            }
            int bestCell = (int)Math.Round(largest.Value.Cell * dpi);
            if (balanced is null && (cell == bestCell || cell >= Math.Max(3, (bestCell * 3 + 4) / 5)))
            {
                for (int rows = maxRows; rows >= DivideUp(count, maxCols); rows--)
                    if (count % rows == 0)
                    {
                        balanced = Make(count, rows, count / rows, pitch, gap, dpi, hp, fits: true);
                        break;
                    }
            }
            if ((columnsWanted == 0 || cell < 2) &&
                (balanced is not null || cell < Math.Max(3, (bestCell * 3 + 4) / 5))) break;
        }
        if ((balanced ?? largest) is { } fit) return fit;
        int small = minPitch, smallGap = GapPixels(small);
        int fallbackColumns = DivideUp(count, Math.Clamp((hp + smallGap) / small, 1, count));
        return Make(count, DivideUp(count, fallbackColumns), fallbackColumns, small, smallGap, dpi, hp, fits: false);
    }

    public static MatrixGrid Fill(int count, double width, double height, double dpi, int preferredColumns = 0)
    {
        if (count <= 0) return MatrixGrid.Empty;
        if (!double.IsFinite(dpi) || dpi <= 0) dpi = 1;
        int wp = Pixels(width, dpi), hp = Pixels(height, dpi);
        int wanted = Math.Min(count, NormalizeColumns(preferredColumns)), best = 0;
        if (wanted > 0 && Room(count, wanted, wp, hp)) best = wanted;
        else
        {
            double bestScore = double.PositiveInfinity;
            for (int columns = 1; columns <= count; columns++)
            {
                if (!Room(count, columns, wp, hp)) continue;
                int rows = DivideUp(count, columns);
                double score = Math.Abs(Math.Log((double)wp / columns / ((double)hp / rows))) + (count % columns == 0 ? 0 : IncompleteCost);
                if (score < bestScore) { bestScore = score; best = columns; }
            }
        }
        if (best == 0) return Fit(count, width, height, dpi, preferredColumns: preferredColumns);

        int r = DivideUp(count, best);
        int gap = GapPixels(Math.Min(wp / best, hp / r));
        int cellWidth = (wp - gap * (best - 1)) / best, cellHeight = (hp - gap * (r - 1)) / r;
        long usedWidth = (long)best * (cellWidth + gap) - gap, usedHeight = (long)r * (cellHeight + gap) - gap;
        return new(count, r, best, cellWidth / dpi, gap / dpi, usedWidth / dpi, usedHeight / dpi, (wp - usedWidth) / 2 / dpi, (hp - usedHeight) / 2 / dpi,
            Fits: true, Spread: count % best != 0, CellHeight: cellHeight / dpi);

        static bool Room(int count, int columns, int wp, int hp) => wp / columns >= 2 && hp / DivideUp(count, columns) >= 2;
    }
    private const double IncompleteCost = .35;

    public static MatrixGrid Strip(int count, double scale, double dpi, int preferredColumns = 0)
        => Fit(count, Math.Round(CompactMonitor.ColumnsRoom * SafeScale(scale)), Math.Round(CompactMonitor.ColumnsHeight * SafeScale(scale)), dpi,
            minPitch: 2, preferredColumns: preferredColumns);

    private static double SafeScale(double scale) => double.IsFinite(scale) && scale > 0 ? scale : 1;
    private static int Pixels(double size, double dpi) => double.IsFinite(size) && size > 0 ? (int)Math.Min(Math.Floor(size * dpi + 1e-6), 1 << 20) : 0;

    private static int DivideUp(int count, int divisor) => 1 + (count - 1) / divisor;

    private static MatrixGrid Make(int count, int rows, int columns, int pitch, int gap, double dpi, int hp, bool fits, bool spread = false)
    {
        int height = rows * pitch - gap;
        long width = (long)columns * pitch - gap;
        int top = fits || height <= hp ? (hp - height) / 2 : 0;
        int missing = spread ? 0 : (int)((long)rows * columns - count);
        return new(count, rows, columns, (pitch - gap) / dpi, gap / dpi, width / dpi, height / dpi, 0, top / dpi, fits,
            (missing * pitch / 2) / dpi, spread);
    }
}
