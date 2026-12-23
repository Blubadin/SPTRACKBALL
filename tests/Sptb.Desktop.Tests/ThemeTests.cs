// Adapted from SportScout v2 tests/SportScout.Design.Tests/{ContrastSpec,ContrastTests,TokenTests}.cs (read-only reference, C:\dev\SportScout); namespace, token set and
// pairs changed (team and overlay colours added, no high-contrast/density sets).
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;
using Sptb.Desktop.Theming;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>WCAG 2.x relative luminance and contrast ratio.</summary>
internal static class Wcag
{
    public static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }

    public static double Ratio(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }
}

/// <summary>One foreground/background pair the UI really draws, with its floor: text ≥ 4.5:1, essential non-text (boundaries, focus ring, indicators, overlay strokes) ≥ 3:1.</summary>
internal sealed record ContrastPair(string Foreground, string Background, double Minimum, string Use);

/// <summary>Theme tokens: same keys in both themes, every drawn pair meets its contrast floor, styles use tokens only.</summary>
public sealed partial class ThemeTests
{
    private static readonly HashSet<string> ColorProperties = new(StringComparer.Ordinal)
    {
        "Background", "Foreground", "BorderBrush", "Fill", "Stroke", "CaretBrush", "SelectionBrush", "SelectionTextBrush", "Color", "OpacityMask",
    };

    public static TheoryData<ThemeKind> Themes => new() { ThemeKind.Dark, ThemeKind.Light };

    private static IReadOnlyList<ContrastPair> Pairs { get; } = BuildPairs();

    private static Dictionary<string, Color> LoadColors(ThemeKind theme) => Sta.Run(() =>
    {
        var dictionary = new ResourceDictionary { Source = ThemeManager.ThemeUri(theme) };
        return dictionary.Keys.Cast<object>().Where(k => dictionary[k] is SolidColorBrush)
            .ToDictionary(k => (string)k, k => ((SolidColorBrush)dictionary[k]).Color, StringComparer.Ordinal);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_pair_the_ui_draws_meets_its_contrast_floor(ThemeKind theme)
    {
        var colors = LoadColors(theme);
        var failures = Pairs
            .Select(p => (Pair: p, Ratio: Wcag.Ratio(colors[p.Foreground], colors[p.Background])))
            .Where(x => x.Ratio < x.Pair.Minimum)
            .Select(x => $"{theme}: {x.Pair.Foreground} on {x.Pair.Background} = {x.Ratio:0.00} < {x.Pair.Minimum:0.0} ({x.Pair.Use})")
            .ToList();
        Assert.Empty(failures);
    }

    [Fact]
    public void The_ratio_formula_matches_known_wcag_values()
    {
        Assert.Equal(21.0, Wcag.Ratio(Colors.Black, Colors.White), 3);
        Assert.Equal(1.0, Wcag.Ratio(Colors.White, Colors.White), 6);
        Assert.Equal(4.54, Wcag.Ratio(Color.FromRgb(0x76, 0x76, 0x76), Colors.White), 2);
    }

    [Fact]
    public void Dark_and_light_define_exactly_the_same_keys_including_the_team_colours()
    {
        var dark = LoadColors(ThemeKind.Dark).Keys.Order(StringComparer.Ordinal).ToList();
        var light = LoadColors(ThemeKind.Light).Keys.Order(StringComparer.Ordinal).ToList();
        Assert.Equal(dark, light);
        foreach (var required in new[] { "Surface.Canvas", "Surface.Panel", "Surface.Video", "Border.Subtle", "Text.Primary", "Accent.Default", "Team.A", "Team.B", "Overlay.TeamA", "Overlay.TeamB", "Overlay.Unknown", "Overlay.Ball", "Overlay.BallInterpolated", "Status.Error", "Focus.Ring" })
        {
            Assert.Contains(required, dark);
        }
    }

    [Fact]
    public void The_video_area_and_its_overlays_look_the_same_in_every_theme()
    {
        var dark = LoadColors(ThemeKind.Dark);
        var light = LoadColors(ThemeKind.Light);
        foreach (var key in new[] { "Surface.Video", "Text.OnVideo", "Overlay.TeamA", "Overlay.TeamB", "Overlay.Unknown", "Overlay.Ball", "Overlay.BallInterpolated" })
        {
            Assert.Equal(dark[key], light[key]);
        }
    }

    [Fact]
    public void The_two_teams_are_far_apart_in_hue_not_only_in_lightness()
    {
        foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            var colors = LoadColors(theme);
            var a = System.Drawing.Color.FromArgb(colors["Team.A"].R, colors["Team.A"].G, colors["Team.A"].B).GetHue();
            var b = System.Drawing.Color.FromArgb(colors["Team.B"].R, colors["Team.B"].G, colors["Team.B"].B).GetHue();
            var distance = Math.Min(Math.Abs(a - b), 360 - Math.Abs(a - b));
            Assert.True(distance >= 90, $"{theme}: team hues only {distance:0} degrees apart");
        }
    }

    /// <summary>
    /// T39: the four states a track can be in stay apart for colour-blind people. Simulation of Machado, Oliveira and Fernandes (2009), severity 1.0, applied to linear RGB; distance is CIE76 in CIELAB (D65).
    /// The floor of 15 is several times the just noticeable difference (about 2.3), enough for two neighbouring runs a few pixels wide; shape differs as well, so colour is never the only cue.
    /// </summary>
    [Theory]
    [MemberData(nameof(Themes))]
    public void The_seen_bar_states_stay_apart_for_colour_blind_people(ThemeKind theme)
    {
        const double Floor = 15;
        var colors = LoadColors(theme);
        var vision = new (string Name, double[] M)[]
        {
            ("normal", [1, 0, 0, 0, 1, 0, 0, 0, 1]),
            ("protanopia", [0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998]),
            ("deuteranopia", [0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881]),
            ("tritanopia", [1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900]),
        };
        string[] states = ["Seen", "Filled", "Missing", "Edited"];
        var failures = new List<string>();
        foreach (var (name, matrix) in vision)
        {
            for (var i = 0; i < states.Length; i++)
            {
                for (var j = i + 1; j < states.Length; j++)
                {
                    var a = Lab(colors["SeenBar." + states[i]], matrix);
                    var b = Lab(colors["SeenBar." + states[j]], matrix);
                    var distance = Math.Sqrt(Math.Pow(a.L - b.L, 2) + Math.Pow(a.A - b.A, 2) + Math.Pow(a.B - b.B, 2));
                    if (distance < Floor)
                    {
                        failures.Add($"{theme}, {name}: {states[i]} and {states[j]} are {distance:0.0} apart");
                    }
                }
            }
        }

        Assert.Empty(failures);
    }

    private static (double L, double A, double B) Lab(Color color, double[] m)
    {
        static double Linear(byte value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : ((24389.0 / 27 * t) + 16) / 116;

        double[] rgb = [Linear(color.R), Linear(color.G), Linear(color.B)];
        double Row(int row) => Math.Clamp((m[row * 3] * rgb[0]) + (m[(row * 3) + 1] * rgb[1]) + (m[(row * 3) + 2] * rgb[2]), 0, 1);
        var (r, g, blue) = (Row(0), Row(1), Row(2));
        var x = F(((0.4124564 * r) + (0.3575761 * g) + (0.1804375 * blue)) / 0.95047);
        var y = F((0.2126729 * r) + (0.7151522 * g) + (0.0721750 * blue));
        var z = F(((0.0193339 * r) + (0.1191920 * g) + (0.9503041 * blue)) / 1.08883);
        return ((116 * y) - 16, 500 * (x - y), 200 * (y - z));
    }

    [Fact]
    public void Xaml_uses_token_keys_only_never_a_literal_colour_or_a_fixed_text_height()
    {
        var failures = new List<string>();
        foreach (var file in Repo.DesktopFiles("*.xaml").Where(f => !Path.GetFileName(f).StartsWith("Tokens.", StringComparison.Ordinal)))
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                var name = element.Name.LocalName;
                if (name is "SolidColorBrush" or "LinearGradientBrush" or "RadialGradientBrush" or "Color")
                {
                    failures.Add($"{Path.GetFileName(file)}: <{name}> element");
                }

                foreach (var attribute in element.Attributes())
                {
                    if (ColorProperties.Contains(attribute.Name.LocalName) && !attribute.Value.StartsWith('{'))
                    {
                        failures.Add($"{Path.GetFileName(file)}: {name}.{attribute.Name.LocalName}=\"{attribute.Value}\"");
                    }

                    if (HexColor().IsMatch(attribute.Value) && !attribute.Value.StartsWith("&#x", StringComparison.Ordinal))
                    {
                        failures.Add($"{Path.GetFileName(file)}: hex colour in {name}.{attribute.Name.LocalName}");
                    }
                }

                if (name == "Setter" && (string?)element.Attribute("Property") is { } property)
                {
                    var value = (string?)element.Attribute("Value");
                    if (ColorProperties.Contains(property) && value is not null && !value.StartsWith('{'))
                    {
                        failures.Add($"{Path.GetFileName(file)}: Setter {property}=\"{value}\"");
                    }

                    if (property is "Height" or "MaxHeight" && (string?)element.Parent?.Attribute("TargetType") is "TextBox" or "Button" or "ComboBox" or "ComboBoxItem" or "RadioButton")
                    {
                        failures.Add($"{Path.GetFileName(file)}: fixed {property} on a text control (Thai tone marks would be cut; use MinHeight)");
                    }
                }

                if (name is "TextBlock" or "TextBox" or "Button" or "ComboBox" or "ContentPresenter" or "RadioButton" && element.Attribute("Height") is not null)
                {
                    failures.Add($"{Path.GetFileName(file)}: Height on <{name}>");
                }
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void No_resource_key_is_defined_twice_across_the_theme_files()
    {
        // A style named like a colour token (e.g. a TextBlock style "Text.Secondary") makes WPF hand a brush to Style and crash at load.
        var x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var keys = Repo.DesktopFiles("*.xaml")
            .Where(f => Path.GetFileName(f) is not "Tokens.Light.xaml") // the light set repeats the dark keys on purpose (one is loaded at a time)
            .SelectMany(f => XDocument.Load(f).Root!.Elements().Select(e => (string?)e.Attribute(XName.Get("Key", x))).OfType<string>().Select(k => (File: Path.GetFileName(f), Key: k)))
            .GroupBy(k => k.Key, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(k => k.File))}").ToList();
        Assert.Empty(keys);
    }

    [Fact]
    public void Every_resource_key_the_xaml_uses_is_defined()
    {
        var defined = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Repo.DesktopFiles("*.xaml"))
        {
            foreach (var key in XDocument.Load(file).Descendants().Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).OfType<string>())
            {
                defined.Add(key);
            }
        }

        var code = string.Join("\n", Repo.DesktopFiles("*.cs").Select(File.ReadAllText));
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Repo.DesktopFiles("*.xaml"))
        {
            foreach (Match match in ResourceReference().Matches(File.ReadAllText(file)))
            {
                if (!defined.Contains(match.Groups[1].Value))
                {
                    missing.Add($"{Path.GetFileName(file)}: {match.Groups[1].Value}");
                }
            }
        }

        foreach (Match match in CodeResourceReference().Matches(code))
        {
            if (!defined.Contains(match.Groups[1].Value))
            {
                missing.Add($"code: {match.Groups[1].Value}");
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void Switching_the_theme_at_run_time_changes_the_brushes_in_place() => Sta.Run(() =>
    {
        var host = new System.Windows.Controls.Border();
        ThemeManager.Apply(host.Resources, ThemeKind.Dark);
        host.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Surface.Canvas");
        var dark = ((SolidColorBrush)host.Background).Color;
        ThemeManager.Apply(host.Resources, ThemeKind.Light);
        var light = ((SolidColorBrush)host.Background).Color;
        ThemeManager.Apply(host.Resources, ThemeKind.Dark);
        Assert.NotEqual(dark, light);
        Assert.Equal(dark, ((SolidColorBrush)host.Background).Color);
        Assert.Equal(1, host.Resources.MergedDictionaries.Count(d => d.Source == ThemeManager.ThemeUri(ThemeKind.Dark)));
        Assert.Equal(0, host.Resources.MergedDictionaries.Count(d => d.Source == ThemeManager.ThemeUri(ThemeKind.Light)));
    });

    private static List<ContrastPair> BuildPairs()
    {
        var pairs = new List<ContrastPair>();
        foreach (var surface in new[] { "Surface.Canvas", "Surface.Panel", "Surface.Raised" })
        {
            pairs.Add(new("Text.Primary", surface, 4.5, "body text"));
            pairs.Add(new("Text.Secondary", surface, 4.5, "secondary text, labels, status bar"));
            pairs.Add(new("Border.Control", surface, 3.0, "button / field / combo boundary"));
            pairs.Add(new("Focus.Ring", surface, 3.0, "keyboard focus ring"));
            pairs.Add(new("Accent.Default", surface, 3.0, "active page indicator, progress"));
            pairs.Add(new("Team.A", surface, 4.5, "team A text and chips"));
            pairs.Add(new("Team.B", surface, 4.5, "team B text and chips"));
            foreach (var status in new[] { "Success", "Warning", "Error", "Info" })
            {
                pairs.Add(new($"Status.{status}", surface, 4.5, $"{status} text"));
            }
        }

        pairs.Add(new("Text.Primary", "Accent.Subtle", 4.5, "active page-bar item"));
        pairs.Add(new("Text.Secondary", "Accent.Subtle", 4.5, "active page-bar item shortcut"));
        pairs.Add(new("Accent.Default", "Accent.Subtle", 3.0, "active page indicator on its item"));
        pairs.Add(new("Text.Primary", "Control.Hover", 4.5, "hovered button / item"));
        pairs.Add(new("Text.Secondary", "Control.Hover", 4.5, "hovered page-bar item shortcut"));
        pairs.Add(new("Text.Primary", "Control.Pressed", 4.5, "pressed button"));
        pairs.Add(new("Text.OnAccent", "Accent.Default", 4.5, "primary button label"));
        pairs.Add(new("Text.OnAccent", "Accent.Hover", 4.5, "primary button label (hover)"));
        pairs.Add(new("Text.OnAccent", "Accent.Pressed", 4.5, "primary button label (pressed)"));
        pairs.Add(new("Text.Primary", "Status.Info.Surface", 4.5, "simulated-player note"));
        pairs.Add(new("Status.Info", "Status.Info.Surface", 3.0, "note boundary"));
        pairs.Add(new("Text.Primary", "Status.Warning.Surface", 4.5, "'not built yet' badge"));
        pairs.Add(new("Status.Warning", "Status.Warning.Surface", 3.0, "badge boundary"));
        pairs.Add(new("Text.OnVideo", "Surface.Video", 4.5, "message over the video area"));
        pairs.Add(new("Overlay.TeamA", "Surface.Video", 3.0, "team A overlay stroke and label on the video surround"));
        pairs.Add(new("Overlay.TeamB", "Surface.Video", 3.0, "team B overlay stroke and label on the video surround"));
        pairs.Add(new("Overlay.Unknown", "Surface.Video", 3.0, "unknown-team overlay stroke and label on the video surround"));
        pairs.Add(new("Overlay.Ball", "Surface.Video", 3.0, "detected/human ball overlay stroke and marker on the video surround"));
        pairs.Add(new("Overlay.BallInterpolated", "Surface.Video", 3.0, "interpolated ball overlay stroke and marker on the video surround"));
        pairs.Add(new("Accent.Default", "Border.Subtle", 3.0, "progress bar against its track"));
        foreach (var state in new[] { "Seen", "Filled", "Missing", "Edited", "Outside" })
        {
            pairs.Add(new($"SeenBar.{state}", "Surface.Raised", 3.0, $"seen bar: {state}"));
        }

        pairs.Add(new("SeenBar.Playhead", "Surface.Raised", 3.0, "seen bar: playhead marker above the segments"));
        foreach (var state in new[] { "Filled", "Missing", "Edited" })
        {
            pairs.Add(new("SeenBar.Pattern", $"SeenBar.{state}", 3.0, $"seen bar: lines or band on {state}"));
        }
        return pairs;
    }

    [GeneratedRegex("#[0-9A-Fa-f]{3,8}\\b")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\{(?:Dynamic|Static)Resource\s+([A-Za-z][\w.]*)\}")]
    private static partial Regex ResourceReference();

    [GeneratedRegex(@"SetResourceReference\([^,]+,\s*""([A-Za-z][\w.]*)""\)")]
    private static partial Regex CodeResourceReference();
}
