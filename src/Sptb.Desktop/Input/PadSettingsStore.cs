using System.Text.Json;
using Sptb.Desktop.Project;
using Sptb.Input;

namespace Sptb.Desktop.Input;

/// <summary>Everything <c>pad.json</c> holds: the stick and trigger thresholds (T09), the pad bindings the user changed (T34) and which controller tags which team (T34).</summary>
/// <param name="Settings">Dead zone, activation, trigger press and release.</param>
/// <param name="Bindings">Only the commands whose pad binding differs from the spec (command id to binding).</param>
/// <param name="SwapTeams">False: controller 1 tags the home team (Team A) and controller 2 the away team. True: the other way round.</param>
public sealed record PadConfig(PadSettings Settings, IReadOnlyDictionary<string, PadChord> Bindings, bool SwapTeams)
{
    /// <summary>The spec: default thresholds, spec bindings, controller 1 = home.</summary>
    public static PadConfig Default => new(PadSettings.Default, new Dictionary<string, PadChord>(), false);
}

/// <summary>Why <c>pad.json</c> was not used as it is.</summary>
public enum PadFileProblem
{
    /// <summary>The file was read (or there is none).</summary>
    None = 0,

    /// <summary>The file could not be read or is not JSON.</summary>
    Unreadable = 1,

    /// <summary>The file was written by a newer version of the program and is not understood.</summary>
    NewerVersion = 2,

    /// <summary>The file is JSON but a number or a binding in it is not valid (or two bindings clash).</summary>
    Invalid = 3,
}

/// <summary>What reading <c>pad.json</c> gave.</summary>
/// <param name="Config">What to use: the file's content, or the defaults when <paramref name="Problem"/> is not None.</param>
/// <param name="Problem">None, or why the defaults are used instead of the file.</param>
/// <param name="Migrated">True when the file was written by the first version (T09, no version number) and was read as it is.</param>
public sealed record PadConfigLoad(PadConfig Config, PadFileProblem Problem, bool Migrated);

/// <summary>Reads and writes the pad configuration (a seam for the Tag page and for tests).</summary>
public interface IPadConfigStore
{
    /// <summary>Reads the configuration; never throws.</summary>
    PadConfigLoad LoadConfig();

    /// <summary>Writes the configuration. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be written.</summary>
    void SaveConfig(PadConfig config);

    /// <summary>The file just read could not be used as it is (for example two bindings clash): copy it to <c>pad.json.bak</c> before it is first replaced.</summary>
    void KeepBackupOfCurrentFile();
}

/// <summary>
/// Loads and saves <c>%LOCALAPPDATA%\SPTRACKBALL\pad.json</c>: thresholds (T09), the pad bindings the user changed and the controller-to-team assignment (T34). The file has a version
/// number (<see cref="CurrentVersion"/>); the first version (T09) had none and is read as it is. A missing, unreadable, newer or invalid file gives the spec defaults (and says why through
/// <see cref="PadConfigLoad.Problem"/>), so a bad edit can never leave the pad unusable; the bad file is copied to <c>pad.json.bak</c> before it is first overwritten.
/// </summary>
public sealed class PadSettingsStore : IPadConfigStore
{
    /// <summary>The version this program writes.</summary>
    public const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;
    private readonly Lock _gate = new();
    private bool _backupBeforeSave;

    /// <summary>Creates a store backed by <paramref name="filePath"/>.</summary>
    public PadSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    /// <summary>Default per-user path: <c>%LOCALAPPDATA%\SPTRACKBALL\pad.json</c>.</summary>
    public static string DefaultPath => Path.Combine(RecentProjectsStore.AppDataFolder, "pad.json");

    /// <summary>Reads the thresholds only; the defaults when the file is missing, unreadable or its numbers do not make sense.</summary>
    public PadSettings Load() => LoadConfig().Config.Settings;

    /// <inheritdoc/>
    public PadConfigLoad LoadConfig()
    {
        lock (_gate)
        {
            _backupBeforeSave = false;
            try
            {
                if (!File.Exists(_filePath)) return new PadConfigLoad(PadConfig.Default, PadFileProblem.None, false);
                using var json = JsonDocument.Parse(File.ReadAllText(_filePath));
                var load = Read(json.RootElement);
                _backupBeforeSave = load.Problem != PadFileProblem.None;
                return load;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                _backupBeforeSave = true;
                return new PadConfigLoad(PadConfig.Default, PadFileProblem.Unreadable, false);
            }
        }
    }

    /// <inheritdoc/>
    public void KeepBackupOfCurrentFile()
    {
        lock (_gate) _backupBeforeSave = true;
    }

    /// <summary>Saves the thresholds atomically and keeps the bindings and the team assignment that are in the file. Invalid numbers are refused.</summary>
    /// <exception cref="ArgumentException">The numbers do not pass <see cref="PadSettings.Validate"/>.</exception>
    public void Save(PadSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Validate() is { } problem) throw new ArgumentException(problem, nameof(settings));
        var current = LoadConfig();
        SaveConfig(current.Config with { Settings = settings });
    }

    /// <inheritdoc/>
    public void SaveConfig(PadConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.Settings.Validate() is { } problem) throw new ArgumentException(problem, nameof(config));
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(directory);
            if (_backupBeforeSave && File.Exists(_filePath))
            {
                File.Copy(_filePath, _filePath + ".bak", overwrite: true); // the file we could not use is kept once, never silently lost
                _backupBeforeSave = false;
            }

            var temp = Path.Combine(directory, Path.GetFileName(_filePath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, new PadSettingsDocument
                    {
                        Version = CurrentVersion,
                        Deadzone = config.Settings.Deadzone,
                        Activation = config.Settings.Activation,
                        StickHysteresis = config.Settings.StickHysteresis,
                        TriggerPress = config.Settings.TriggerPress,
                        TriggerRelease = config.Settings.TriggerRelease,
                        SwapTeams = config.SwapTeams,
                        Bindings = config.Bindings.OrderBy(b => b.Key, StringComparer.Ordinal).ToDictionary(b => b.Key, b => b.Value.Label, StringComparer.Ordinal),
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

    private static PadConfigLoad Read(JsonElement root)
    {
        var defaults = new PadConfigLoad(PadConfig.Default, PadFileProblem.Invalid, false);
        if (root.ValueKind != JsonValueKind.Object) return defaults;

        var migrated = false;
        if (root.TryGetProperty("Version", out var versionElement))
        {
            if (versionElement.ValueKind != JsonValueKind.Number || !versionElement.TryGetInt32(out var version) || version < 1) return defaults;
            if (version > CurrentVersion) return new PadConfigLoad(PadConfig.Default, PadFileProblem.NewerVersion, false);
            migrated = version < CurrentVersion;
        }
        else
        {
            migrated = true; // the file of T09: thresholds only
        }

        var doc = JsonSerializer.Deserialize<PadSettingsDocument>(root.GetRawText());
        if (doc is null) return defaults;
        var settings = new PadSettings(doc.Deadzone, doc.Activation, doc.StickHysteresis, doc.TriggerPress, doc.TriggerRelease);
        if (settings.Validate() is not null) return defaults;

        var bindings = new Dictionary<string, PadChord>(StringComparer.Ordinal);
        foreach (var (id, label) in doc.Bindings ?? [])
        {
            if (!PadChord.TryParse(label, out var chord)) return defaults;
            bindings[id] = chord;
        }

        return new PadConfigLoad(new PadConfig(settings, bindings, doc.SwapTeams), PadFileProblem.None, migrated);
    }

    private sealed class PadSettingsDocument
    {
        public int Version { get; set; } = 1;
        public double Deadzone { get; set; } = PadSettings.Default.Deadzone;
        public double Activation { get; set; } = PadSettings.Default.Activation;
        public double StickHysteresis { get; set; } = PadSettings.Default.StickHysteresis;
        public double TriggerPress { get; set; } = PadSettings.Default.TriggerPress;
        public double TriggerRelease { get; set; } = PadSettings.Default.TriggerRelease;
        public bool SwapTeams { get; set; }
        public Dictionary<string, string>? Bindings { get; set; }
    }
}
