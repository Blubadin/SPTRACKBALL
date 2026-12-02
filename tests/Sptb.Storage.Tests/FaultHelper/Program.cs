// Test-only child process for the T06 kill test (acceptance 2) and the two-process lock test (acceptance 5).
// Pattern from SportScout v2 tests/SportScout.Storage.FaultHelper/Program.cs (read-only reference, F-01).
//   FaultHelper events <project.sptb> <count>        writes events one at a time through ProjectStore; prints "ACK <eventId>" after each CreateEvent returned
//   FaultHelper gate   <project.sptb> <pre|post>     writes 3 events, then a 4th that stops at the pre-commit or post-commit gate ("GATE <eventId>") and waits
//   FaultHelper hold   <project.sptb>                opens the project, prints READY, holds it until a line arrives on stdin
// stdout: READY <pid> | ACK <id> | GATE <id> | DONE | FAILED <code>
using System.Globalization;
using Sptb.Domain;
using Sptb.Storage;

if (args.Length < 2) return Harness.Fail("usage");
try
{
    return args[0] switch
    {
        "events" when args.Length == 3 => Harness.Events(args[1], int.Parse(args[2], CultureInfo.InvariantCulture)),
        "gate" when args.Length == 3 => Harness.Gate(args[1], args[2]),
        "hold" => Harness.Hold(args[1]),
        _ => Harness.Fail("usage"),
    };
}
catch (StorageException error)
{
    return Harness.Fail(error.Code);
}

internal static class Harness
{
    public static readonly VideoId Video = VideoId.Parse("abababababababababababababababababababababababababababababababab");
    public static readonly Guid Home = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    public static readonly Guid Match = Guid.Parse("00000000-0000-0000-0000-00000000c0de");
    public static readonly Guid Template = Guid.Parse("00000000-0000-0000-0000-0000000000ff");

    public static void Say(string line)
    {
        Console.Out.WriteLine(line);
        Console.Out.Flush();
    }

    public static int Fail(string code)
    {
        Say("FAILED " + code);
        return 1;
    }

    public static int Events(string path, int count)
    {
        using var store = ProjectStore.Open(path);
        Say("READY " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < count; i++)
        {
            var e = NewEvent(i);
            store.CreateEvent(new CreateEventCommand(e.CommandId, Guid.NewGuid(), "helper", e));
            Say("ACK " + e.Id.ToString("D"));
        }

        Say("DONE");
        return 0;
    }

    public static int Gate(string path, string where)
    {
        using var store = ProjectStore.Open(path);
        Say("READY " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < 4; i++)
        {
            var e = NewEvent(i);
            if (i == 3)
            {
                void Wait()
                {
                    Say("GATE " + e.Id.ToString("D"));
                    Console.In.ReadLine();
                }

                if (where == "pre") store.Database.BeforeCommit = Wait;
                else store.Database.AfterCommit = Wait;
            }

            store.CreateEvent(new CreateEventCommand(e.CommandId, Guid.NewGuid(), "helper", e));
            Say("ACK " + e.Id.ToString("D"));
        }

        Say("DONE");
        return 0;
    }

    public static int Hold(string path)
    {
        using var store = ProjectStore.Open(path);
        Say("READY " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        Console.In.ReadLine();
        Say("DONE");
        return 0;
    }

    private static Event NewEvent(int i) => new()
    {
        Id = Guid.NewGuid(),
        CommandId = Guid.NewGuid(),
        MatchId = Match,
        VideoId = Video,
        TemplateId = Template,
        TemplateVersion = 1,
        Code = "SHOT",
        Span = FrameSpan.Instant(i % 1000),
        TeamId = Known.Of(Home),
        PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
        Location = Known.Unknown<PitchPoint>(UnknownReason.NotTagged),
        EndLocation = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
        Outcome = Known.Unknown<string>(UnknownReason.NotTagged),
        Descriptors = new Dictionary<string, string>(),
        TimeQuality = Known.Of(TimeQuality.VideoTagged),
        LocationSource = Known.Unknown<Source>(UnknownReason.NotTagged),
        LocationTrackId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
        LocationFrame = Known.Unknown<long>(UnknownReason.NotApplicable),
        LocationConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
        Source = Source.Human,
        Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
        CreatedBy = "helper",
        CreatedAt = DateTimeOffset.UtcNow,
    };
}
