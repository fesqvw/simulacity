using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Simulacity.Core;
using System.Text;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Simulator;

// Commands for public transport: stops and lines (decision 0050).
public sealed partial class CommandInterpreter
{
    // How near a road a point must be to put a stop on it, and how far off its middle to say which side.
    private const double StopReach = 20;
    private const double LeastOffCentre = 0.1;

    private Outcome AddStop(string[] arguments)
    {
        const string usage = "Usage: stop <name> <x,y[,z]> [both] [mode=bus|tram|train|metro], with the point on the side of the road to stop on.";
        bool both = false;
        if (arguments.Length < 2)
        {
            return Fail(usage);
        }

        TransitMode? mode = null;
        foreach (string option in arguments[2..])
        {
            if (option.Equals("both", StringComparison.OrdinalIgnoreCase) && !both)
            {
                both = true;
            }
            else if (mode is null && option.StartsWith("mode=", StringComparison.OrdinalIgnoreCase)
                && TryParseName(option["mode=".Length..], out TransitMode given) && Enum.IsDefined(given))
            {
                mode = given;
            }
            else
            {
                return Fail(usage);
            }
        }

        if (!TryFindForStop(arguments[1], mode ?? TransitMode.Bus, out RoadSegment? road, out double along, out Point3 point, out Outcome? failure))
        {
            return failure!.Value;
        }

        RoadNetwork roads = World.Roads;

        // How far the point is to the left of the road, seen from its start.
        PolylineSample there = Polyline.SampleAt(roads.PolylineOf(road.Id), along);
        double left = (Math.Cos(there.Heading) * (point.Y - there.Position.Y))
            - (Math.Sin(there.Heading) * (point.X - there.Position.X));
        if (!both && Math.Abs(left) < LeastOffCentre)
        {
            return Fail("That is on the middle of the road: give a point on one side of it, or add 'both'.");
        }

        try
        {
            IReadOnlyList<Stop> added = World.AddStop(
                arguments[0], new RoadPoint(road.Id, along), forward: left <= 0, mode ?? TransitMode.Bus, both);
            return Ok(
                $"Added {(added.Count == 2 ? "stops, one each way," : "a stop")} called {arguments[0]} on road {road.Id}, {Format(along)} m along.",
                changed: true);
        }
        catch (ArgumentException exception)
        {
            return Fail(exception.Message);
        }
    }

    private Outcome AddStation(string[] arguments)
    {
        const string usage = "Usage: station <name> <x,y[,z]> [mode=train|metro], with the point on the railway.";
        TransitMode? mode = null;
        if (arguments.Length == 3 && arguments[2].StartsWith("mode=", StringComparison.OrdinalIgnoreCase)
            && TryParseName(arguments[2]["mode=".Length..], out TransitMode given) && World.IsStation(given))
        {
            mode = given;
        }
        else if (arguments.Length != 2)
        {
            return Fail(usage);
        }

        if (!TryFindForStop(arguments[1], TransitMode.Train, out RoadSegment? track, out double along, out _, out Outcome? failure))
        {
            return failure!.Value;
        }

        var at = new RoadPoint(track.Id, along);
        TransitMode kind = mode ?? (World.IsUnderground(at) ? TransitMode.Metro : TransitMode.Train);
        try
        {
            World.AddStop(arguments[0], at, forward: true, kind, both: true);
            return Ok(
                $"Added {(kind == TransitMode.Metro ? "metro station" : "station")} {arguments[0]} on railway {track.Id}, {Format(along)} m along.",
                changed: true);
        }
        catch (ArgumentException exception)
        {
            return Fail(exception.Message);
        }
    }

    // The point given for a stop, and the nearest way there that its vehicles can use.
    private bool TryFindForStop(
        string text, TransitMode mode, [NotNullWhen(true)] out RoadSegment? road, out double along, out Point3 point,
        out Outcome? failure)
    {
        (road, along, failure) = (null, 0, null);
        if (!TryParsePoint(text, out point, out string? error))
        {
            failure = Fail(error);
            return false;
        }

        (TravelModes by, string way) = mode switch
        {
            TransitMode.Tram => (TravelModes.Tram, "track"),
            TransitMode.Train or TransitMode.Metro => (TravelModes.Train, "railway"),
            _ => (TravelModes.Car, "road"),
        };
        if (!World.Roads.TryFindRoadNear(point, StopReach, out road, out along, by))
        {
            failure = Fail($"There is no {way} within {Format(StopReach)} m of {FormatPoint(point)}.");
            return false;
        }

        return true;
    }

    private static string ModeName(TransitMode? mode) => (mode ?? TransitMode.Bus).ToString().ToLowerInvariant();

    private static string Vehicles(TransitMode mode) => mode switch
    {
        TransitMode.Bus => "buses",
        TransitMode.Tram => "trams",
        _ => "trains",
    };

    private Outcome RemoveStop(string[] arguments)
    {
        if (arguments.Length != 1)
        {
            return Fail("Usage: remove-stop <name>.");
        }

        if (World.RemoveStop(arguments[0]) == 0)
        {
            return Fail($"There is no stop called {arguments[0]}. Type 'stops' to list them.");
        }

        Simulation.Transit?.Tidy();
        return Ok($"Removed stop {arguments[0]}.", changed: true);
    }

    private string ListStops()
    {
        IReadOnlyCollection<Stop> stops = World.Transit.Stops;
        if (stops.Count == 0)
        {
            return "There are no stops yet. Add one with 'stop'.";
        }

        var text = new StringBuilder("Stops:");
        foreach (Stop stop in stops)
        {
            Point3 at = stop.At.PositionIn(World.Roads);
            text.AppendLine().Append(
                CultureInfo.InvariantCulture,
                $"  {stop.Name} ({ModeName(stop.Mode)}): {(World.IsStation(stop.Mode) ? "railway" : "road")} {stop.At.Segment}, {Format(stop.At.Offset)} m along, at {FormatPoint(at)}, heading {Compass(stop)}; {Simulation.Transit?.WaitingAt(stop.Id) ?? 0} waiting");
        }

        return text.ToString();
    }

    private string Compass(Stop stop)
    {
        double heading = Polyline.SampleAt(World.Roads.PolylineOf(stop.At.Segment), stop.At.Offset).Heading
            + (stop.Forward ? 0 : Math.PI);
        string[] points = ["east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east"];
        int eighth = (int)Math.Round(heading / (Math.PI / 4));
        return points[((eighth % 8) + 8) % 8];
    }

    private Outcome AddLine(string[] arguments)
    {
        const string usage = "Usage: line <bus|tram|train|metro> <name> <stop> <stop>… [return|loop] [every=<s>] [capacity=<n>].";
        if (arguments.Length < 4 || !TryParseName(arguments[0], out TransitMode mode))
        {
            return Fail(usage);
        }

        var stops = new List<string>();
        LineShape? shape = null;
        double? every = null;
        int? capacity = null;
        foreach (string word in arguments[2..])
        {
            string lower = word.ToLowerInvariant();
            if (lower is "return" or "loop" && shape is null)
            {
                shape = lower == "return" ? LineShape.Return : LineShape.Loop;
            }
            else if (lower.StartsWith("every=", StringComparison.Ordinal) && every is null)
            {
                if (!TryParseNumber(lower["every=".Length..], out double seconds) || seconds > MaxRunSeconds)
                {
                    return Fail(usage);
                }

                every = seconds;
            }
            else if (lower.StartsWith("capacity=", StringComparison.Ordinal) && capacity is null)
            {
                if (!TryParseInt(lower["capacity=".Length..], out int people))
                {
                    return Fail(usage);
                }

                capacity = people;
            }
            else if (word.Contains('=', StringComparison.Ordinal) || shape is not null)
            {
                return Fail(usage);
            }
            else
            {
                stops.Add(word);
            }
        }

        try
        {
            Line line = World.AddLine(
                arguments[1], mode, stops, shape ?? LineShape.OneWay, every ?? (mode == TransitMode.Metro ? 180 : 300),
                capacity ?? mode switch { TransitMode.Tram => 200, TransitMode.Train => 400, TransitMode.Metro => 600, _ => 70 });
            return Ok($"Added {ModeName(line.Mode)} line {line.Name}: {DescribeLine(line)}.", changed: true);
        }
        catch (ArgumentException exception)
        {
            return Fail(exception.Message);
        }
    }

    private Outcome RemoveLine(string[] arguments)
    {
        if (arguments.Length != 1)
        {
            return Fail("Usage: remove-line <name>.");
        }

        if (!World.RemoveLine(arguments[0]))
        {
            return Fail($"There is no line called {arguments[0]}. Type 'lines' to list them.");
        }

        Simulation.Transit?.Tidy();
        return Ok($"Removed line {arguments[0]}.", changed: true);
    }

    // The stops of a line in order, how long it is and how often it runs.
    private string DescribeLine(Line line)
    {
        string route = string.Join(", ", line.Patterns[0].Select(id => World.Transit.Find(id)?.Name ?? "(removed)"))
            + (line.Patterns.Count > 1 ? " and back" : string.Empty);
        LineCheck check = World.Transit.Check(line);
        string length = check.Suspended is { } why ? $"suspended: {why}" : $"{Format(check.Metres)} m";
        return $"{route}; {length}; every {Format(line.IntervalSeconds)} s, holding {line.Capacity}";
    }

    private string ListLines()
    {
        IReadOnlyCollection<Line> lines = World.Transit.Lines;
        if (lines.Count == 0)
        {
            return "There are no lines yet. Add one with 'line'.";
        }

        var text = new StringBuilder("Lines:");
        foreach (Line line in lines)
        {
            int out_ = Simulation.Transit?.Vehicles.Count(agent => agent.Line == line.Id) ?? 0;
            text.AppendLine().Append(
                CultureInfo.InvariantCulture,
                $"  {line.Name} ({ModeName(line.Mode)}): {DescribeLine(line)}; {out_} {(out_ == 1 ? (World.IsStation(line.Mode) ? "train" : ModeName(line.Mode)) : Vehicles(line.Mode))} out, {Simulation.Transit?.DeparturesOf(line.Id) ?? 0} sent; {Simulation.Transit?.WaitingFor(line.Id) ?? 0} waiting, {Simulation.Transit?.CarriedOn(line.Id) ?? 0} carried, {Simulation.Transit?.LeftBehindOn(line.Id) ?? 0} left behind");
        }

        return text.ToString();
    }

    // Runs a command, and says which lines it suspended or set running again, whatever kind of edit it was.
    private Outcome NotingLines(Func<Outcome> command)
    {
        Guid world = World.Id;
        Dictionary<LineId, bool> before = World.Transit.Lines.ToDictionary(line => line.Id, IsSuspended);
        Outcome outcome = command();
        if (!outcome.Changed)
        {
            return outcome;
        }

        // Vehicles of a line that can't run go at once, putting down whoever is aboard.
        Simulation.Transit?.Tidy();
        var text = new StringBuilder(outcome.Output);
        foreach (Line line in World.Transit.Lines)
        {
            bool was = World.Id == world && before.GetValueOrDefault(line.Id);
            if (World.Transit.Check(line).Suspended is { } why)
            {
                if (!was)
                {
                    text.AppendLine().Append(CultureInfo.InvariantCulture, $"Line {line.Name} is suspended: {why}.");
                }
            }
            else if (was)
            {
                text.AppendLine().Append(CultureInfo.InvariantCulture, $"Line {line.Name} is running again.");
            }
        }

        return outcome with { Output = text.ToString() };

        bool IsSuspended(Line line) => World.Transit.Check(line).Suspended is not null;
    }

    // A line's vehicles are run by it alone.
    private Outcome? OwnedByLine(Agent agent) =>
        Simulation.Transit?.Owns(agent) == true
            ? Fail($"Agent {agent.Id} is a {KindName(agent)} of line {World.Transit.Find(agent.Line!.Value)?.Name}, which runs it. Use 'remove-line' to stop the line.")
            : null;
}
