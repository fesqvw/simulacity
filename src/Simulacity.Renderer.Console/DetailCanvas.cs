using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.Console;

/// <summary>
/// The characters of a close-up view (decision 0068), with the shapes that fill them in world metres. What is
/// drawn later covers what was drawn before. A shape covers the characters whose middle is inside it.
/// </summary>
internal sealed class DetailCanvas
{
    private readonly MapViewport _view;
    private readonly double _mapWidth;
    private readonly double _mapHeight;
    private readonly char[,] _chars;
    private readonly (int Background, int Foreground)?[,] _colours;
    private readonly bool[,] _kept;
    private readonly LandKind?[,] _landUnder;
    private readonly double[,] _elevations;

    public DetailCanvas(LandSnapshot land, MapViewport view, int columns, int rows)
    {
        _view = view;
        Columns = columns;
        Rows = rows;
        _mapWidth = land.Width * land.CellSize;
        _mapHeight = land.Height * land.CellSize;
        _chars = new char[rows, columns];
        _colours = new (int, int)?[rows, columns];
        _kept = new bool[rows, columns];
        _landUnder = new LandKind?[rows, columns];
        _elevations = new double[rows, columns];

        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                (double x, double y) = Middle(column, row);
                if (!(x >= 0 && x <= _mapWidth && y >= 0 && y <= _mapHeight))
                {
                    _chars[row, column] = MapView.OffMap;
                    continue;
                }

                int cellX = Math.Clamp((int)(x / land.CellSize), 0, land.Width - 1);
                int cellY = Math.Clamp((int)(y / land.CellSize), 0, land.Height - 1);
                LandKind kind = land.Cells[(cellY * land.Width) + cellX];
                _chars[row, column] = kind == LandKind.Water ? MapView.Water : MapView.Ground;
                _landUnder[row, column] = kind;
                _elevations[row, column] = MapView.GroundElevation(land, x, y) ?? 0;
            }
        }
    }

    public int Columns { get; }

    public int Rows { get; }

    public double MetresPerColumn => _view.MetresPerColumn;

    public double MetresPerRow => _view.MetresPerRow;

    /// <summary>Whether a box in world metres, widened by a margin, is at least partly in view.</summary>
    public bool Sees(PlanRect box, double margin) =>
        box.East + margin >= _view.West && box.West - margin <= _view.West + (Columns * MetresPerColumn)
        && box.North + margin >= _view.North - (Rows * MetresPerRow) && box.South - margin <= _view.North;

    public (int Column, int Row) CellAt(double x, double y) =>
        ((int)Math.Floor((x - _view.West) / MetresPerColumn), (int)Math.Floor((_view.North - y) / MetresPerRow));

    /// <summary>Writes one character. Off the map and out of view nothing is written.</summary>
    /// <param name="keep">Whether labels must leave it alone.</param>
    public void Set(int column, int row, char symbol, (int, int)? colours, bool keep = false)
    {
        if (column < 0 || column >= Columns || row < 0 || row >= Rows || _landUnder[row, column] is null)
        {
            return;
        }

        _chars[row, column] = symbol;
        _colours[row, column] = colours;
        _kept[row, column] = keep;
    }

    public void Plot(double x, double y, char symbol, (int, int)? colours, bool keep = false)
    {
        (int column, int row) = CellAt(x, y);
        Set(column, row, symbol, colours, keep);
    }

    /// <summary>
    /// Writes text from a world position rightwards, unless it would run into a vehicle, a person or other text.
    /// </summary>
    public void Label(double x, double y, string text, (int, int)? colours)
    {
        (int column, int row) = CellAt(x, y);
        if (row < 0 || row >= Rows || column + text.Length <= 0 || column >= Columns)
        {
            return;
        }

        for (int i = Math.Max(0, -column); i < text.Length && column + i < Columns; i++)
        {
            if (_kept[row, column + i])
            {
                return;
            }
        }

        for (int i = 0; i < text.Length; i++)
        {
            Set(column + i, row, text[i], colours, keep: true);
        }
    }

    /// <summary>
    /// Fills the band beside a line that lies between two offsets, in metres right of it seen along it. The line's
    /// ends are square and its corners round.
    /// </summary>
    public void Band(IReadOnlyList<Position> line, double left, double right, char symbol, (int, int)? colours)
    {
        double reach = Math.Max(Math.Abs(left), Math.Abs(right));
        for (int i = 1; i < line.Count; i++)
        {
            Position a = line[i - 1], b = line[i];
            double dx = b.X - a.X, dy = b.Y - a.Y, squared = (dx * dx) + (dy * dy);
            if (squared <= 0)
            {
                continue;
            }

            bool first = i == 1, last = i == line.Count - 1;
            double length = Math.Sqrt(squared);
            (int fromColumn, int toRow) = CellAt(Math.Min(a.X, b.X) - reach, Math.Min(a.Y, b.Y) - reach);
            (int toColumn, int fromRow) = CellAt(Math.Max(a.X, b.X) + reach, Math.Max(a.Y, b.Y) + reach);
            for (int row = Math.Max(fromRow, 0); row <= Math.Min(toRow, Rows - 1); row++)
            {
                for (int column = Math.Max(fromColumn, 0); column <= Math.Min(toColumn, Columns - 1); column++)
                {
                    (double x, double y) = Middle(column, row);
                    double along = (((x - a.X) * dx) + ((y - a.Y) * dy)) / squared;
                    if ((first && along < 0) || (last && along > 1))
                    {
                        continue;
                    }

                    double aside = (((x - a.X) * dy) - ((y - a.Y) * dx)) / length;
                    if (along is < 0 or > 1)
                    {
                        double t = Math.Clamp(along, 0, 1);
                        double fx = x - a.X - (dx * t), fy = y - a.Y - (dy * t);
                        aside = Math.CopySign(Math.Sqrt((fx * fx) + (fy * fy)), aside);
                    }

                    if (aside >= left && aside < right)
                    {
                        Set(column, row, symbol, colours);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Draws a one character wide line, so many metres right of a path. The character depends on which way the
    /// line runs there. With a dash and a gap it is broken.
    /// </summary>
    public void Stroke(
        IReadOnlyList<Position> line, double offset, Func<double, char> symbol, (int, int)? colours,
        double dash = 0, double gap = 0)
    {
        double travelled = 0;
        for (int i = 1; i < line.Count; i++)
        {
            Position a = line[i - 1], b = line[i];
            double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length <= 0)
            {
                continue;
            }

            char drawn = symbol(Math.Atan2(dy, dx));
            double ax = a.X + (dy / length * offset), ay = a.Y - (dx / length * offset);

            // One character in each column a flat piece crosses, or in each row a steep one does, at the point
            // level with the character's middle: a line never doubles up. Only what is in view is walked.
            bool flat = Math.Abs(dx) / MetresPerColumn >= Math.Abs(dy) / MetresPerRow;
            double start = flat ? (ax - _view.West) / MetresPerColumn : (_view.North - ay) / MetresPerRow;
            double change = flat ? dx / MetresPerColumn : -dy / MetresPerRow;
            int count = flat ? Columns : Rows;
            int first = (int)Math.Max(0, Math.Ceiling(Math.Min(start, start + change) - 0.5));
            int last = (int)Math.Min(count - 1, Math.Ceiling(Math.Max(start, start + change) - 0.5) - 1);
            for (int at = first; at <= last; at++)
            {
                double t = (at + 0.5 - start) / change;
                if (dash > 0 && (travelled + (t * length)) % (dash + gap) >= dash)
                {
                    continue;
                }

                (int column, int row) = CellAt(ax + (dx * t), ay + (dy * t));
                Set(flat ? at : column, flat ? row : at, drawn, colours);
            }

            travelled += length;
        }
    }

    /// <summary>Fills a polygon.</summary>
    public void Polygon(IReadOnlyList<Position> corners, char symbol, (int, int)? colours)
    {
        if (corners.Count < 3)
        {
            return;
        }

        double west = corners.Min(p => p.X), east = corners.Max(p => p.X);
        double south = corners.Min(p => p.Y), north = corners.Max(p => p.Y);
        (int fromColumn, int toRow) = CellAt(west, south);
        (int toColumn, int fromRow) = CellAt(east, north);
        for (int row = Math.Max(fromRow, 0); row <= Math.Min(toRow, Rows - 1); row++)
        {
            for (int column = Math.Max(fromColumn, 0); column <= Math.Min(toColumn, Columns - 1); column++)
            {
                (double x, double y) = Middle(column, row);
                bool inside = false;
                for (int i = 0, j = corners.Count - 1; i < corners.Count; j = i++)
                {
                    Position a = corners[i], b = corners[j];
                    if ((a.Y > y) != (b.Y > y) && x < ((b.X - a.X) * (y - a.Y) / (b.Y - a.Y)) + a.X)
                    {
                        inside = !inside;
                    }
                }

                if (inside)
                {
                    Set(column, row, symbol, colours);
                }
            }
        }
    }

    /// <summary>
    /// Fills the bare ground in a rectangle, outlined, with a mark in the middle of it; so a building takes all of
    /// its cell that no road or path does. Where that is too little for an outline, it is all marks.
    /// </summary>
    public void Fill(PlanRect box, char mark, (int, int)? colours)
    {
        int fromColumn = Math.Max(0, (int)Math.Ceiling(((box.West - _view.West) / MetresPerColumn) - 0.5));
        int toColumn = Math.Min(Columns - 1, (int)Math.Ceiling(((box.East - _view.West) / MetresPerColumn) - 0.5) - 1);
        int fromRow = Math.Max(0, (int)Math.Ceiling(((_view.North - box.North) / MetresPerRow) - 0.5));
        int toRow = Math.Min(Rows - 1, (int)Math.Ceiling(((_view.North - box.South) / MetresPerRow) - 0.5) - 1);

        var free = new HashSet<(int Column, int Row)>();
        for (int row = fromRow; row <= toRow; row++)
        {
            for (int column = fromColumn; column <= toColumn; column++)
            {
                if (_colours[row, column] is null && _chars[row, column] is MapView.Ground or MapView.Water or MapView.Tunnel)
                {
                    free.Add((column, row));
                }
            }
        }

        if (free.Count == 0)
        {
            return;
        }

        // The mark goes on the free character nearest the middle of them all.
        double middleColumn = free.Average(cell => cell.Column), middleRow = free.Average(cell => cell.Row);
        (int Column, int Row) centre = free.MinBy(cell =>
            Math.Abs(cell.Column - middleColumn) + (2 * Math.Abs(cell.Row - middleRow)));

        foreach ((int column, int row) in free)
        {
            bool west = !free.Contains((column - 1, row)), east = !free.Contains((column + 1, row));
            bool north = !free.Contains((column, row - 1)), south = !free.Contains((column, row + 1));

            // One character thick either way has no inside to outline.
            char symbol = (west && east) || (north && south) ? mark
                : (column, row) == centre ? mark
                : north ? (west ? '┌' : east ? '┐' : '─')
                : south ? (west ? '└' : east ? '┘' : '─')
                : west || east ? '│'
                : ' ';
            Set(column, row, symbol, colours);
        }
    }

    public MapPicture Picture()
    {
        var rows = new string[Rows];
        var line = new char[Columns];
        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                line[column] = _chars[row, column];
            }

            rows[row] = new string(line);
        }

        return new MapPicture(rows, _landUnder, _elevations) { Colours = _colours };
    }

    private (double X, double Y) Middle(int column, int row) =>
        (_view.West + ((column + 0.5) * MetresPerColumn), _view.North - ((row + 0.5) * MetresPerRow));

}
