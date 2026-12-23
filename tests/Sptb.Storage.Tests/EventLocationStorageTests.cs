using Sptb.Domain;
using Xunit;
using Rig = Sptb.Storage.Tests.EventLocationRig;
using Skip = Sptb.Storage.EventLocationSkipReason;
using Status = Sptb.Storage.EventLocationItemStatus;

namespace Sptb.Storage.Tests;

/// <summary>T19a: <see cref="ProjectStore.ApplyEventLocations"/> and the relocation queue.</summary>
public sealed class EventLocationStorageTests
{
    private static Known<PitchPoint> At(double x, double y) => Known.Of(new PitchPoint(x, y));

    private static EventLocationItem Unknown(Event e, UnknownReason reason = UnknownReason.NotObserved, bool requested = false, Track? previous = null) =>
        new() { EventAsRead = e, UnknownReason = reason, RequestedByPerson = requested, LocationTrackAsRead = previous };

    /// <summary>Where <see cref="EventLocationRig"/> put track 1 on the pitch.</summary>
    private static readonly PitchPoint Track1Spot = new(10.5, 20);

    private static EventLocationItem Fill(Event e, Track track, long frame = 100, double? confidence = null, PitchPoint? location = null, EventLocationMethod method = EventLocationMethod.Ball, PitchPoint? position = null) =>
        new() { EventAsRead = e, Fill = new EventLocationFill(method, location ?? Rig.BallSpot, track, position ?? Track1Spot, frame, confidence ?? Rig.BallConfidence) };

    private static void NothingWritten(Rig rig, string dump, int audit)
    {
        Assert.Equal(dump, rig.Dump());
        Assert.Equal(audit, rig.AuditCount);
    }

    [Fact]
    public async Task Applying_writes_only_the_five_location_fields_and_one_audit_row_per_event()
    {
        using var rig = await Rig.CreateAsync();
        var pass = rig.Add();
        var nothing = rig.Add(frame: 600);
        var rest = rig.DumpWithoutLocation();
        var audit = rig.AuditCount;
        var command = rig.Command(pass, nothing);

        var result = rig.Store.ApplyEventLocations(command);

        Assert.Equal((EventLocationApplyOutcome.Applied, 2), (result.Outcome, result.Written));
        Assert.Null(result.Stale);
        Assert.Equal(rest, rig.DumpWithoutLocation());
        var filled = rig.Get(pass);
        Assert.Equal(At(10, 20), filled.Location);
        Assert.Equal(Known.Of(Source.Inferred), filled.LocationSource);
        Assert.Equal(Known.Of(rig.Track1), filled.LocationTrackId);
        Assert.Equal(Known.Of(100L), filled.LocationFrame);
        Assert.Equal(Known.Of(Rig.BallConfidence), filled.LocationConfidence);
        var unknown = rig.Get(nothing);
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NotObserved), unknown.Location);
        Assert.Equal(Known.Unknown<Source>(UnknownReason.NotObserved), unknown.LocationSource);
        Assert.Equal(Known.Unknown<Guid>(UnknownReason.NotApplicable), unknown.LocationTrackId);
        Assert.Equal(Known.Unknown<long>(UnknownReason.NotApplicable), unknown.LocationFrame);
        Assert.Equal(Known.Unknown<double>(UnknownReason.NotApplicable), unknown.LocationConfidence);

        var rows = rig.Store.ListAudit().Skip(audit).ToList();
        Assert.Equal(["FillEventLocationFromBall", "SetEventLocationUnknown"], rows.Select(r => r.Command).Order(StringComparer.Ordinal));
        Assert.All(rows, r => Assert.Equal((command.CommandId, (Guid?)command.UndoGroupId, Actor: Rig.Actor, true, true), (r.CommandId, r.UndoGroupId, r.Actor, r.Before is not null, r.After is not null)));
    }

    [Fact]
    public async Task One_undo_takes_the_whole_batch_back_and_redo_brings_it_again()
    {
        using var rig = await Rig.CreateAsync();
        var events = new[] { rig.Add(), rig.Add(frame: 120), rig.Add(frame: 600) };
        var before = rig.Dump();
        rig.Store.ApplyEventLocations(rig.Command(events));
        var after = rig.Dump();

        var undone = rig.Store.Undo(Guid.NewGuid(), Rig.Actor);

        Assert.Equal(3, undone.EventIds.Count);
        Assert.Equal(before, rig.Dump());
        rig.Store.Redo(Guid.NewGuid(), Rig.Actor);
        Assert.Equal(after, rig.Dump());
    }

    [Fact]
    public async Task A_resent_command_id_changes_nothing_and_a_foreign_one_is_refused()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var command = rig.Command(e);
        rig.Store.ApplyEventLocations(command);
        rig.Store.Undo(Guid.NewGuid(), Rig.Actor);
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var again = rig.Store.ApplyEventLocations(command);

        Assert.Equal((EventLocationApplyOutcome.Duplicate, 0), (again.Outcome, again.Written));
        NothingWritten(rig, dump, audit);
        var ex = Assert.Throws<StorageException>(() => rig.Store.ApplyEventLocations(command with { CommandId = rig.Get(e).CommandId }));
        Assert.Equal(StorageErrorCodes.InvalidValue, ex.Code);
        NothingWritten(rig, dump, audit);
    }

    [Fact]
    public async Task Old_data_writes_nothing()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var command = rig.Command(e);
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var otherPrint = rig.Store.ApplyEventLocations(command with { ExpectedPitchFingerprint = new string('d', 64) });
        Assert.Equal((EventLocationApplyOutcome.Stale, (EventLocationStale?)EventLocationStale.PitchFingerprint), (otherPrint.Outcome, otherPrint.Stale));
        var otherRevision = rig.Store.ApplyEventLocations(command with { ExpectedTrackDataRevision = command.ExpectedTrackDataRevision + 1 });
        Assert.Equal((EventLocationApplyOutcome.Stale, (EventLocationStale?)EventLocationStale.TrackDataRevision), (otherRevision.Outcome, otherRevision.Stale));
        Assert.Empty(otherRevision.Items);
        NothingWritten(rig, dump, audit);

        using var unclaimed = await Rig.CreateAsync(claimPitch: false);
        var f = unclaimed.Add();
        var (dump2, audit2) = (unclaimed.Dump(), unclaimed.AuditCount);
        var none = unclaimed.Store.ApplyEventLocations(unclaimed.Command(f));
        Assert.Equal((EventLocationApplyOutcome.Stale, (EventLocationStale?)EventLocationStale.NoPitchProjection), (none.Outcome, none.Stale));
        NothingWritten(unclaimed, dump2, audit2);
    }

    [Fact]
    public async Task What_a_person_did_between_planning_and_applying_is_kept_and_the_others_are_written()
    {
        using var rig = await Rig.CreateAsync();
        var tapped = rig.Add();
        var retimed = rig.Add(frame: 110);
        var player = rig.Add(frame: 120);
        var deleted = rig.Add(frame: 130);
        var untouched = rig.Add(frame: 140);
        var command = rig.Command(tapped, retimed, player, deleted, untouched);
        void Edit(Event e) => rig.Store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, e));
        Edit(rig.Get(tapped) with { Location = At(1, 2), LocationSource = Known.Of(Source.Human) });
        Edit(rig.Get(retimed) with { Span = FrameSpan.Instant(111) });
        Edit(rig.Get(player) with { PlayerId = Known.Of(Rig.H2) });
        rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, deleted.Id));
        var kept = new[] { rig.Get(tapped), rig.Get(retimed), rig.Get(player), rig.Get(deleted) };

        var result = rig.Store.ApplyEventLocations(command);

        Assert.Equal(1, result.Written);
        var by = result.Items.ToDictionary(i => i.EventId);
        Assert.Equal(Skip.HumanLocation, by[tapped.Id].Skip);
        Assert.Equal(Skip.EventChanged, by[retimed.Id].Skip);
        Assert.Equal(Skip.EventChanged, by[player.Id].Skip);
        Assert.Equal(Skip.EventDeleted, by[deleted.Id].Skip);
        Assert.Equal(Status.Written, by[untouched.Id].Status);
        foreach (var before in kept)
        {
            var now = rig.Get(before);
            Assert.Equal((before.Location, before.LocationSource, before.PlayerId, before.Span, before.IsDeleted), (now.Location, now.LocationSource, now.PlayerId, now.Span, now.IsDeleted));
        }
    }

    [Fact]
    public async Task The_events_as_read_are_only_compared_so_no_player_can_be_written_through_them()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var items = Rig.ToItems(rig.Plan([e])).Select(i => i with { EventAsRead = i.EventAsRead with { PlayerId = Known.Of(Rig.H2) } }).ToList();
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var result = rig.Store.ApplyEventLocations(rig.Command(items));

        Assert.Equal(Skip.EventChanged, Assert.Single(result.Items).Skip);
        NothingWritten(rig, dump, audit);
        Assert.False(rig.Get(e).PlayerId.IsKnown);
        Assert.DoesNotContain(typeof(ApplyEventLocationsCommand).GetProperties().Concat(typeof(EventLocationItem).GetProperties()).Concat(typeof(EventLocationFill).GetProperties()),
            p => p.Name.Contains("Player", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_person_tap_is_never_overwritten_even_by_a_command_that_read_it()
    {
        using var rig = await Rig.CreateAsync();
        var tapped = rig.Add(change: e => e with { Location = At(1, 2), LocationSource = Known.Of(Source.Human) });
        var saidNone = rig.Add(change: e => e with { LocationSource = Known.Of(Source.Human) });
        var unknownSource = rig.Add(change: e => e with { Location = At(3, 4) });
        var track = rig.Store.GetTrack(rig.Track1)!;
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var result = rig.Store.ApplyEventLocations(rig.Command([Fill(tapped, track), Unknown(saidNone), Fill(unknownSource, track)], recompute: true));

        Assert.Equal([Skip.HumanLocation, Skip.HumanLocation, Skip.LocationOfUnknownSource], result.Items.Select(i => i.Skip!.Value));
        NothingWritten(rig, dump, audit);
    }

    [Fact]
    public async Task A_button_that_needs_a_tap_is_filled_only_on_request_and_is_read_by_template_version()
    {
        using var rig = await Rig.CreateAsync();
        var shot = rig.Add(code: "SHOT");
        var passV2 = rig.Add(version: 2);
        var passV1 = rig.Add();
        var noButton = rig.Add(code: "NOPE");
        var track = rig.Store.GetTrack(rig.Track1)!;

        var result = rig.Store.ApplyEventLocations(rig.Command([Fill(shot, track), Fill(passV2, track), Fill(passV1, track), Fill(noButton, track)]));

        Assert.Equal([Skip.RequiresLocation, Skip.RequiresLocation, null, Skip.ButtonNotFound], result.Items.Select(i => i.Skip));
        var asked = rig.Store.ApplyEventLocations(rig.Command([Fill(shot, track) with { RequestedByPerson = true }, Fill(passV2, track) with { RequestedByPerson = true }]));
        Assert.Equal(2, asked.Written);
    }

    [Fact]
    public async Task Every_change_of_the_track_the_ball_or_the_point_is_found_without_the_revision()
    {
        using var rig = await Rig.CreateAsync();
        rig.Reopen(); // the revision is 0 again: it cannot tell anything about what happened before
        var e = rig.Add();
        var track = rig.Store.GetTrack(rig.Track1)!;
        var item = Assert.Single(Rig.ToItems(rig.Plan([e])));
        var point = rig.Store.ListTrackPointsInRange(Kit.VideoId, 100, 100).Single(p => p.TrackId == rig.Track1);

        Skip? Apply(EventLocationItem i)
        {
            var command = rig.Command([i]);
            Assert.Equal(0, command.ExpectedTrackDataRevision);
            var result = rig.Store.ApplyEventLocations(command);
            Assert.Equal(EventLocationApplyOutcome.Applied, result.Outcome);
            Assert.Equal(0, result.Written);
            return Assert.Single(result.Items).Skip;
        }

        Assert.Equal(Skip.NoTrackPoint, Apply(Fill(e, track, frame: 500)));
        Assert.Equal(Skip.TrackNotFound, Apply(Fill(e, track with { Id = Guid.NewGuid() })));
        Assert.Equal(Skip.ConfidenceChanged, Apply(Fill(e, track, confidence: 0.9)));
        Assert.Equal(Skip.BallChanged, Apply(Fill(e, track, location: new PitchPoint(10, 20.5))));
        rig.Store.UpdateBallPitchPositions(Kit.VideoId, [new BallPitchUpdate(100, rig.Store.ListBallPointsInRange(Kit.VideoId, 100, 100)[0].Image.Value, At(30, 30))]);
        Assert.Equal(Skip.BallChanged, Apply(item));
        Assert.Equal(Skip.TrackPointChanged, Apply(Fill(e, track, method: EventLocationMethod.Player, location: new PitchPoint(1, 1))));
        Assert.Equal(Skip.PlayerMismatch, Apply(Fill(e, track, method: EventLocationMethod.Player, location: point.Pitch.Value, confidence: point.Confidence.Value)));
        rig.Store.SetTrackIdentity(rig.Track1, Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Of(Rig.H2), Rig.Actor);
        Assert.Equal(Skip.TrackChanged, Apply(item));
        rig.Store.SetTrackIdentity(rig.Track1, Known.Of(TrackRole.Goalkeeper), Known.Of(Kit.Home), Known.Of(Rig.H1), Rig.Actor);
        Assert.Equal(Skip.TrackChanged, Apply(item));
        rig.Store.SetTrackIdentity(rig.Track1, Known.Of(TrackRole.Player), Known.Of(Kit.Home), Known.Unknown<Guid>(UnknownReason.NotTagged), Rig.Actor);
        Assert.Equal(Skip.TrackIdentityNotConfirmed, Apply(item));
        rig.Store.DeleteTrack(new DeleteTrackCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, rig.Track1));
        rig.Reopen();
        // a track edit drops the pitch claim; claim it again so that the item itself is judged
        Assert.True(rig.Store.CompletePitchProjection(Kit.VideoId, Rig.Fingerprint, 1, 0, Rig.Actor));
        Assert.Equal(Skip.TrackDeleted, Apply(item));
    }

    [Fact]
    public async Task Events_of_another_video_and_unknown_events_are_skipped()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var other = VideoId.Parse(new string('e', 64));
        rig.Store.BindVideo(Kit.Verified(id: other), @"C:\video\other.mp4", Rig.Actor);
        Assert.True(rig.Store.CompletePitchProjection(other, Rig.Fingerprint, 0, rig.Store.GetTrackDataRevision(other), Rig.Actor));
        var command = rig.Command([Unknown(e), Unknown(e with { Id = Guid.NewGuid() })]) with { VideoId = other, ExpectedTrackDataRevision = 0 };

        var result = rig.Store.ApplyEventLocations(command);

        Assert.Equal([Skip.OtherVideo, Skip.EventNotFound], result.Items.Select(i => i.Skip!.Value));
    }

    [Fact]
    public async Task A_bad_command_writes_nothing()
    {
        using var rig = await Rig.CreateAsync();
        var a = rig.Add();
        var b = rig.Add(frame: 120);
        var track = rig.Store.GetTrack(rig.Track1)!;
        var (dump, audit) = (rig.Dump(), rig.AuditCount);
        var good = Fill(a, track);

        foreach (var bad in new[]
                 {
                     Fill(a, track, frame: 120), // two items for one event
                     Fill(b, track, location: new PitchPoint(double.NaN, 1)),
                     Fill(b, track, confidence: 1.5),
                     Fill(b, track, confidence: double.PositiveInfinity),
                     Fill(b, track, frame: -1),
                     Fill(b, track, method: (EventLocationMethod)9),
                     Unknown(b, (UnknownReason)99),
                     Fill(b, track) with { UnknownReason = UnknownReason.Ambiguous },
                     new EventLocationItem { EventAsRead = b },
                     Fill(b, track, position: new PitchPoint(double.NaN, 1)),
                 })
        {
            var ex = Assert.Throws<StorageException>(() => rig.Store.ApplyEventLocations(rig.Command([good, bad])));
            Assert.Equal(StorageErrorCodes.InvalidValue, ex.Code);
            NothingWritten(rig, dump, audit);
        }
    }

    [Fact]
    public async Task A_failure_in_the_middle_rolls_the_whole_batch_back()
    {
        using var rig = await Rig.CreateAsync();
        var a = rig.Add();
        var b = rig.Add(frame: 120);
        var command = rig.Command(a, b);
        var last = command.Items[^1].EventAsRead.Id.ToString("D");
        rig.Execute($"create trigger boom before update on events when new.id = '{last}' begin select raise(abort, 'boom'); end");
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        Assert.ThrowsAny<Exception>(() => rig.Store.ApplyEventLocations(command));

        NothingWritten(rig, dump, audit);
    }

    [Fact]
    public async Task A_batch_that_changes_no_row_keeps_redo_and_audit_and_can_be_resent()
    {
        using var rig = await Rig.CreateAsync();
        var pass = rig.Add();
        var empty = rig.Add(frame: 600);
        rig.Store.ApplyEventLocations(rig.Command(pass, empty));
        rig.Add(frame: 130);
        rig.Store.Undo(Guid.NewGuid(), Rig.Actor); // something to redo
        var (dump, audit) = (rig.Dump(), rig.AuditCount);
        var command = rig.Command(Rig.ToItems(rig.Plan([pass, empty], recompute: true)), recompute: true);
        Assert.Equal(2, command.Items.Count);

        foreach (var result in new[] { rig.Store.ApplyEventLocations(command), rig.Store.ApplyEventLocations(command) })
        {
            Assert.Equal((EventLocationApplyOutcome.Applied, 0), (result.Outcome, result.Written));
            Assert.All(result.Items, i => Assert.Equal(Status.NoChange, i.Status));
        }

        NothingWritten(rig, dump, audit);
        rig.Store.Redo(Guid.NewGuid(), Rig.Actor);
    }

    [Fact]
    public async Task A_batch_that_changes_a_row_clears_the_redo_stack()
    {
        using var rig = await Rig.CreateAsync();
        var pass = rig.Add();
        rig.Add(frame: 130);
        rig.Store.Undo(Guid.NewGuid(), Rig.Actor);

        rig.Store.ApplyEventLocations(rig.Command(pass));

        var ex = Assert.Throws<StorageException>(() => rig.Store.Redo(Guid.NewGuid(), Rig.Actor));
        Assert.Equal(StorageErrorCodes.NothingToUndo, ex.Code);
    }

    [Fact]
    public async Task Recompute_replaces_or_clears_an_inferred_location_and_only_recompute()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        var filled = rig.Get(e);
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var track = rig.Store.GetTrack(rig.Track1)!;
        var without = rig.Store.ApplyEventLocations(rig.Command([Unknown(filled, UnknownReason.Ambiguous, previous: track)]));
        Assert.Equal(Skip.AlreadyInferred, Assert.Single(without.Items).Skip);
        NothingWritten(rig, dump, audit);

        var with = rig.Store.ApplyEventLocations(rig.Command([Unknown(filled, UnknownReason.Ambiguous, previous: track)], recompute: true));
        Assert.Equal(1, with.Written);
        var cleared = rig.Get(e);
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.Ambiguous), cleared.Location);
        Assert.Equal(Known.Unknown<Guid>(UnknownReason.NotApplicable), cleared.LocationTrackId);
    }

    [Fact]
    public async Task The_player_method_has_its_own_audit_name()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add(change: x => x with { PlayerId = Known.Of(Rig.H1) });
        var track = rig.Store.GetTrack(rig.Track1)!;
        var point = rig.Store.ListTrackPointsInRange(Kit.VideoId, 100, 100).Single(p => p.TrackId == rig.Track1);

        var result = rig.Store.ApplyEventLocations(rig.Command([Fill(e, track, method: EventLocationMethod.Player, location: point.Pitch.Value, confidence: point.Confidence.Value)]));

        Assert.Equal(1, result.Written);
        Assert.Equal("FillEventLocationFromPlayer", rig.Store.ListAudit()[^1].Command);
        Assert.Equal(At(10.5, 20), rig.Get(e).Location);
    }

    [Fact]
    public async Task Suggestions_change_nothing_in_the_database()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var (dump, audit) = (rig.Dump(), rig.AuditCount);
        var tracks = rig.Query("select * from tracks order by id");

        var plan = rig.Plan([e]);

        Assert.Equal(Rig.H1, Assert.Single(Assert.Single(plan.Events).Suggestions).PlayerId);
        NothingWritten(rig, dump, audit);
        Assert.Equal(tracks, rig.Query("select * from tracks order by id"));
    }

    [Fact]
    public async Task The_relocation_queue_lists_only_live_events_without_a_location_and_keeps_its_rows()
    {
        using var rig = await Rig.CreateAsync();
        var a = rig.Add();
        var b = rig.Add(frame: 120);
        foreach (var e in new[] { a, b }) rig.Execute($"insert into relocation_queue(event_id, reason, queued_at) values ('{e.Id:D}', 'test', '2026-12-01T00:00:0{(e.Id == a.Id ? 1 : 2)}')");
        Assert.Equal([a.Id, b.Id], rig.Store.ListRelocationQueue());

        rig.Store.ApplyEventLocations(rig.Command(a));
        Assert.Equal([b.Id], rig.Store.ListRelocationQueue());
        rig.Store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, b.Id));
        Assert.Empty(rig.Store.ListRelocationQueue());
        Assert.Equal(2, rig.Query("select event_id from relocation_queue").Count(c => c == '\n'));

        rig.Store.Undo(Guid.NewGuid(), Rig.Actor); // the delete
        rig.Store.Undo(Guid.NewGuid(), Rig.Actor); // the fill
        Assert.Equal([a.Id, b.Id], rig.Store.ListRelocationQueue());
    }

    [Theory]
    [InlineData("code")]
    [InlineData("template")]
    [InlineData("version")]
    [InlineData("span")]
    [InlineData("team")]
    [InlineData("player")]
    [InlineData("location")]
    [InlineData("source")]
    [InlineData("track")]
    [InlineData("frame")]
    [InlineData("confidence")]
    public async Task Any_one_difference_from_the_event_as_read_skips_the_item(string field)
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var item = Fill(e, rig.Store.GetTrack(rig.Track1)!);
        var read = field switch
        {
            "code" => e with { Code = "SHOT" },
            "template" => e with { TemplateId = Guid.NewGuid() },
            "version" => e with { TemplateVersion = 2 },
            "span" => e with { Span = FrameSpan.Instant(101) },
            "team" => e with { TeamId = Known.Of(Kit.Away) },
            "player" => e with { PlayerId = Known.Of(Rig.H1) },
            "location" => e with { Location = At(1, 1) },
            "source" => e with { LocationSource = Known.Of(Source.Inferred) },
            "track" => e with { LocationTrackId = Known.Of(rig.Track1) },
            "frame" => e with { LocationFrame = Known.Of(100L) },
            _ => e with { LocationConfidence = Known.Of(0.5) },
        };
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var result = rig.Store.ApplyEventLocations(rig.Command([item with { EventAsRead = read }]));

        Assert.Equal(Skip.EventChanged, Assert.Single(result.Items).Skip);
        NothingWritten(rig, dump, audit);
    }

    [Fact]
    public async Task A_team_set_or_a_location_filled_meanwhile_skips_the_item()
    {
        using var rig = await Rig.CreateAsync();
        var team = rig.Add();
        var filled = rig.Add(frame: 120);
        var first = rig.Command(filled);
        var second = rig.Command(team, filled);
        rig.Store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, team with { TeamId = Known.Of(Kit.Away) }));
        rig.Store.ApplyEventLocations(first);
        var dump = rig.Dump();

        var result = rig.Store.ApplyEventLocations(second);

        Assert.Equal([Skip.EventChanged, Skip.EventChanged], result.Items.Select(i => i.Skip!.Value));
        Assert.Equal(dump, rig.Dump());
    }

    /// <summary>Changes one thing about the stored rows behind the plan's back and applies a plan made before.</summary>
    [Theory]
    [InlineData("tracks", "video_id = 'eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee'", Skip.TrackOtherVideo)]
    [InlineData("tracks", "identity_source = 'Cv'", Skip.TrackIdentityNotConfirmed)]
    [InlineData("tracks", "team_id = '00000000-0000-0000-0000-0000000000b2'", Skip.TrackChanged)]
    [InlineData("tracks", "role = 'Goalkeeper'", Skip.TrackChanged)]
    [InlineData("ball_points", "state = 'NotVisible'", Skip.BallChanged)]
    public async Task A_changed_row_is_found(string table, string change, Skip expected)
    {
        using var rig = await Rig.CreateAsync();
        rig.Store.BindVideo(Kit.Verified(id: VideoId.Parse(new string('e', 64))), @"C:\video\other.mp4", Rig.Actor);
        var e = rig.Add();
        var command = rig.Command(e);
        rig.Execute($"update {table} set {change} where " + (table == "tracks" ? $"id = '{rig.Track1:D}'" : "frame = 100"));
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var result = rig.Store.ApplyEventLocations(command);

        Assert.Equal(expected, Assert.Single(result.Items).Skip);
        NothingWritten(rig, dump, audit);
    }

    [Fact]
    public async Task An_undone_track_edit_can_still_be_redone_after_a_fill()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        rig.Store.EditTrackIdentity(new EditTrackIdentityCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, rig.Track2, Known.Of(TrackRole.Referee),
            Known.Unknown<Guid>(UnknownReason.NotTagged), Known.Unknown<Guid>(UnknownReason.NotTagged)));
        rig.Store.UndoTrackEdit(Guid.NewGuid(), Rig.Actor);

        Assert.Equal(1, rig.Store.ApplyEventLocations(rig.Command(e)).Written);

        Assert.True(rig.Store.CanRedoTrackEdit());
        rig.Store.RedoTrackEdit(Guid.NewGuid(), Rig.Actor);
        Assert.Equal(Known.Of(TrackRole.Referee), rig.Store.GetTrack(rig.Track2)!.Role);
    }

    private static void MoveTrack1(Rig rig, long frame, double x)
    {
        var point = rig.Store.ListTrackPointsInRange(Kit.VideoId, frame, frame).Single(p => p.TrackId == rig.Track1);
        Assert.Equal(1, rig.Store.UpdatePitchPositions(Kit.VideoId, [new PitchUpdate(point.TrackId, frame, point.Foot, At(x, 20), Known.Of(true))]).Written);
    }

    [Fact]
    public async Task A_track_point_that_moved_since_planning_is_not_used_even_with_the_same_revision_and_claim()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        var command = rig.Command(e);
        MoveTrack1(rig, 100, 100); // 90 m from the ball
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var result = rig.Store.ApplyEventLocations(command);

        Assert.Equal(Skip.TrackPointChanged, Assert.Single(result.Items).Skip);
        NothingWritten(rig, dump, audit);
    }

    [Fact]
    public async Task A_point_redrawn_by_a_person_is_found_after_reopening_with_the_same_claim()
    {
        using var rig = await Rig.CreateAsync();
        rig.Reopen();
        var e = rig.Add();
        var command = rig.Command(e);
        var point = rig.Store.ListTrackPointsInRange(Kit.VideoId, 100, 100).Single(p => p.TrackId == rig.Track1);
        rig.Store.SetTrackPoint(rig.Track1, 100, point.BBox, new ImagePoint(point.Foot.X + 500, point.Foot.Y), Rig.Actor);
        MoveTrack1(rig, 100, 100);
        Assert.True(rig.Store.CompletePitchProjection(Kit.VideoId, Rig.Fingerprint, 400, rig.Store.GetTrackDataRevision(Kit.VideoId), Rig.Actor));
        rig.Reopen();
        Assert.Equal(0, command.ExpectedTrackDataRevision);
        Assert.Equal(0, rig.Store.GetTrackDataRevision(Kit.VideoId));

        var result = rig.Store.ApplyEventLocations(command);

        Assert.Equal(Skip.TrackPointChanged, Assert.Single(result.Items).Skip);
        Assert.False(rig.Get(e).Location.IsKnown);
    }

    [Fact]
    public async Task An_unknown_planned_while_the_identity_was_unset_does_not_clear_after_the_identity_is_back()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        rig.Store.EditTrackIdentity(new EditTrackIdentityCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, rig.Track1, Known.Of(TrackRole.Player), Known.Of(Kit.Home),
            Known.Unknown<Guid>(UnknownReason.NotTagged)));
        var plan = rig.Plan([e], recompute: true);
        Assert.Equal(UnknownReason.NotTagged, Assert.Single(plan.Events).Reason);
        var command = rig.Command(Rig.ToItems(plan), recompute: true);
        rig.Store.UndoTrackEdit(Guid.NewGuid(), Rig.Actor);
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var result = rig.Store.ApplyEventLocations(command with { ExpectedTrackDataRevision = rig.Store.GetTrackDataRevision(Kit.VideoId) });

        Assert.Equal(Skip.TrackChanged, Assert.Single(result.Items).Skip);
        NothingWritten(rig, dump, audit);
    }

    [Theory]
    [InlineData("absent")] // the planner saw no such track, but it is there
    [InlineData("deleted")] // the planner saw it, now it is deleted
    [InlineData("team")]
    [InlineData("role")]
    [InlineData("source")]
    public async Task An_inferred_location_is_not_cleared_when_its_track_is_not_as_read(string what)
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        var track = rig.Store.GetTrack(rig.Track1)!;
        var change = what switch
        {
            "deleted" => "is_deleted = 1",
            "team" => $"team_id = '{Kit.Away:D}'",
            "role" => "role = 'Goalkeeper'",
            "source" => "identity_source = 'Cv'",
            _ => null,
        };
        if (change is not null) rig.Execute($"update tracks set {change} where id = '{rig.Track1:D}'");
        var (dump, audit) = (rig.Dump(), rig.AuditCount);

        var result = rig.Store.ApplyEventLocations(rig.Command([Unknown(rig.Get(e), previous: what == "absent" ? null : track)], recompute: true));

        Assert.Equal(Skip.TrackChanged, Assert.Single(result.Items).Skip);
        NothingWritten(rig, dump, audit);
    }

    [Fact]
    public async Task An_inferred_location_of_a_track_that_was_already_gone_when_planning_can_be_cleared()
    {
        using var rig = await Rig.CreateAsync();
        var e = rig.Add();
        rig.Store.ApplyEventLocations(rig.Command(e));
        rig.Execute($"update tracks set is_deleted = 1 where id = '{rig.Track1:D}'");

        var plan = rig.Plan([e], recompute: true);
        Assert.Null(Assert.Single(plan.Events).PreviousTrack);

        Assert.Equal(1, rig.Store.ApplyEventLocations(rig.Command(Rig.ToItems(plan), recompute: true)).Written);
    }

    [Fact]
    public async Task Import_positions_identity_plan_apply_reopen_delete_track_and_undo()
    {
        using var rig = await Rig.CreateAsync(); // import, positions of tracks and ball, pitch claim, SetTrackIdentity
        var e = rig.Add();
        var result = rig.Store.ApplyEventLocations(rig.Command(Rig.ToItems(rig.Plan([e]))));
        Assert.Equal(1, result.Written);
        var filled = rig.Get(e);

        rig.Reopen();
        var reopened = rig.Get(e);
        Assert.Equal(
            (filled.Location, filled.LocationSource, filled.LocationTrackId, filled.LocationFrame, filled.LocationConfidence),
            (reopened.Location, reopened.LocationSource, reopened.LocationTrackId, reopened.LocationFrame, reopened.LocationConfidence));
        var dump = rig.Dump();

        rig.Store.DeleteTrack(new DeleteTrackCommand(Guid.NewGuid(), Guid.NewGuid(), Rig.Actor, rig.Track1));
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.MissingData), rig.Get(e).Location);
        Assert.Equal([e.Id], rig.Store.ListRelocationQueue());

        rig.Store.UndoTrackEdit(Guid.NewGuid(), Rig.Actor);
        Assert.Equal(dump, rig.Dump());
        Assert.Empty(rig.Store.ListRelocationQueue());
        rig.Store.Undo(Guid.NewGuid(), Rig.Actor); // the fill can still be undone
        Assert.False(rig.Get(e).Location.IsKnown);
    }
}
