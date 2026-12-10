using Sptb.Analytics.Tagging;
using Sptb.Domain;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Tagging;

/// <summary>
/// A tagged match whose every count is known by hand (see the expected numbers in TagStatsSyntheticMatchTests). Event n of half 1 is at second n of the half
/// (frame 100 + 25 n on V1); half 2 events are at frame 50 + 25 t on V2. Home attacks G2 in half 1 and G1 in half 2; away the opposite.
/// </summary>
internal static class SyntheticMatch
{
    public static long F1(int seconds) => 100 + 25L * seconds;

    public static long F2(int seconds) => 50 + 25L * seconds;

    public static List<Event> Events()
    {
        var none = U<Guid>();
        var noOutcome = U<string>();
        Known<Guid> h = K(Home), a = K(Away);
        Known<Guid> h1 = K(H1), h2 = K(H2), a1 = K(A1), a2 = K(A2);
        Known<string> O(string s) => K(s);

        var e = new List<Event>
        {
            // ---- half 1, home (events 1..23, 55, 56) ----
            Ev(1, V1, F1(1), "shot", h, h1, O("goal"), P(90, 30)),
            Ev(2, V1, F1(2), "shot", h, h1, O("on_target"), P(80, 20)),
            Ev(3, V1, F1(3), "shot", h, h2, O("saved"), P(70, 40)),
            Ev(4, V1, F1(4), "shot", h, h2, O("off_target"), P(60, 34)),
            Ev(5, V1, F1(5), "shot", h, none, O("blocked"), P(85, 10)),
            Ev(6, V1, F1(6), "shot", h, h1, noOutcome, P(95, 34)),
            Ev(7, V1, F1(7), "shot_penalty", h, h1, O("goal"), P(94, 34)),
            Ev(8, V1, F1(8), "pass", h, h1, O("success"), P(50, 34), P(60, 30)),
            Ev(9, V1, F1(9), "pass", h, h1, O("success"), P(60, 30), P(70, 30)),
            Ev(10, V1, F1(10), "pass", h, h2, O("fail"), P(40, 10), P(55, 10)),
            Ev(11, V1, F1(11), "pass", h, h2, noOutcome, P(30, 10), P(40, 20)),
            Ev(12, V1, F1(12), "cross", h, h1, O("success"), P(95, 5), P(100, 34)),
            Ev(13, V1, F1(13), "corner_crossed", h, h1, O("success"), P(105, 0), P(100, 34)),
            Ev(14, V1, F1(14), "throw_in", h, h2, noOutcome, P(30, 0)),
            Ev(15, V1, F1(15), "goalkick", h, none, noOutcome, P(5.5, 34)),
            Ev(16, V1, F1(16), "tackle", h, h1, O("success")),
            Ev(17, V1, F1(17), "interception", h, h2, noOutcome),
            Ev(18, V1, F1(18), "foul", h, h1, O("yellow_card"), P(40, 40)),
            Ev(19, V1, F1(19), "foul", h, h2, O("no_card"), P(45, 40)),
            Ev(20, V1, F1(20), "keeper_save", h, none, noOutcome),
            Ev(21, V1, F1(21), "take_on", h, h1, O("success")),
            Ev(22, V1, F1(22), "CORNER", h, h2, noOutcome, P(105, 68)),
            Ev(23, V1, F1(23), "ATTACK", h, none, noOutcome, endFrame: F1(30)),
            Ev(55, V1, F1(55), "WEIRD", h, h1, noOutcome),
            Ev(56, V1, F1(56), "GHOST", h, h1, noOutcome),

            // ---- half 1, away (events 24..36 and 59) ----
            Ev(24, V1, F1(24), "shot", a, a1, O("goal"), P(10, 34)),
            Ev(25, V1, F1(25), "shot", a, a1, O("saved"), P(20, 50)),
            Ev(26, V1, F1(26), "shot_freekick", a, a2, O("off_target"), P(25, 34)),
            Ev(27, V1, F1(27), "pass", a, a1, O("success"), P(60, 30), P(50, 30)),
            Ev(28, V1, F1(28), "pass", a, a1, O("fail"), P(50, 30), P(30, 30)),
            Ev(29, V1, F1(29), "pass", a, a2, O("success"), P(70, 20), P(60, 20)),
            Ev(30, V1, F1(30), "freekick_short", a, a1, O("success"), P(60, 40), P(55, 40)),
            Ev(31, V1, F1(31), "foul", a, a2, O("yellow_card"), P(50, 50)),
            Ev(32, V1, F1(32), "foul", a, a2, O("red_card"), P(50, 52)),
            Ev(33, V1, F1(33), "clearance", a, a1, noOutcome),
            Ev(34, V1, F1(34), "bad_touch", a, a2, noOutcome),
            Ev(35, V1, F1(35), "keeper_claim", a, none, noOutcome),
            Ev(36, V1, F1(36), "dribble", a, a2, noOutcome),
            Ev(59, V1, F1(37), "FREE_KICK", a, a1, noOutcome, P(40, 20)),

            // ---- review additions: a crossed free kick (a pass and a set piece), a pass that was offside (counts as failed), a foul with a SPADL result,
            //      shots with "fail" and "owngoal", and a pass whose tagged outcome is neither success nor a failure ----
            Ev(60, V1, F1(38), "freekick_crossed", h, h1, O("success"), P(55, 10), P(90, 34)),
            Ev(61, V1, F1(39), "foul", h, h1, O("success"), P(45, 45)),
            Ev(65, V1, F1(40), "pass", h, h1, O("offside"), P(70, 30), P(85, 30)),
            Ev(62, V2, F2(52), "shot", a, a1, O("fail"), P(80, 30)),
            Ev(63, V2, F2(53), "shot", h, h2, O("owngoal"), P(15, 30)),
            Ev(64, V2, F2(54), "pass", a, a2, O("yellow_card"), P(40, 30), P(50, 30)),

            // ---- half 2 (events 37..48) ----
            Ev(37, V2, F2(37), "shot", h, h1, O("blocked"), P(20, 30)),
            Ev(38, V2, F2(38), "shot", h, h2, O("goal"), P(10, 34)),
            Ev(39, V2, F2(39), "pass", h, h1, O("success"), P(60, 30), P(50, 30)),
            Ev(40, V2, F2(40), "pass", h, h2, O("success"), P(50, 30), P(40, 30)),
            Ev(41, V2, F2(41), "corner_short", h, h1, O("fail"), P(0, 0), P(5, 5)),
            Ev(42, V2, F2(42), "foul", h, h1, O("red"), P(50, 10)),
            Ev(43, V2, F2(43), "tackle", h, h2, O("fail")),
            Ev(44, V2, F2(44), "shot", a, a1, O("on_target"), P(90, 40)),
            Ev(45, V2, F2(45), "pass", a, a2, O("success"), P(40, 30), P(50, 30)),
            Ev(46, V2, F2(46), "throw_in", a, a1, noOutcome, P(50, 68)),
            Ev(47, V2, F2(47), "keeper_punch", a, none, noOutcome),
            Ev(48, V2, F2(48), "keeper_pick_up", h, none, noOutcome),

            // ---- unknown team ----
            Ev(49, V1, F1(49), "pass", U<Guid>(), none, O("success"), P(50, 34), P(60, 34)),
            Ev(50, V2, F2(50), "shot", U<Guid>(), none, O("goal"), P(10, 10)),
            Ev(51, V1, F1(51), "foul", U<Guid>(), none, noOutcome),

            // ---- unknown half: after half 1 ended, on a video that has no half, after half 2 ended ----
            Ev(52, V1, 5000, "pass", h, h1, O("success"), P(50, 34), P(60, 34)),
            Ev(53, V3, 10, "shot", a, a1, O("saved"), P(10, 34)),
            Ev(54, V2, 4600, "shot_penalty", h, h2, O("missed"), P(11, 34)),

            // ---- left out: deleted, and an event of another match ----
            Ev(57, V1, F1(57), "pass", h, h1, O("success"), deleted: true),
            Ev(58, V1, F1(58), "pass", h, h1, O("success"), matchId: G(2)),
        };
        return e;
    }

    public const int Counted = 63;

    public static TagStatsInput Input() => TagFixtures.Input(Events());
}
