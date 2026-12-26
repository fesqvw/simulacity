using System.Text;

namespace Simulacity.Renderer.Console;

/// <summary>A set of map characters that each have a background colour, and the key that explains them.</summary>
/// <param name="title">What the key is headed with.</param>
/// <param name="foreground">The text colour used on every background.</param>
/// <param name="entries">The characters, in the order the key lists them.</param>
internal sealed class GlyphKey(string title, int foreground, params (char Glyph, string Name, int Background)[] entries)
{
    private const string Reset = "\u001b[0m";

    public (int Background, int Foreground)? Of(char glyph)
    {
        foreach ((char candidate, _, int background) in entries)
        {
            if (candidate == glyph)
            {
                return (background, foreground);
            }
        }

        return null;
    }

    public (string Text, string Coloured) Legend()
    {
        var text = new StringBuilder(title).Append(':');
        var coloured = new StringBuilder(title).Append(':');
        foreach ((char glyph, string name, int background) in entries)
        {
            text.Append("  ").Append(glyph).Append(' ').Append(name);
            coloured.Append("  ")
                .Append($"\u001b[48;5;{background};38;5;{foreground}m").Append(glyph).Append(Reset)
                .Append(' ').Append(name);
        }

        return (text.ToString(), coloured.ToString());
    }
}
