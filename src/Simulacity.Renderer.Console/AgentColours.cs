namespace Simulacity.Renderer.Console;

/// <summary>
/// The colours of the agent characters (decision 0019), and the key that explains them. Like the
/// building and height colours, they're ANSI escape codes for 256-colour terminals, and without colour
/// the letters alone tell a person from a vehicle.
/// </summary>
public static class AgentColours
{
    private const int Text = 16;

    // A person is bright yellow, a vehicle bright cyan and a held-up vehicle orange, with dark text: lighter than anything the
    // height and building colours use, so agents stand out from them.
    private static readonly GlyphKey Key = new(
        "Agents",
        Text,
        (MapView.Person, "person", 226),
        (MapView.Vehicle, "vehicle", 51),
        (MapView.HeldUpVehicle, "held-up vehicle", 208),
        (MapView.Bus, "bus", 201),
        (MapView.Tram, "tram", 183),
        (MapView.Train, "train", 159));

    /// <summary>The colours of an agent character, as a background and a foreground, or null for any other character.</summary>
    public static (int Background, int Foreground)? Of(char glyph) => Key.Of(glyph);

    /// <summary>The key to the agent characters, to print under the map.</summary>
    /// <returns>The plain text, and the same with colour codes.</returns>
    public static (string Text, string Coloured) Legend() => Key.Legend();
}
