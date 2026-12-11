using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

public sealed partial class ProjectStore
{
    /// <summary>
    /// A project setting by key (T21b), or null when it was never set (the caller uses its default; nothing is written back). Settings are small text values that belong to the project, for example the speed zones of
    /// the track statistics. Call off the UI thread like every store call.
    /// </summary>
    /// <param name="key">The key (non-empty, for example <c>track_stats.speed_zones_kmh</c>).</param>
    /// <returns>The stored text, or null.</returns>
    public string? GetSetting(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return _db.Read((c, t) => Sql.Query(c, t, "select value from project_settings where key = $p0", key).Select(r => r.Str("value")).SingleOrDefault());
    }

    /// <summary>Sets a project setting (insert or replace). Not part of the undo history: a setting is a preference of the project, not data about the match.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The text to keep (may be empty; use <see cref="DeleteSetting"/> to go back to the default).</param>
    /// <param name="actor">Who changes it.</param>
    public void SetSetting(string key, string value, string actor)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        RequireActor(actor);
        var at = Sql.Time(Now);
        _db.Write((c, t) =>
        {
            Sql.Exec(c, t, "insert into project_settings (key, value, updated_at, updated_by) values ($p0, $p1, $p2, $p3) on conflict (key) do update set value = excluded.value, updated_at = excluded.updated_at, updated_by = excluded.updated_by",
                key, value, at, actor);
            return 0;
        });
    }

    /// <summary>Sets several project settings in ONE transaction: all are written or none is (a failure leaves the stored values as they were). Not part of the undo history.</summary>
    /// <param name="settings">The keys and texts to keep.</param>
    /// <param name="actor">Who changes them.</param>
    public void SetSettings(IEnumerable<(string Key, string Value)> settings, string actor)
    {
        ArgumentNullException.ThrowIfNull(settings);
        RequireActor(actor);
        var list = settings.ToList();
        foreach (var (key, value) in list)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            ArgumentNullException.ThrowIfNull(value);
        }

        var at = Sql.Time(Now);
        _db.Write((c, t) =>
        {
            foreach (var (key, value) in list)
            {
                Sql.Exec(c, t, "insert into project_settings (key, value, updated_at, updated_by) values ($p0, $p1, $p2, $p3) on conflict (key) do update set value = excluded.value, updated_at = excluded.updated_at, updated_by = excluded.updated_by",
                    key, value, at, actor);
            }

            return 0;
        });
    }

    /// <summary>Removes several project settings in ONE transaction (the defaults apply again). A key that is not there is ignored.</summary>
    /// <param name="keys">The keys.</param>
    /// <param name="actor">Who changes them.</param>
    public void DeleteSettings(IEnumerable<string> keys, string actor)
    {
        ArgumentNullException.ThrowIfNull(keys);
        RequireActor(actor);
        var list = keys.ToList();
        foreach (var key in list)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
        }

        _db.Write((c, t) =>
        {
            foreach (var key in list)
            {
                Sql.Exec(c, t, "delete from project_settings where key = $p0", key);
            }

            return 0;
        });
    }

    /// <summary>Removes a project setting, so the default applies again. Removing a setting that is not there does nothing.</summary>
    /// <param name="key">The key.</param>
    /// <param name="actor">Who changes it.</param>
    public void DeleteSetting(string key, string actor)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        RequireActor(actor);
        _db.Write((c, t) =>
        {
            Sql.Exec(c, t, "delete from project_settings where key = $p0", key);
            return 0;
        });
    }
}
