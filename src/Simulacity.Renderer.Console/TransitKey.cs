using System.Text;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Console;

/// <summary>The colours that tell lines apart, and the key under the map that names them (decision 0050).</summary>
public static class TransitKey
{
    // Red, blue, magenta, purple, green and white: none is what a person or a car is drawn in.
    private static readonly (int Background, int Foreground)[] Colours =
        [(160, 15), (27, 15), (201, 16), (93, 15), (46, 16), (255, 16)];

    /// <summary>The colours of a line, as a background and a foreground.</summary>
    /// <param name="colour">The line's <see cref="LineSnapshot.Colour"/>.</param>
    public static (int Background, int Foreground) Of(int colour) => Colours[Math.Abs(colour) % Colours.Length];

    /// <summary>The character a line's route is drawn with: its place among the lines, from 1.</summary>
    public static char RouteSymbol(int index) => index < 9 ? (char)('1' + index) : '+';

    /// <summary>The key: what stops and vehicles look like, and each line with the digit of its route.</summary>
    /// <returns>The plain text, and the same with colour codes.</returns>
    public static (string Text, string Coloured) Legend(TransitSnapshot transit, bool showRoutes)
    {
        ArgumentNullException.ThrowIfNull(transit);

        bool trams = transit.Stops.Any(stop => stop.Mode == TransitModeSnapshot.Tram);
        bool trains = transit.Stops.Any(stop => stop.Mode == TransitModeSnapshot.Train);
        bool metro = transit.Stops.Any(stop => stop.Mode == TransitModeSnapshot.Metro);
        bool buses = (!trams && !trains && !metro) || transit.Stops.Any(stop => stop.Mode == TransitModeSnapshot.Bus);

        // What a digit after a stop means is said once, after the first kind of stop.
        var keys = new List<(char Stop, string StopName, char Vehicle, string VehicleName)>();
        if (buses)
        {
            keys.Add((MapView.Stop, "bus stop", MapView.Bus, "bus"));
        }

        if (trams)
        {
            keys.Add((MapView.TramStop, "tram stop", MapView.Tram, "tram"));
        }

        if (trains)
        {
            keys.Add((MapView.TrainStation, "station", MapView.Train, "train"));
        }

        if (metro)
        {
            keys.Add((MapView.MetroStation, "metro station", MapView.Train, "metro train"));
        }

        var text = new StringBuilder();
        for (int i = 0; i < keys.Count; i++)
        {
            text.Append(keys[i].Stop).Append(' ').Append(keys[i].StopName)
                .Append(i == 0 ? " (digit: people waiting)" : string.Empty)
                .Append("   ").Append(keys[i].Vehicle).Append(' ').Append(keys[i].VehicleName).Append("   ");
        }

        var coloured = new StringBuilder(text.ToString());
        text.Append(showRoutes ? "Routes:" : "Lines (T draws their routes):");
        coloured.Append(showRoutes ? "Routes:" : "Lines (T draws their routes):");
        Dictionary<int, string> names = transit.Stops.ToDictionary(stop => stop.Id, stop => stop.Name);
        for (int i = 0; i < transit.Lines.Count; i++)
        {
            LineSnapshot line = transit.Lines[i];
            string stops = string.Join("-", line.Stops[0].Select(id => names.GetValueOrDefault(id, "?")));
            string rest = $" line {line.Name}: {stops}{(line.Suspended is null ? string.Empty : " (suspended)")}"
                + $" ({line.Waiting} waiting, {line.Carried} carried, {line.LeftBehind} left behind)";
            (int background, int foreground) = Of(line.Colour);
            text.Append("  ").Append(RouteSymbol(i)).Append(rest);
            coloured.Append("  ").Append($"\u001b[48;5;{background};38;5;{foreground}m{RouteSymbol(i)}\u001b[0m").Append(rest);
        }

        return (text.ToString(), coloured.ToString());
    }
}
