using System.Globalization;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Resources;
using Sptb.Storage;

namespace Sptb.Desktop.Analyze;

/// <summary>Why a speed-zone edit was refused (the page shows a translated message for <see cref="Key"/>).</summary>
/// <param name="Key">The resource key of the message (<c>Strings.TrackZonesError*</c>).</param>
/// <param name="Zone">The 1-based number of the zone the message is about (0 when it is about all of them).</param>
public sealed record ZoneEditError(string Key, int Zone);

/// <summary>The settings of the track statistics that a person can change and that are kept in the project (T21b).</summary>
public sealed record TrackAnalyzeSettingsValues
{
    /// <summary>The default values (F-41 zones, 30 % coverage).</summary>
    public static TrackAnalyzeSettingsValues Default { get; } = new();

    /// <summary>The speed zones; five, the first starts at 0 and each starts higher than the one before.</summary>
    public IReadOnlyList<SpeedZone> Zones { get; init; } = TrackStatsOptions.DefaultSpeedZones;

    /// <summary>A person whose observed share of the window is below this is drawn faded on the mean-position map (0 to 1).</summary>
    public double CoverageMinFraction { get; init; } = TrackAnalyzeSettings.DefaultCoverageMinFraction;

    /// <summary>The settings keys whose stored value could not be read, so the default was used instead (empty when everything stored was readable). The tab says so and the export manifest records it.</summary>
    public IReadOnlyList<string> UnreadableKeys { get; init; } = [];

    /// <summary>True when the zones are not the default ones.</summary>
    public bool ZonesChanged => !TrackAnalyzeSettings.Format(Zones).Equals(TrackAnalyzeSettings.Format(TrackStatsOptions.DefaultSpeedZones), StringComparison.Ordinal);

    /// <summary>
    /// The options the statistics are calculated with: the library's defaults with these zones. The sprint threshold follows the last zone (F-41: "sprint" is the top zone), so a changed top zone changes the
    /// sprint count the same way it changes the distance in that zone. The screen and the export both use this, so they cannot differ.
    /// </summary>
    /// <returns>The options.</returns>
    public TrackStatsOptions ToOptions() => TrackStatsOptions.Default with { SpeedZones = Zones, SprintThresholdKmh = Zones[^1].LowerKmh };
}

/// <summary>Reads, checks and writes the track statistics settings in the project (the key/value table <c>project_settings</c>, schema 8). A project without a value has the defaults.</summary>
public static class TrackAnalyzeSettings
{
    /// <summary>Key of the speed zones: <c>name=lower;name=lower...</c> (km/h, invariant culture), the format of <c>track_stats_options.speed_zones_kmh</c>.</summary>
    public const string ZonesKey = "track_stats.speed_zones_kmh";

    /// <summary>Key of the coverage threshold: a fraction from 0 to 1 (invariant culture).</summary>
    public const string CoverageKey = "track_stats.coverage_min_fraction";

    /// <summary>The coverage threshold of a project that has none set (30 %).</summary>
    public const double DefaultCoverageMinFraction = 0.30;

    /// <summary>Who the project records as the author of a settings write.</summary>
    public const string Actor = "app:analyze";

    /// <summary>The number of speed zones (the export tables have one column for each).</summary>
    public static int ZoneCount => TrackStatsOptions.DefaultSpeedZones.Count;

    /// <summary>Reads the settings. A value that was never set is the default. A value that is stored but cannot be read (not five valid zones, not a fraction from 0 to 1) is also the default, but it is named in <see cref="TrackAnalyzeSettingsValues.UnreadableKeys"/>, never dropped silently.</summary>
    /// <param name="store">The open project (blocks while it reads: call off the UI thread).</param>
    /// <returns>The values.</returns>
    public static TrackAnalyzeSettingsValues Load(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var unreadable = new List<string>();
        var zonesText = store.GetSetting(ZonesKey);
        var zones = TryParseZones(zonesText);
        if (zones is null && !string.IsNullOrWhiteSpace(zonesText))
        {
            unreadable.Add(ZonesKey);
        }

        var coverageText = store.GetSetting(CoverageKey);
        var coverage = TryParseFraction(coverageText);
        if (coverage is null && !string.IsNullOrWhiteSpace(coverageText))
        {
            unreadable.Add(CoverageKey);
        }

        return new TrackAnalyzeSettingsValues { Zones = zones ?? TrackStatsOptions.DefaultSpeedZones, CoverageMinFraction = coverage ?? DefaultCoverageMinFraction, UnreadableKeys = unreadable };
    }

    /// <summary>Writes the speed zones and the coverage threshold in ONE transaction: both are stored or neither is. The values must be valid (<see cref="ValidateZones"/>, 0 to 1).</summary>
    /// <param name="store">The open project.</param>
    /// <param name="lowerKmh">The five lower bounds in km/h.</param>
    /// <param name="coverageFraction">The threshold, 0 to 1.</param>
    public static void Save(ProjectStore store, IReadOnlyList<double> lowerKmh, double coverageFraction)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(lowerKmh);
        if (ValidateZones([.. lowerKmh.Select(v => (double?)v)]) is { } error)
        {
            throw new ArgumentException("The speed zones are not valid: " + error.Key);
        }

        if (!double.IsFinite(coverageFraction) || coverageFraction < 0 || coverageFraction > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(coverageFraction), "The coverage threshold is from 0 to 1.");
        }

        store.SetSettings([(ZonesKey, Format(WithBounds(lowerKmh))), (CoverageKey, coverageFraction.ToString("R", CultureInfo.InvariantCulture))], Actor);
    }

    /// <summary>Forgets the zones and the coverage threshold in ONE transaction, so the defaults apply again.</summary>
    /// <param name="store">The open project.</param>
    public static void ResetAll(ProjectStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        store.DeleteSettings([ZonesKey, CoverageKey], Actor);
    }

    /// <summary>
    /// Reads a number a person typed. A comma alone is a decimal point (<c>12,5</c> is 12.5). A text with both a comma and a point (<c>1,234.5</c>), more than one comma, or more than one point is refused: it could be a
    /// thousands separator or a decimal point and the page does not guess. Spaces around the number are ignored.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The number, or null.</returns>
    public static double? ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        var commas = trimmed.Count(ch => ch == ',');
        var points = trimmed.Count(ch => ch == '.');
        if (commas + points > 1)
        {
            return null;
        }

        return double.TryParse(trimmed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;
    }

    /// <summary>Checks the lower bounds a person typed.</summary>
    /// <param name="lowerKmh">One entry per zone; null is an empty or unreadable box.</param>
    /// <returns>Null when the bounds are fine, otherwise why not.</returns>
    public static ZoneEditError? ValidateZones(IReadOnlyList<double?> lowerKmh)
    {
        ArgumentNullException.ThrowIfNull(lowerKmh);
        if (lowerKmh.Count != ZoneCount)
        {
            return new ZoneEditError(Strings.TrackZonesErrorCount, 0);
        }

        for (var i = 0; i < lowerKmh.Count; i++)
        {
            if (lowerKmh[i] is not { } value || !double.IsFinite(value))
            {
                return new ZoneEditError(Strings.TrackZonesErrorNumber, i + 1);
            }

            if (value < 0)
            {
                return new ZoneEditError(Strings.TrackZonesErrorNegative, i + 1);
            }
        }

        if (lowerKmh[0] != 0)
        {
            return new ZoneEditError(Strings.TrackZonesErrorFirst, 1);
        }

        for (var i = 1; i < lowerKmh.Count; i++)
        {
            if (lowerKmh[i] <= lowerKmh[i - 1])
            {
                return new ZoneEditError(Strings.TrackZonesErrorOrder, i + 1);
            }
        }

        return null;
    }

    /// <summary>The zones with these lower bounds and the default names.</summary>
    /// <param name="lowerKmh">The bounds (already valid).</param>
    /// <returns>The zones.</returns>
    public static IReadOnlyList<SpeedZone> WithBounds(IReadOnlyList<double> lowerKmh) =>
        [.. TrackStatsOptions.DefaultSpeedZones.Select((z, i) => new SpeedZone(z.Name, lowerKmh[i]))];

    /// <summary>The text form of zones: <c>name=lower;name=lower...</c>.</summary>
    /// <param name="zones">The zones.</param>
    /// <returns>The text.</returns>
    public static string Format(IReadOnlyList<SpeedZone> zones) => string.Join(';', zones.Select(z => z.Name + "=" + z.LowerKmh.ToString("R", CultureInfo.InvariantCulture)));

    /// <summary>Reads zones from their text form; null when the text is not exactly five valid zones with the default names.</summary>
    /// <param name="text">The text, or null.</param>
    /// <returns>The zones, or null.</returns>
    public static IReadOnlyList<SpeedZone>? TryParseZones(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Split(';');
        if (parts.Length != ZoneCount)
        {
            return null;
        }

        var bounds = new double?[ZoneCount];
        for (var i = 0; i < parts.Length; i++)
        {
            var pair = parts[i].Split('=');
            if (pair.Length != 2 || pair[0] != TrackStatsOptions.DefaultSpeedZones[i].Name
                || !double.TryParse(pair[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                return null;
            }

            bounds[i] = value;
        }

        return ValidateZones(bounds) is null ? WithBounds([.. bounds.Select(b => b!.Value)]) : null;
    }

    private static double? TryParseFraction(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value is >= 0 and <= 1 ? value : null;
}
