using System.Globalization;
using System.Text;

namespace Simulacity.Import.Osm;

/// <summary>What happened to some of the data.</summary>
public enum ReportKind
{
    /// <summary>It was left out.</summary>
    Dropped,

    /// <summary>It was imported differently from what the file says.</summary>
    Changed,

    /// <summary>Something to know about it.</summary>
    Note,
}

/// <summary>One line of a report: how many of something, and why.</summary>
public sealed record ReportLine(ReportKind Kind, string What, int Count);

/// <summary>What an import left out or changed, and why, counted.</summary>
public sealed class ImportReport
{
    private readonly Dictionary<(ReportKind Kind, string What), int> _counts = [];

    /// <summary>The lines, by kind and then the most first.</summary>
    public IReadOnlyList<ReportLine> Lines =>
    [
        .. _counts.Select(pair => new ReportLine(pair.Key.Kind, pair.Key.What, pair.Value))
            .OrderBy(line => line.Kind).ThenByDescending(line => line.Count).ThenBy(line => line.What, StringComparer.Ordinal),
    ];

    /// <summary>How many were counted under some words; 0 if none.</summary>
    public int Count(ReportKind kind, string what) => _counts.GetValueOrDefault((kind, what));

    internal void Add(ReportKind kind, string what, int count = 1)
    {
        if (count > 0)
        {
            _counts[(kind, what)] = Count(kind, what) + count;
        }
    }

    internal void Drop(string what, int count = 1) => Add(ReportKind.Dropped, what, count);

    internal void Change(string what, int count = 1) => Add(ReportKind.Changed, what, count);

    internal void Note(string what, int count = 1) => Add(ReportKind.Note, what, count);

    /// <summary>The report as text, one line for each, under its kind.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        foreach (IGrouping<ReportKind, ReportLine> kind in Lines.GroupBy(line => line.Kind))
        {
            text.AppendLine(kind.Key switch { ReportKind.Dropped => "Dropped:", ReportKind.Changed => "Changed:", _ => "Notes:" });
            foreach (ReportLine line in kind)
            {
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  {line.Count,6}  {line.What}"));
            }
        }

        return text.ToString().TrimEnd();
    }
}
