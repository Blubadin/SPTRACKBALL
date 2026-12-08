using System.Windows.Media;
using Sptb.Domain;

namespace Sptb.Desktop.Timeline;

/// <summary>
/// Deterministic, frozen colour palette mapping template buttons and event codes to distinct, theme-legible colours.
/// </summary>
public static class TimelineButtonPalette
{
    private static readonly Color[] PaletteColors =
    [
        Color.FromRgb(0xEF, 0x6C, 0x57), // coral red (SHOT)
        Color.FromRgb(0xF5, 0xA6, 0x23), // amber
        Color.FromRgb(0xE0, 0xC1, 0x3A), // gold
        Color.FromRgb(0x4C, 0xAF, 0x50), // green
        Color.FromRgb(0xE5, 0x53, 0x4B), // crimson (FOUL)
        Color.FromRgb(0x2E, 0xCC, 0x71), // emerald (BALL_WON)
        Color.FromRgb(0xD9, 0x77, 0x86), // rose (BALL_LOST)
        Color.FromRgb(0x3B, 0x9E, 0xFF), // sky blue (ATTACK)
        Color.FromRgb(0x00, 0xB8, 0xD9), // cyan (PASS)
        Color.FromRgb(0x26, 0xA6, 0x9A), // teal
        Color.FromRgb(0x7E, 0x57, 0xC2), // purple
        Color.FromRgb(0xAB, 0x47, 0xBC), // violet
        Color.FromRgb(0x5C, 0x6B, 0xC0), // indigo
        Color.FromRgb(0xEC, 0x40, 0x7A), // pink
        Color.FromRgb(0x8D, 0x6E, 0x63), // warm brown
        Color.FromRgb(0x78, 0x90, 0x9C), // slate
        Color.FromRgb(0xD4, 0xE1, 0x57), // lime
        Color.FromRgb(0xFF, 0x70, 0x43), // deep orange
        Color.FromRgb(0x29, 0xB6, 0xF6), // light blue
        Color.FromRgb(0x9C, 0xCC, 0x65), // light green
    ];

    private static readonly SolidColorBrush[] FrozenBrushes = BuildFrozenBrushes();
    private static readonly Pen[] FrozenPens15 = BuildFrozenPens(1.5);
    private static readonly Pen[] FrozenPens25 = BuildFrozenPens(2.5);

    /// <summary>Gets the deterministic colour for a button at <paramref name="index"/> in a template.</summary>
    public static Color ColorAt(int index) => PaletteColors[((index % PaletteColors.Length) + PaletteColors.Length) % PaletteColors.Length];

    /// <summary>Gets a frozen <see cref="SolidColorBrush"/> for a button at <paramref name="index"/> in a template.</summary>
    public static SolidColorBrush BrushAt(int index) => FrozenBrushes[((index % FrozenBrushes.Length) + FrozenBrushes.Length) % FrozenBrushes.Length];

    /// <summary>Gets a cached frozen <see cref="Pen"/> for a button's colour (zero allocation during OnRender).</summary>
    public static Pen StemPenForBrush(SolidColorBrush brush, bool selected)
    {
        var idx = Array.IndexOf(FrozenBrushes, brush);
        if (idx >= 0) return selected ? FrozenPens25[idx] : FrozenPens15[idx];
        var p = new Pen(brush, selected ? 2.5 : 1.5);
        p.Freeze();
        return p;
    }

    /// <summary>Gets the colour for <paramref name="code"/> given the active template's buttons, falling back to a deterministic code hash.</summary>
    public static Color ColorForCode(string code, IReadOnlyList<CodeButton>? buttons)
    {
        if (buttons is not null)
        {
            for (var i = 0; i < buttons.Count; i++)
            {
                if (string.Equals(buttons[i].Code, code, StringComparison.Ordinal))
                {
                    return ColorAt(i);
                }
            }
        }

        return ColorAt(StableHash(code));
    }

    /// <summary>Gets a frozen <see cref="SolidColorBrush"/> for <paramref name="code"/> given the active template's buttons.</summary>
    public static SolidColorBrush BrushForCode(string code, IReadOnlyList<CodeButton>? buttons)
    {
        if (buttons is not null)
        {
            for (var i = 0; i < buttons.Count; i++)
            {
                if (string.Equals(buttons[i].Code, code, StringComparison.Ordinal))
                {
                    return BrushAt(i);
                }
            }
        }

        return BrushAt(StableHash(code));
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            var h = 23;
            foreach (var ch in text)
            {
                h = (h * 31) + ch;
            }

            return h & 0x7FFFFFFF;
        }
    }

    private static SolidColorBrush[] BuildFrozenBrushes()
    {
        var arr = new SolidColorBrush[PaletteColors.Length];
        for (var i = 0; i < PaletteColors.Length; i++)
        {
            var brush = new SolidColorBrush(PaletteColors[i]);
            brush.Freeze();
            arr[i] = brush;
        }

        return arr;
    }

    private static Pen[] BuildFrozenPens(double thickness)
    {
        var arr = new Pen[FrozenBrushes.Length];
        for (var i = 0; i < FrozenBrushes.Length; i++)
        {
            var pen = new Pen(FrozenBrushes[i], thickness);
            pen.Freeze();
            arr[i] = pen;
        }

        return arr;
    }
}
