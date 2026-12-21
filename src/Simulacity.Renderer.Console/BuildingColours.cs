namespace Simulacity.Renderer.Console;

/// <summary>
/// The colours of the building characters (decision 0018), and the key that explains them. Like the
/// height colours (decision 0015), they're ANSI escape codes for 256-colour terminals, and without
/// colour the letters alone tell the types apart.
/// </summary>
public static class BuildingColours
{
    private const int Text = 15;
    private const string Reset = "\u001b[0m";

    // Residential blue, commercial purple, industrial red: none of them is in the height colours.
    private static readonly (char Glyph, string Name, int Background)[] Types =
    [
        (MapView.Residential, "residential", 33),
        (MapView.Commercial, "commercial", 127),
        (MapView.Industrial, "industrial", 160),
    ];

    /// <summary>The colours of a building character, as a background and a foreground, or null for any other character.</summary>
    public static (int Background, int Foreground)? Of(char glyph)
    {
        foreach ((char candidate, _, int background) in Types)
        {
            if (candidate == glyph)
            {
                return (background, Text);
            }
        }

        return null;
    }

    /// <summary>The key to the building characters, to print under the map.</summary>
    /// <returns>The plain text, and the same with colour codes.</returns>
    public static (string Text, string Coloured) Legend()
    {
        var text = new System.Text.StringBuilder("Buildings:");
        var coloured = new System.Text.StringBuilder("Buildings:");
        foreach ((char glyph, string name, int background) in Types)
        {
            text.Append("  ").Append(glyph).Append(' ').Append(name);
            coloured.Append("  ")
                .Append($"\u001b[48;5;{background};38;5;{Text}m").Append(glyph).Append(Reset)
                .Append(' ').Append(name);
        }

        return (text.ToString(), coloured.ToString());
    }
}
