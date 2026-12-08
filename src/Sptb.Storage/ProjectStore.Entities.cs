using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Videos, teams, matches, periods, players, directions, templates, ball-in-play and calibrations (domain-v1 §4). Every save writes an audit row.</summary>
public sealed partial class ProjectStore
{
    // ------------------------------------------------------------------ videos

    /// <summary>
    /// Binds a FULLY verified video to the project (T06 item 5). Binding the same id again with the same frame-index facts is a no-op; different facts
    /// (size, frame count, PTS hash, time base) are refused with <see cref="StorageErrorCodes.VideoMismatch"/>.
    /// </summary>
    public Video BindVideo(VerifiedVideo video, string originalPath, string actor)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentException.ThrowIfNullOrWhiteSpace(originalPath);
        RequireActor(actor);
        return _db.Write((c, t) =>
        {
            var existing = ReadVideo(c, t, video.Id);
            if (existing is not null)
            {
                RequireSameIndex(existing, video);
                return existing;
            }

            var cols = new Cols
            {
                ["video_id"] = video.Id.Hex,
                ["original_path"] = originalPath,
                ["width"] = video.Width,
                ["height"] = video.Height,
                ["frame_count"] = video.IndexFrameCount,
                ["frame_rate_num"] = video.FrameRateNum,
                ["frame_rate_den"] = video.FrameRateDen,
                ["is_cfr"] = video.IsConstantFrameRate ? 1L : 0L,
                ["duration_ticks"] = video.DurationTicks,
                ["time_base_num"] = video.TimeBaseNum,
                ["time_base_den"] = video.TimeBaseDen,
                ["pts_sha256"] = video.PtsSha256,
                ["bound_at"] = Sql.Time(Now),
            };
            Upsert(c, t, "videos", ["video_id"], cols);
            Audit(c, t, actor, "BindVideo", Guid.NewGuid(), null, video.Id.Hex, null, Snapshot(c, t, "videos", "video_id", video.Id.Hex));
            return ReadVideo(c, t, video.Id)!;
        });
    }

    /// <summary>A bound video, or null.</summary>
    public Video? GetVideo(VideoId id) => _db.Read((c, t) => ReadVideo(c, t, id));

    private static Video? ReadVideo(SqliteConnection c, SqliteTransaction t, VideoId id) =>
        Sql.Query(c, t, "select * from videos where video_id = $p0", id.Hex).Select(r => new Video
        {
            Id = VideoId.Parse(r.Str("video_id")),
            OriginalPath = r.Str("original_path"),
            Width = (int)r.Long("width"),
            Height = (int)r.Long("height"),
            FrameCount = r.Long("frame_count"),
            FrameRateNum = (int)r.Long("frame_rate_num"),
            FrameRateDen = (int)r.Long("frame_rate_den"),
            IsConstantFrameRate = r.Bool("is_cfr"),
            DurationTicks = r.Long("duration_ticks"),
            TimeBaseNum = (int)r.Long("time_base_num"),
            TimeBaseDen = (int)r.Long("time_base_den"),
            PtsSha256 = r.Str("pts_sha256"),
        }).SingleOrDefault();

    private static void RequireSameIndex(Video stored, VerifiedVideo video)
    {
        if (stored.Width != video.Width || stored.Height != video.Height || stored.FrameCount != video.IndexFrameCount
            || !string.Equals(stored.PtsSha256, video.PtsSha256, StringComparison.Ordinal) || stored.TimeBaseNum != video.TimeBaseNum || stored.TimeBaseDen != video.TimeBaseDen)
        {
            throw new StorageException(StorageErrorCodes.VideoMismatch,
                "The verified video has the same id as a bound video but a different frame index (size, frame count, PTS hash or time base). Frames would not line up; nothing was changed.");
        }
    }

    // ------------------------------------------------------------------ teams

    /// <summary>Inserts or replaces a team.</summary>
    public void SaveTeam(Team team, string actor)
    {
        ArgumentNullException.ThrowIfNull(team);
        SaveRow("teams", "id", Sql.Id(team.Id), "SaveTeam", actor, new Cols
        {
            ["id"] = Sql.Id(team.Id),
            ["name"] = team.Name,
            ["short_name"] = team.ShortName,
            ["kit_primary"] = (long)team.KitPrimary.ToPacked(),
            ["kit_secondary"] = Sql.Value(team.KitSecondary, rgb => (long)rgb.ToPacked()),
            ["kit_secondary_unk"] = Sql.Unk(team.KitSecondary),
            ["gk_kit"] = Sql.Value(team.GoalkeeperKit, rgb => (long)rgb.ToPacked()),
            ["gk_kit_unk"] = Sql.Unk(team.GoalkeeperKit),
            ["is_saved_for_reuse"] = team.IsSavedForReuse ? 1L : 0L,
        });
    }

    /// <summary>All teams.</summary>
    public IReadOnlyList<Team> ListTeams() => _db.Read((c, t) => Sql.Query(c, t, "select * from teams order by name").Select(r => new Team
    {
        Id = r.Guid("id"),
        Name = r.Str("name"),
        ShortName = r.Str("short_name"),
        KitPrimary = Rgb.FromPacked((int)r.Long("kit_primary")),
        KitSecondary = r.Known("kit_secondary", col => Rgb.FromPacked((int)r.Long(col))),
        GoalkeeperKit = r.Known("gk_kit", col => Rgb.FromPacked((int)r.Long(col))),
        IsSavedForReuse = r.Bool("is_saved_for_reuse"),
    }).ToList());

    // ------------------------------------------------------------------ matches, periods, players, directions

    /// <summary>Inserts or replaces a match.</summary>
    public void SaveMatch(Match match, string actor)
    {
        ArgumentNullException.ThrowIfNull(match);
        SaveRow("matches", "id", Sql.Id(match.Id), "SaveMatch", actor, new Cols
        {
            ["id"] = Sql.Id(match.Id),
            ["title"] = match.Title,
            ["match_date"] = Sql.Value(match.Date),
            ["match_date_unk"] = Sql.Unk(match.Date),
            ["competition"] = Sql.Value(match.Competition),
            ["competition_unk"] = Sql.Unk(match.Competition),
            ["venue"] = Sql.Value(match.Venue),
            ["venue_unk"] = Sql.Unk(match.Venue),
            ["pitch_length"] = Sql.Value(match.PitchLength),
            ["pitch_length_unk"] = Sql.Unk(match.PitchLength),
            ["pitch_width"] = Sql.Value(match.PitchWidth),
            ["pitch_width_unk"] = Sql.Unk(match.PitchWidth),
            ["home_team_id"] = Sql.Id(match.HomeTeamId),
            ["away_team_id"] = Sql.Id(match.AwayTeamId),
        });
    }

    /// <summary>A match, or null.</summary>
    public Match? GetMatch(Guid id) => _db.Read((c, t) => Sql.Query(c, t, "select * from matches where id = $p0", Sql.Id(id)).Select(ToMatch).SingleOrDefault());

    /// <summary>All matches in the project, ordered by title then id.</summary>
    public IReadOnlyList<Match> ListMatches() => _db.Read((c, t) => Sql.Query(c, t, "select * from matches order by title, id").Select(ToMatch).ToList());

    private static Match ToMatch(Row r) => new()
    {
        Id = r.Guid("id"),
        Title = r.Str("title"),
        Date = r.Known("match_date", col => DateOnly.ParseExact(r.Str(col), "yyyy-MM-dd", CultureInfo.InvariantCulture)),
        Competition = r.Known("competition", r.Str),
        Venue = r.Known("venue", r.Str),
        PitchLength = r.Known("pitch_length", r.Dbl),
        PitchWidth = r.Known("pitch_width", r.Dbl),
        HomeTeamId = r.Guid("home_team_id"),
        AwayTeamId = r.Guid("away_team_id"),
    };

    /// <summary>Inserts or replaces a period.</summary>
    public void SavePeriod(Period period, string actor)
    {
        ArgumentNullException.ThrowIfNull(period);
        SaveRow("periods", null, null, "SavePeriod", actor, new Cols
        {
            ["match_id"] = Sql.Id(period.MatchId),
            ["idx"] = period.Index,
            ["video_id"] = period.VideoId.Hex,
            ["span_start"] = Sql.Value(period.Span.Start),
            ["span_start_unk"] = Sql.Unk(period.Span.Start),
            ["span_end"] = Sql.Value(period.Span.End),
            ["span_end_unk"] = Sql.Unk(period.Span.End),
        }, key: ["match_id", "idx"], entityId: Sql.Id(period.MatchId) + "/" + period.Index.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Periods of a match.</summary>
    public IReadOnlyList<Period> ListPeriods(Guid matchId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from periods where match_id = $p0 order by idx", Sql.Id(matchId)).Select(r => new Period
        {
            MatchId = r.Guid("match_id"),
            Index = (int)r.Long("idx"),
            VideoId = VideoId.Parse(r.Str("video_id")),
            Span = new KnownFrameSpan(r.Known("span_start", r.Long), r.Known("span_end", r.Long)),
        }).ToList());

    /// <summary>Inserts or replaces a player.</summary>
    public void SavePlayer(Player player, string actor)
    {
        ArgumentNullException.ThrowIfNull(player);
        SaveRow("players", "id", Sql.Id(player.Id), "SavePlayer", actor, new Cols
        {
            ["id"] = Sql.Id(player.Id),
            ["team_id"] = Sql.Id(player.TeamId),
            ["display_name"] = player.DisplayName,
            ["shirt_number"] = Sql.Value(player.ShirtNumber),
            ["shirt_number_unk"] = Sql.Unk(player.ShirtNumber),
            ["position"] = Sql.Value(player.Position),
            ["position_unk"] = Sql.Unk(player.Position),
        });
    }

    /// <summary>Players of a team.</summary>
    public IReadOnlyList<Player> ListPlayers(Guid teamId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from players where team_id = $p0 order by display_name", Sql.Id(teamId)).Select(r => new Player
        {
            Id = r.Guid("id"),
            TeamId = r.Guid("team_id"),
            DisplayName = r.Str("display_name"),
            ShirtNumber = r.Known("shirt_number", col => (int)r.Long(col)),
            Position = r.Known("position", r.Str),
        }).ToList());

    /// <summary>Inserts or replaces the direction of one team in one period.</summary>
    public void SaveAttackingDirection(AttackingDirection direction, string actor)
    {
        ArgumentNullException.ThrowIfNull(direction);
        SaveRow("attacking_directions", null, null, "SaveAttackingDirection", actor, new Cols
        {
            ["match_id"] = Sql.Id(direction.MatchId),
            ["period_index"] = direction.PeriodIndex,
            ["team_id"] = Sql.Id(direction.TeamId),
            ["direction"] = Sql.Value(direction.Direction),
            ["direction_unk"] = Sql.Unk(direction.Direction),
        }, key: ["match_id", "period_index", "team_id"], entityId: Sql.Id(direction.MatchId));
    }

    /// <summary>Directions of a match.</summary>
    public IReadOnlyList<AttackingDirection> ListAttackingDirections(Guid matchId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from attacking_directions where match_id = $p0 order by period_index, team_id", Sql.Id(matchId)).Select(r => new AttackingDirection
        {
            MatchId = r.Guid("match_id"),
            PeriodIndex = (int)r.Long("period_index"),
            TeamId = r.Guid("team_id"),
            Direction = r.Known("direction", r.Enum<PlayDirection>),
        }).ToList());

    // ------------------------------------------------------------------ templates

    /// <summary>
    /// Inserts or replaces a template and replaces its button list. A built-in template id (Basic, Standard, Research) is refused with
    /// <see cref="StorageErrorCodes.InvalidValue"/>: built-ins are put in by <see cref="EnsureBuiltInTemplates"/> and edited as a Custom copy by
    /// <see cref="SaveTemplateEdit"/>.
    /// </summary>
    public void SaveTemplate(CodeTemplate template, IReadOnlyList<CodeButton> buttons, string actor)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(buttons);
        RequireActor(actor);
        if (BuiltInTemplates.IsBuiltInId(template.Id))
            throw new StorageException(StorageErrorCodes.InvalidValue, "A built-in template cannot be overwritten; edit it with SaveTemplateEdit, which saves a Custom copy.");
        if (buttons.Any(b => b.TemplateId != template.Id))
            throw new StorageException(StorageErrorCodes.InvalidValue, "Every button must belong to the template being saved.");
        _db.Write((c, t) =>
        {
            SaveTemplateCore(c, t, template, buttons, actor, "SaveTemplate");
            return 0;
        });
    }

    /// <summary>Writes a template and its buttons (in list order, which is the panel order) and version snapshot, inside the caller's transaction.</summary>
    private void SaveTemplateCore(SqliteConnection c, SqliteTransaction t, CodeTemplate template, IReadOnlyList<CodeButton> buttons, string actor, string command)
    {
        var id = Sql.Id(template.Id);
        var before = Snapshot(c, t, "code_templates", "id", id);
        Upsert(c, t, "code_templates", ["id"], new Cols
        {
            ["id"] = id,
            ["name"] = template.Name,
            ["level"] = template.Level.ToString(),
            ["version"] = template.Version,
        });
        Upsert(c, t, "code_template_versions", ["template_id", "version"], new Cols
        {
            ["template_id"] = id,
            ["version"] = template.Version,
            ["name"] = template.Name,
            ["level"] = template.Level.ToString(),
        });
        Sql.Exec(c, t, "delete from code_buttons where template_id = $p0", id);
        Sql.Exec(c, t, "delete from code_button_versions where template_id = $p0 and template_version = $p1", id, template.Version);
        for (var i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            var cols = ButtonCols(id, b, i);
            Upsert(c, t, "code_buttons", ["template_id", "code"], cols);
            var versionCols = ButtonCols(id, b, i);
            versionCols["template_version"] = template.Version;
            Upsert(c, t, "code_button_versions", ["template_id", "template_version", "code"], versionCols);
        }

        Audit(c, t, actor, command, Guid.NewGuid(), null, id, before, Snapshot(c, t, "code_templates", "id", id));
    }

    private static Cols ButtonCols(string templateId, CodeButton b, int position) => new()
    {
        ["template_id"] = templateId,
        ["position"] = position,
        ["code"] = b.Code,
        ["label_th"] = b.LabelTh,
        ["label_en"] = b.LabelEn,
        ["kind"] = b.Kind.ToString(),
        ["lead_ms"] = b.LeadMs,
        ["lag_ms"] = b.LagMs,
        ["requires_location"] = b.RequiresLocation ? 1L : 0L,
        ["allows_end_location"] = b.AllowsEndLocation ? 1L : 0L,
        ["outcomes_json"] = Json(b.Outcomes),
        ["descriptors_json"] = Json(b.Descriptors),
        ["spadl_type"] = Sql.Value(b.SpadlType),
        ["spadl_type_unk"] = Sql.Unk(b.SpadlType),
        ["hotkey"] = b.Hotkey,
        ["pad_binding"] = b.PadBinding,
    };

    /// <summary>A template, or null.</summary>
    public CodeTemplate? GetTemplate(Guid id) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from code_templates where id = $p0", Sql.Id(id)).Select(r => new CodeTemplate
        {
            Id = r.Guid("id"),
            Name = r.Str("name"),
            Level = r.Enum<TemplateLevel>("level"),
            Version = (int)r.Long("version"),
        }).SingleOrDefault());

    /// <summary>Buttons of a template in panel order (<c>position</c>).</summary>
    public IReadOnlyList<CodeButton> ListButtons(Guid templateId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from code_buttons where template_id = $p0 order by position", Sql.Id(templateId)).Select(ToButton).ToList());

    private static CodeButton ToButton(Row r) => new()
    {
        TemplateId = r.Guid("template_id"),
        Code = r.Str("code"),
        LabelTh = r.Str("label_th"),
        LabelEn = r.Str("label_en"),
        Kind = r.Enum<ButtonKind>("kind"),
        LeadMs = (int)r.Long("lead_ms"),
        LagMs = (int)r.Long("lag_ms"),
        RequiresLocation = r.Bool("requires_location"),
        AllowsEndLocation = r.Bool("allows_end_location"),
        Outcomes = JsonSerializer.Deserialize<string[]>(r.Str("outcomes_json")) ?? [],
        Descriptors = JsonSerializer.Deserialize<string[]>(r.Str("descriptors_json")) ?? [],
        SpadlType = r.Known("spadl_type", r.Str),
        Hotkey = r.StrOrNull("hotkey"),
        PadBinding = r.StrOrNull("pad_binding"),
    };

    // ------------------------------------------------------------------ ball in play, calibrations

    /// <summary>Inserts or replaces a ball-in-play span.</summary>
    public void SaveBallInPlay(BallInPlay span, string actor)
    {
        ArgumentNullException.ThrowIfNull(span);
        SaveRow("ball_in_play", "id", Sql.Id(span.Id), "SaveBallInPlay", actor, new Cols
        {
            ["id"] = Sql.Id(span.Id),
            ["match_id"] = Sql.Id(span.MatchId),
            ["video_id"] = span.VideoId.Hex,
            ["span_start"] = span.Span.Start,
            ["span_end"] = span.Span.End,
            ["source"] = span.Source.ToString(),
            ["confidence"] = Sql.Value(span.Confidence),
            ["confidence_unk"] = Sql.Unk(span.Confidence),
        });
    }

    /// <summary>Ball-in-play spans of a match.</summary>
    public IReadOnlyList<BallInPlay> ListBallInPlay(Guid matchId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from ball_in_play where match_id = $p0 order by span_start", Sql.Id(matchId)).Select(r => new BallInPlay
        {
            Id = r.Guid("id"),
            MatchId = r.Guid("match_id"),
            VideoId = VideoId.Parse(r.Str("video_id")),
            Span = new FrameSpan(r.Long("span_start"), r.Long("span_end")),
            Source = r.Enum<Source>("source"),
            Confidence = r.Known("confidence", r.Dbl),
        }).ToList());

    /// <summary>Inserts or replaces a calibration (T16 decides <see cref="Calibration.IsValid"/>; Storage keeps it as given).</summary>
    public void SaveCalibration(Calibration calibration, string actor)
    {
        ArgumentNullException.ThrowIfNull(calibration);
        if (calibration.Homography.Count != 9) throw new StorageException(StorageErrorCodes.InvalidValue, "A homography has 9 values (3×3, row-major).");
        SaveRow("calibrations", "id", Sql.Id(calibration.Id), "SaveCalibration", actor, new Cols
        {
            ["id"] = Sql.Id(calibration.Id),
            ["video_id"] = calibration.VideoId.Hex,
            ["valid_start"] = calibration.ValidSpan.Start,
            ["valid_end"] = calibration.ValidSpan.End,
            ["g1_side"] = Sql.Value(calibration.G1Side),
            ["g1_side_unk"] = Sql.Unk(calibration.G1Side),
            ["pairs_json"] = Json(calibration.Pairs.Select(p => new[] { p.Image.X, p.Image.Y, p.Pitch.X, p.Pitch.Y }).ToArray()),
            ["homography_json"] = Json(calibration.Homography),
            ["reproj_px"] = Sql.Value(calibration.ReprojectionErrorPx),
            ["reproj_px_unk"] = Sql.Unk(calibration.ReprojectionErrorPx),
            ["check_m"] = Sql.Value(calibration.CheckErrorM),
            ["check_m_unk"] = Sql.Unk(calibration.CheckErrorM),
            ["is_valid"] = calibration.IsValid ? 1L : 0L,
            ["confirmed_by"] = Sql.Value(calibration.ConfirmedBy),
            ["confirmed_by_unk"] = Sql.Unk(calibration.ConfirmedBy),
        });
    }

    /// <summary>Calibrations of a video.</summary>
    public IReadOnlyList<Calibration> ListCalibrations(VideoId videoId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from calibrations where video_id = $p0 order by valid_start", videoId.Hex).Select(r => new Calibration
        {
            Id = r.Guid("id"),
            VideoId = VideoId.Parse(r.Str("video_id")),
            ValidSpan = new FrameSpan(r.Long("valid_start"), r.Long("valid_end")),
            G1Side = r.Known("g1_side", r.Enum<ImageSide>),
            Pairs = (JsonSerializer.Deserialize<double[][]>(r.Str("pairs_json")) ?? [])
                .Select(p => new CalibrationPair(new ImagePoint(p[0], p[1]), new PitchPoint(p[2], p[3]))).ToList(),
            Homography = JsonSerializer.Deserialize<double[]>(r.Str("homography_json")) ?? [],
            ReprojectionErrorPx = r.Known("reproj_px", r.Dbl),
            CheckErrorM = r.Known("check_m", r.Dbl),
            IsValid = r.Bool("is_valid"),
            ConfirmedBy = r.Known("confirmed_by", r.Str),
        }).ToList());

    // ------------------------------------------------------------------ shared save

    private void SaveRow(string table, string? keyColumn, string? keyValue, string command, string actor, Cols cols, string[]? key = null, string? entityId = null)
    {
        RequireActor(actor);
        key ??= [keyColumn!];
        entityId ??= keyValue!;
        _db.Write((c, t) =>
        {
            var before = keyColumn is null ? null : Snapshot(c, t, table, keyColumn, keyValue!);
            Upsert(c, t, table, key, cols);
            var after = keyColumn is null ? Json(cols) : Snapshot(c, t, table, keyColumn, keyValue!);
            Audit(c, t, actor, command, Guid.NewGuid(), null, entityId, before, after);
            return 0;
        });
    }
}
