using System.Text.Json;
using Sptb.Desktop.Project;
using Sptb.Input;

namespace Sptb.Desktop.Input;

/// <summary>Loads and saves user-rebound keyboard shortcuts for <see cref="CommandRegistry"/>.</summary>
public interface IKeyBindingsStore
{
    /// <summary>Applies any saved overrides into <paramref name="registry"/>; missing or invalid files leave defaults intact.</summary>
    void LoadInto(CommandRegistry registry);

    /// <summary>Saves the current key overrides of <paramref name="registry"/>.</summary>
    void Save(CommandRegistry registry);
}

/// <summary>
/// Persists keyboard overrides atomically to <c>%LOCALAPPDATA%\SPTRACKBALL\keybindings.json</c> (same pattern as <see cref="RecentProjectsStore"/>).
/// Only commands whose bindings differ from defaults are written, so future app defaults remain intact.
/// </summary>
public sealed class KeyBindingsStore : IKeyBindingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;
    private readonly Lock _gate = new();

    /// <summary>Creates a store backed by <paramref name="filePath"/>.</summary>
    public KeyBindingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    /// <summary>Default per-user settings path: <c>%LOCALAPPDATA%\SPTRACKBALL\keybindings.json</c>.</summary>
    public static string DefaultPath => Path.Combine(RecentProjectsStore.AppDataFolder, "keybindings.json");

    /// <inheritdoc/>
    public void LoadInto(CommandRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        lock (_gate)
        {
            var overrides = ReadOverrides();
            if (overrides is not null)
            {
                registry.ApplyKeyOverrides(overrides);
            }
        }
    }

    /// <inheritdoc/>
    public void Save(CommandRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        lock (_gate)
        {
            var overrides = registry.ExportKeyOverrides();
            var directory = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(directory);
            var doc = new KeyBindingsDocument
            {
                Version = 1,
                Overrides = overrides.ToDictionary(
                    p => p.Key,
                    p => p.Value.Select(c => new SavedChord { Key = c.Key.ToString(), Modifiers = c.Modifiers.ToString() }).ToList(),
                    StringComparer.Ordinal),
            };
            var temp = Path.Combine(directory, Path.GetFileName(_filePath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, doc, JsonOptions);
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

    private Dictionary<string, IReadOnlyList<KeyChord>>? ReadOverrides()
    {
        try
        {
            if (!File.Exists(_filePath)) return null;
            var doc = JsonSerializer.Deserialize<KeyBindingsDocument>(File.ReadAllText(_filePath));
            if (doc?.Overrides is null) return null;
            var result = new Dictionary<string, IReadOnlyList<KeyChord>>(StringComparer.Ordinal);
            foreach (var (id, savedChords) in doc.Overrides)
            {
                if (string.IsNullOrWhiteSpace(id) || savedChords is null) continue;
                var chords = new List<KeyChord>(savedChords.Count);
                foreach (var sc in savedChords)
                {
                    if (Enum.TryParse<VirtualKey>(sc.Key, out var vk) && Enum.TryParse<KeyModifiers>(sc.Modifiers, out var mods))
                    {
                        chords.Add(new KeyChord(vk, mods));
                    }
                }

                result[id] = chords;
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private sealed class KeyBindingsDocument
    {
        public int Version { get; set; }
        public Dictionary<string, List<SavedChord>> Overrides { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class SavedChord
    {
        public string Key { get; set; } = string.Empty;
        public string Modifiers { get; set; } = string.Empty;
    }
}
