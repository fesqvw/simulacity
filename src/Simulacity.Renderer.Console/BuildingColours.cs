namespace Simulacity.Renderer.Console;

/// <summary>
/// The colours of the building characters (decision 0018), and the key that explains them. Like the
/// height colours (decision 0015), they're ANSI escape codes for 256-colour terminals, and without
/// colour the letters alone tell the types apart.
/// </summary>
public static class BuildingColours
{
    private const int Text = 15;

    // Residential blue, commercial purple, industrial red: none of them is in the height colours.
    private static readonly GlyphKey Key = new(
        "Buildings",
        Text,
        (MapView.Residential, "residential", 33),
        (MapView.Commercial, "commercial", 127),
        (MapView.Industrial, "industrial", 160));

    /// <summary>The colours of a building character, as a background and a foreground, or null for any other character.</summary>
    public static (int Background, int Foreground)? Of(char glyph) => Key.Of(glyph);

    /// <summary>The key to the building characters, to print under the map.</summary>
    /// <returns>The plain text, and the same with colour codes.</returns>
    public static (string Text, string Coloured) Legend() => Key.Legend();
}
