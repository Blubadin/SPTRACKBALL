using System.Text.Json;
using Sptb.Desktop.Project;
using Sptb.Input;

namespace Sptb.Desktop.Input;

/// <summary>
/// Loads and saves the pad thresholds (dead zone, activation, trigger press and release; T09) in <c>%LOCALAPPDATA%\SPTRACKBALL\pad.json</c>. A missing, unreadable or
/// invalid file gives the spec defaults, so a bad edit can never leave the pad unusable. There is no settings screen yet: the file is the way to adjust them.
/// </summary>
public sealed class PadSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;
    private readonly Lock _gate = new();

    /// <summary>Creates a store backed by <paramref name="filePath"/>.</summary>
    public PadSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    /// <summary>Default per-user path: <c>%LOCALAPPDATA%\SPTRACKBALL\pad.json</c>.</summary>
    public static string DefaultPath => Path.Combine(RecentProjectsStore.AppDataFolder, "pad.json");

    /// <summary>Reads the settings; the defaults when the file is missing, unreadable or its numbers do not make sense.</summary>
    public PadSettings Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_filePath)) return PadSettings.Default;
                var doc = JsonSerializer.Deserialize<PadSettingsDocument>(File.ReadAllText(_filePath));
                if (doc is null) return PadSettings.Default;
                var settings = new PadSettings(doc.Deadzone, doc.Activation, doc.StickHysteresis, doc.TriggerPress, doc.TriggerRelease);
                return settings.Validate() is null ? settings : PadSettings.Default;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return PadSettings.Default;
            }
        }
    }

    /// <summary>Saves the settings atomically. Invalid numbers are refused.</summary>
    /// <exception cref="ArgumentException">The numbers do not pass <see cref="PadSettings.Validate"/>.</exception>
    public void Save(PadSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Validate() is { } problem) throw new ArgumentException(problem, nameof(settings));
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(directory);
            var temp = Path.Combine(directory, Path.GetFileName(_filePath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, new PadSettingsDocument
                    {
                        Deadzone = settings.Deadzone,
                        Activation = settings.Activation,
                        StickHysteresis = settings.StickHysteresis,
                        TriggerPress = settings.TriggerPress,
                        TriggerRelease = settings.TriggerRelease,
                    }, JsonOptions);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temp, _filePath, overwrite: true);
            }
            catch
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }

                throw;
            }
        }
    }

    private sealed class PadSettingsDocument
    {
        public double Deadzone { get; set; } = PadSettings.Default.Deadzone;
        public double Activation { get; set; } = PadSettings.Default.Activation;
        public double StickHysteresis { get; set; } = PadSettings.Default.StickHysteresis;
        public double TriggerPress { get; set; } = PadSettings.Default.TriggerPress;
        public double TriggerRelease { get; set; } = PadSettings.Default.TriggerRelease;
    }
}
