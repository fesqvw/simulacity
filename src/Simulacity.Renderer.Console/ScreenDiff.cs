namespace Simulacity.Renderer.Console;

/// <summary>Which lines of the screen differ from what is on it, so a redraw writes only those (decision 0068).</summary>
public sealed class ScreenDiff
{
    private readonly List<string> _shown = [];

    /// <summary>Forgets what is on screen, after it was cleared.</summary>
    public void Reset() => _shown.Clear();

    /// <summary>The lines to write, by row, to turn what is on screen into these.</summary>
    public IReadOnlyList<(int Row, string Text)> Changes(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var changed = new List<(int, string)>();
        for (int row = 0; row < lines.Count; row++)
        {
            if (row == _shown.Count)
            {
                _shown.Add(lines[row]);
            }
            else if (_shown[row] == lines[row])
            {
                continue;
            }
            else
            {
                _shown[row] = lines[row];
            }

            changed.Add((row, lines[row]));
        }

        return changed;
    }
}
