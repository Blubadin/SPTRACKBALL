using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T33 (F-33, domain-v1.4): the main kit colour of a team may be UNKNOWN ("the user did not pick one"); migration 0004 makes the column nullable.</summary>
public sealed class KitPrimaryUnknownTests
{
    private static Team TeamWithPrimary(Guid id, string name, Known<Rgb> primary) => Kit.Team(id, name) with { KitPrimary = primary };

    [Fact]
    public void A_team_with_an_unknown_main_kit_colour_is_saved_and_read_back_as_unknown_after_reopening()
    {
        using var temp = new TempFolder();
        var path = temp.File("unk.sptb");
        var teamId = Guid.NewGuid();
        using (var store = ProjectStore.Create(path))
        {
            store.SaveTeam(TeamWithPrimary(teamId, "Not Picked", Known.Unknown<Rgb>(UnknownReason.NotTagged)), Kit.Actor);
            Assert.Equal(Known.Unknown<Rgb>(UnknownReason.NotTagged), store.GetTeam(teamId)!.KitPrimary);
        }

        using var reopened = ProjectStore.Open(path);
        var loaded = reopened.GetTeam(teamId)!;
        Assert.False(loaded.KitPrimary.IsKnown);
        Assert.Equal(UnknownReason.NotTagged, loaded.KitPrimary.Reason);
        Assert.Equal(Known.Of(new Rgb(0, 200, 0)), loaded.GoalkeeperKit);
        Assert.True(reopened.CheckIntegrity().IsOk);
    }

    [Fact]
    public void A_team_can_change_between_a_picked_and_an_unpicked_main_kit_colour()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("flip.sptb"));
        var teamId = Guid.NewGuid();
        store.SaveTeam(TeamWithPrimary(teamId, "Flip Team", Known.Of(new Rgb(1, 2, 3))), Kit.Actor);
        Assert.Equal(Known.Of(new Rgb(1, 2, 3)), store.GetTeam(teamId)!.KitPrimary);

        store.SaveTeam(TeamWithPrimary(teamId, "Flip Team", Known.Unknown<Rgb>(UnknownReason.NotTagged)), Kit.Actor);
        Assert.False(store.GetTeam(teamId)!.KitPrimary.IsKnown);

        store.SaveTeam(TeamWithPrimary(teamId, "Flip Team", Known.Of(new Rgb(9, 8, 7))), Kit.Actor);
        Assert.Equal(Known.Of(new Rgb(9, 8, 7)), store.GetTeam(teamId)!.KitPrimary);
    }

    [Fact]
    public void The_schema_refuses_a_team_row_that_is_both_known_and_unknown_or_neither()
    {
        using var temp = new TempFolder();
        var path = temp.File("check.sptb");
        using (ProjectStore.Create(path))
        {
        }

        using var raw = new SqliteConnection($"Data Source={path};Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = "insert into teams(id, name, short_name, kit_primary, kit_primary_unk, kit_secondary_unk, gk_kit_unk, is_saved_for_reuse) values ('a', 'n', 's', 5, 'NotTagged', 'NotTagged', 'NotTagged', 0)";
        Assert.Contains("CHECK constraint", Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).Message, StringComparison.Ordinal);
        command.CommandText = "insert into teams(id, name, short_name, kit_primary, kit_primary_unk, kit_secondary_unk, gk_kit_unk, is_saved_for_reuse) values ('b', 'n', 's', null, null, 'NotTagged', 'NotTagged', 0)";
        Assert.Contains("CHECK constraint", Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).Message, StringComparison.Ordinal);
    }

    /// <summary>Takes the v4 teams table back to the v3 shape (main kit colour NOT NULL, no kit_primary_unk) and sets user_version to 3, like a file written by the previous build.</summary>
    private static void DowngradeToV3(string path)
    {
        using var raw = new SqliteConnection($"Data Source={path};Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = """
            pragma foreign_keys = off;
            alter table calibrations drop column model_kind;
            alter table calibrations drop column model_params_json;
            drop table if exists video_pitch_masks;
            drop table if exists project_settings;
            drop table if exists pitch_projection;
            alter table tracks drop column is_deleted;
            alter table tracks drop column cv_team_label;
            create table teams_v3 (
                id                 text primary key,
                name               text not null,
                short_name         text not null,
                kit_primary        integer not null check (kit_primary between 0 and 16777215),
                kit_secondary      integer check (kit_secondary between 0 and 16777215),
                kit_secondary_unk  text,
                gk_kit             integer check (gk_kit between 0 and 16777215),
                gk_kit_unk         text,
                is_saved_for_reuse integer not null check (is_saved_for_reuse in (0, 1)),
                check ((kit_secondary is null) <> (kit_secondary_unk is null)),
                check ((gk_kit is null) <> (gk_kit_unk is null))
            ) strict;
            insert into teams_v3 select id, name, short_name, kit_primary, kit_secondary, kit_secondary_unk, gk_kit, gk_kit_unk, is_saved_for_reuse from teams;
            drop table teams;
            alter table teams_v3 rename to teams;
            pragma user_version = 3;
            """;
        command.ExecuteNonQuery();
        command.CommandText = "select count(*) from pragma_table_info('teams') where name = 'kit_primary_unk'";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    /// <summary>Rows in the other tables that point at a team: an attacking direction (with its period), a CV run with team a/b, and a track with a team.</summary>
    private static void SeedRowsThatPointAtTeams(string path, Guid playerId)
    {
        using var raw = new SqliteConnection($"Data Source={path};Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = """
            pragma foreign_keys = on;
            insert into periods (match_id, idx, video_id, span_start_unk, span_end_unk) values ($match, 1, $video, 'NotTagged', 'NotTagged');
            insert into attacking_directions (match_id, period_index, team_id, direction, direction_unk) values ($match, 1, $home, 'TowardG2', null);
            insert into cv_runs (id, video_id, manifest_json, contract_version, imported_at, imported_by, status, frames_start, frames_end, team_a, team_a_unk, team_b, team_b_unk)
                values ($run, $video, '[]', 'cv-io-v1', '2026-12-09T00:00:00Z', 'test', 'Completed', 0, 100, $home, null, $away, null);
            insert into tracks (id, video_id, is_pinned, needs_review, role, role_unk, team_id, team_id_unk, team_confidence, team_confidence_unk, kit_unk, player_id, player_id_unk, identity_source, source, confidence, confidence_unk)
                values ($track, $video, 0, 0, 'Player', null, $away, null, null, 'NotTagged', 'NotTagged', $player, null, 'Human', 'Human', null, 'NotTagged');
            """;
        command.Parameters.AddWithValue("$match", Kit.MatchId.ToString("D"));
        command.Parameters.AddWithValue("$video", Kit.VideoId.Hex);
        command.Parameters.AddWithValue("$home", Kit.Home.ToString("D"));
        command.Parameters.AddWithValue("$away", Kit.Away.ToString("D"));
        command.Parameters.AddWithValue("$run", Guid.NewGuid().ToString("D"));
        command.Parameters.AddWithValue("$track", Guid.NewGuid().ToString("D"));
        command.Parameters.AddWithValue("$player", playerId.ToString("D"));
        command.ExecuteNonQuery();
    }

    [Fact]
    public void A_project_from_the_previous_build_opens_keeps_every_main_kit_colour_and_every_row_that_points_at_a_team()
    {
        using var temp = new TempFolder();
        var path = temp.File("v3.sptb");
        var eventIds = new List<Guid>();
        var playerId = Guid.NewGuid();
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            for (var i = 0; i < 4; i++)
            {
                var e = Kit.Event(frame: i * 10);
                store.CreateEvent(Kit.Create(e));
                eventIds.Add(e.Id);
            }

            store.SavePlayer(new Player { Id = playerId, TeamId = Kit.Home, DisplayName = "Pat", ShirtNumber = Known.Of(7), Position = Known.Unknown<string>(UnknownReason.NotTagged) }, Kit.Actor);
        }

        SeedRowsThatPointAtTeams(path, playerId);
        DowngradeToV3(path);

        using (var migrated = ProjectStore.Open(path))
        {
            Assert.Equal(9, migrated.GetProjectInfo().SchemaVersion);
            Assert.Equal(path + ".bak-3", migrated.MigrationBackupPath);
            Assert.True(migrated.CheckIntegrity().IsOk);

            var home = migrated.GetTeam(Kit.Home)!;
            var away = migrated.GetTeam(Kit.Away)!;
            Assert.Equal(Known.Of(new Rgb(200, 10, 10)), home.KitPrimary);
            Assert.Equal(Known.Of(new Rgb(200, 10, 10)), away.KitPrimary);
            Assert.Equal("Home United", home.Name);
            Assert.Equal(Known.Of(new Rgb(0, 200, 0)), home.GoalkeeperKit);
            Assert.Equal(Known.Unknown<Rgb>(UnknownReason.NotTagged), home.KitSecondary);
            Assert.True(home.IsSavedForReuse);

            // The match and the events still point at the teams.
            Assert.Equal(Kit.Home, migrated.GetMatch(Kit.MatchId)!.HomeTeamId);
            Assert.Equal(eventIds.Order(), migrated.ListEvents(Kit.MatchId).Select(e => e.Id).Order());
            Assert.All(migrated.ListEvents(Kit.MatchId), e => Assert.Equal(Known.Of(Kit.Home), e.TeamId));

            // Players of the team are still there.
            Assert.Equal(playerId, migrated.ListPlayers(Kit.Home).Single().Id);

            // A new team can now be saved without a main colour.
            var fresh = Guid.NewGuid();
            migrated.SaveTeam(TeamWithPrimary(fresh, "New Team", Known.Unknown<Rgb>(UnknownReason.NotTagged)), Kit.Actor);
        }

        using (var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "pragma foreign_key_check";
            using var reader = command.ExecuteReader();
            Assert.False(reader.Read());
        }

        // The tables that point at teams (players, attacking_directions, tracks, cv_runs, matches, events) still point at the table named "teams" and keep their rows.
        using (var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            foreach (var (table, column) in new[] { ("players", "team_id"), ("attacking_directions", "team_id"), ("tracks", "team_id"), ("cv_runs", "team_a"), ("cv_runs", "team_b"), ("matches", "home_team_id"), ("events", "team_id") })
            {
                command.Parameters.Clear();
                command.CommandText = "select count(*) from pragma_foreign_key_list($table) where \"from\" = $column and \"table\" = 'teams'";
                command.Parameters.AddWithValue("$table", table);
                command.Parameters.AddWithValue("$column", column);
                Assert.Equal(1L, command.ExecuteScalar());
            }

            long Count(string sql)
            {
                command.Parameters.Clear();
#pragma warning disable CA2100 // fixed test queries, passed in as literals below
                command.CommandText = sql;
#pragma warning restore CA2100
                command.Parameters.AddWithValue("$home", Kit.Home.ToString("D"));
                command.Parameters.AddWithValue("$away", Kit.Away.ToString("D"));
                return (long)command.ExecuteScalar()!;
            }

            Assert.Equal(1L, Count("select count(*) from players where team_id = $home"));
            Assert.Equal(1L, Count("select count(*) from attacking_directions where team_id = $home and direction = 'TowardG2'"));
            Assert.Equal(1L, Count("select count(*) from tracks where team_id = $away"));
            Assert.Equal(1L, Count("select count(*) from cv_runs where team_a = $home and team_b = $away"));
        }

        using var reopened = ProjectStore.Open(path);
        Assert.Null(reopened.MigrationBackupPath);
        Assert.Equal(3, reopened.ListTeams().Count);
        Assert.Equal(1, reopened.ListTeams().Count(t => !t.KitPrimary.IsKnown));
        Assert.Equal(Known.Of(new Rgb(200, 10, 10)), reopened.GetTeam(Kit.Home)!.KitPrimary);

        // The backup is the v3 file: schema 3, the teams table still has no kit_primary_unk.
        using var backup = new SqliteConnection($"Data Source={path}.bak-3;Mode=ReadOnly;Pooling=False");
        backup.Open();
        using var bcmd = backup.CreateCommand();
        bcmd.CommandText = "pragma user_version";
        Assert.Equal(3L, bcmd.ExecuteScalar());
        bcmd.CommandText = "select count(*) from pragma_table_info('teams') where name = 'kit_primary_unk'";
        Assert.Equal(0L, bcmd.ExecuteScalar());
    }
}
