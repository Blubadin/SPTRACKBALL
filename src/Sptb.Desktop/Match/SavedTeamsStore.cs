using System.Text.Json;
using Sptb.Desktop.Project;
using Sptb.Domain;

namespace Sptb.Desktop.MatchSetup;

/// <summary>One player inside a saved team template in <c>teams.json</c>.</summary>
public sealed record SavedPlayerEntry
{
    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Optional shirt number.</summary>
    public int? ShirtNumber { get; init; }

    /// <summary>Optional position.</summary>
    public string? Position { get; init; }
}

/// <summary>One reusable team stored in <c>teams.json</c>.</summary>
public sealed record SavedTeamEntry
{
    /// <summary>Library entry id.</summary>
    public required Guid Id { get; init; }

    /// <summary>Team name.</summary>
    public required string Name { get; init; }

    /// <summary>Short name.</summary>
    public required string ShortName { get; init; }

    /// <summary>Primary kit colour; null = the user did not pick one (UNKNOWN, F-33). Files written by earlier builds always have one.</summary>
    public Rgb? KitPrimary { get; init; }

    /// <summary>Optional secondary kit colour.</summary>
    public Rgb? KitSecondary { get; init; }

    /// <summary>Optional goalkeeper kit colour.</summary>
    public Rgb? GoalkeeperKit { get; init; }

    /// <summary>Optional saved roster for reuse in future matches.</summary>
    public IReadOnlyList<SavedPlayerEntry> Players { get; init; } = [];
}

/// <summary>Persisted library of teams saved for reuse across matches.</summary>
public interface ISavedTeamsStore
{
    /// <summary>Loads all saved teams ordered by name. Returns empty when missing or unreadable.</summary>
    IReadOnlyList<SavedTeamEntry> Load();

    /// <summary>Inserts or replaces <paramref name="team"/> by its <see cref="SavedTeamEntry.Id"/>.</summary>
    void Save(SavedTeamEntry team);

    /// <summary>Removes the saved team with <paramref name="id"/>, if present.</summary>
    void Remove(Guid id);
}

/// <summary>
/// <see cref="ISavedTeamsStore"/> persisted in <c>%LOCALAPPDATA%\SPTRACKBALL\teams.json</c> (T07).
/// Every write uses temp file + flush(flushToDisk: true) + File.Move(overwrite: true) so a crash never leaves a half-written file.
/// </summary>
public sealed class SavedTeamsStore : ISavedTeamsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _file;
    private readonly Lock _gate = new();

    /// <summary>Creates the store over <paramref name="filePath"/>.</summary>
    public SavedTeamsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _file = filePath;
    }

    /// <summary>Gets the default file: <c>%LOCALAPPDATA%\SPTRACKBALL\teams.json</c>.</summary>
    public static string DefaultPath => Path.Combine(RecentProjectsStore.AppDataFolder, "teams.json");

    /// <inheritdoc/>
    public IReadOnlyList<SavedTeamEntry> Load()
    {
        lock (_gate)
        {
            return ReadAll();
        }
    }

    /// <inheritdoc/>
    public void Save(SavedTeamEntry team)
    {
        ArgumentNullException.ThrowIfNull(team);
        lock (_gate)
        {
            var list = ReadAll().Where(t => t.Id != team.Id).ToList();
            list.Add(team);
            list.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            Write(list);
        }
    }

    /// <inheritdoc/>
    public void Remove(Guid id)
    {
        lock (_gate)
        {
            var list = ReadAll();
            var kept = list.Where(t => t.Id != id).ToList();
            if (kept.Count != list.Count)
            {
                Write(kept);
            }
        }
    }

    private List<SavedTeamEntry> ReadAll()
    {
        try
        {
            if (!File.Exists(_file))
            {
                return [];
            }

            var doc = JsonSerializer.Deserialize<TeamsDocument>(File.ReadAllText(_file));
            if (doc?.Teams is null)
            {
                return [];
            }

            return
            [
                .. doc.Teams
                    .Where(t => t is not null && t.Id != Guid.Empty && !string.IsNullOrWhiteSpace(t.Name))
                    .Select(t => t!.ToDomain()),
            ];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void Write(List<SavedTeamEntry> teams)
    {
        var directory = Path.GetDirectoryName(_file)!;
        Directory.CreateDirectory(directory);
        var doc = new TeamsDocument
        {
            Version = 1,
            Teams = [.. teams.Select(TeamDto.FromDomain)],
        };

        var temp = Path.Combine(directory, Path.GetFileName(_file) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, doc, Json);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, _file, overwrite: true);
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

    private sealed class TeamsDocument
    {
        public int Version { get; set; }

        public List<TeamDto?> Teams { get; set; } = [];
    }

    private sealed class TeamDto
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string ShortName { get; set; } = string.Empty;

        public RgbDto? KitPrimary { get; set; }

        public RgbDto? KitSecondary { get; set; }

        public RgbDto? GoalkeeperKit { get; set; }

        public List<PlayerDto?> Players { get; set; } = [];

        public static TeamDto FromDomain(SavedTeamEntry entry) => new()
        {
            Id = entry.Id,
            Name = entry.Name,
            ShortName = entry.ShortName,
            KitPrimary = entry.KitPrimary is { } primary ? RgbDto.FromRgb(primary) : null,
            KitSecondary = entry.KitSecondary is { } sec ? RgbDto.FromRgb(sec) : null,
            GoalkeeperKit = entry.GoalkeeperKit is { } gk ? RgbDto.FromRgb(gk) : null,
            Players = [.. entry.Players.Select(p => new PlayerDto
            {
                DisplayName = p.DisplayName,
                ShirtNumber = p.ShirtNumber,
                Position = p.Position,
            })],
        };

        public SavedTeamEntry ToDomain() => new()
        {
            Id = Id,
            Name = Name,
            ShortName = ShortName,
            KitPrimary = KitPrimary?.ToRgb(),
            KitSecondary = KitSecondary?.ToRgb(),
            GoalkeeperKit = GoalkeeperKit?.ToRgb(),
            Players =
            [
                .. (Players ?? [])
                    .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.DisplayName))
                    .Select(p => new SavedPlayerEntry
                    {
                        DisplayName = p!.DisplayName,
                        ShirtNumber = p.ShirtNumber,
                        Position = p.Position,
                    }),
            ],
        };
    }

    private sealed class RgbDto
    {
        public byte R { get; set; }

        public byte G { get; set; }

        public byte B { get; set; }

        public static RgbDto FromRgb(Rgb rgb) => new() { R = rgb.R, G = rgb.G, B = rgb.B };

        public Rgb ToRgb() => new(R, G, B);
    }

    private sealed class PlayerDto
    {
        public string DisplayName { get; set; } = string.Empty;

        public int? ShirtNumber { get; set; }

        public string? Position { get; set; }
    }
}
