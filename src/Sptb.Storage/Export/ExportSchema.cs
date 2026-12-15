using System.Globalization;
using Sptb.Domain;

namespace Sptb.Storage.Export;

/// <summary>Type of a column. The same four types are used in CSV (text) and Parquet (INT64, DOUBLE, BOOLEAN, UTF-8 string).</summary>
internal enum ColType
{
    Int64,
    Float64,
    Bool,
    String,
}

/// <summary>What a null in a column means.</summary>
internal enum ColNullability
{
    /// <summary>Never empty.</summary>
    Never,

    /// <summary>Empty = UNKNOWN: the reason is in the column named <see cref="ColumnSpec.ReasonColumn"/> (export-v1 section 4).</summary>
    Unknown,

    /// <summary>Empty = the column does not apply to the row by construction (for example <c>cv_run_id</c> of a track a person drew). Not an unknown value, so there is no reason column.</summary>
    Structural,

    /// <summary>The reason column of one or more <see cref="Unknown"/> columns: the name of an <see cref="UnknownReason"/>, empty when the value is known.</summary>
    Reason,
}

/// <summary>One column of one table, with everything the data dictionary says about it.</summary>
internal sealed record ColumnSpec(string Name, ColType Type, string Unit, ColNullability Nullability, string? ReasonColumn, string Th, string En, string Values)
{
    /// <summary>The type name used in the dictionary and the contract.</summary>
    public string TypeName => Type switch
    {
        ColType.Int64 => "int64",
        ColType.Float64 => "float64",
        ColType.Bool => "bool",
        _ => "string",
    };

    /// <summary>The dictionary word for <see cref="Nullability"/>.</summary>
    public string NullabilityName => Nullability switch
    {
        ColNullability.Never => "never",
        ColNullability.Unknown => "unknown",
        ColNullability.Structural => "structural",
        _ => "reason",
    };
}

/// <summary>One table (one CSV file and one Parquet file).</summary>
internal sealed class TableSpec
{
    public TableSpec(string name, string th, string en, string order, IReadOnlyList<ColumnSpec> columns)
    {
        Name = name;
        Th = th;
        En = en;
        Order = order;
        Columns = columns;
    }

    public string Name { get; }

    public string Th { get; }

    public string En { get; }

    /// <summary>Row order (the same in CSV and Parquet, on every export of the same data).</summary>
    public string Order { get; }

    public IReadOnlyList<ColumnSpec> Columns { get; }
}

/// <summary>The tables of export-v1. The code that writes the rows, the data dictionary and the contract (docs/contracts/export-v1.md; a test compares them) all come from this one list.</summary>
internal static class ExportSchema
{
    private const string ReasonValues = "NotObserved | NotTagged | LowConfidence | NoCalibration | Ambiguous | NotApplicable | MissingData";
    private const string SourceValues = "Human | Cv | Interpolated | Inferred | Imported";
    private const string GuidUnit = "guid";

    /// <summary>The suffix of every reason column.</summary>
    public const string ReasonSuffix = "_unknown_reason";

    public static TableSpec Match { get; } = Build("match", "แมตช์ที่ส่งออก (1 แถว)", "The exported match (1 row)", "single row", b => b
        .Req("match_id", ColType.String, GuidUnit, "รหัสแมตช์", "Match id")
        .Opt("title", ColType.String, "", "ชื่อแมตช์ (แมตช์ที่เกิดจากการแท็กก่อนตั้งแมตช์ในหน้า Match Setup ชื่อ __sptb_default_match__; ว่าง = ไม่ได้กรอก)", "Match title (a match made by tagging before Match Setup is titled __sptb_default_match__; empty = not entered)")
        .Unk("match_date", ColType.String, "yyyy-MM-dd", "วันที่แข่ง", "Match date")
        .Unk("competition", ColType.String, "", "รายการแข่งขัน", "Competition")
        .Unk("venue", ColType.String, "", "สนามแข่ง", "Venue")
        .Unk("pitch_length_m", ColType.Float64, "m", "ความยาวสนาม (UNKNOWN จนกว่าผู้ใช้กดยืนยัน ค่าเสนอ 105 ไม่นับ)", "Pitch length (UNKNOWN until a person confirms it; the suggested 105 does not count)")
        .Unk("pitch_width_m", ColType.Float64, "m", "ความกว้างสนาม (UNKNOWN จนกว่าผู้ใช้กดยืนยัน ค่าเสนอ 68 ไม่นับ)", "Pitch width (UNKNOWN until a person confirms it; the suggested 68 does not count)")
        .Req("home_team_id", ColType.String, GuidUnit, "รหัสทีมเหย้า", "Home team id")
        .Req("away_team_id", ColType.String, GuidUnit, "รหัสทีมเยือน", "Away team id"));

    public static TableSpec Teams { get; } = Build("teams", "ทีมของแมตช์ (เหย้า แล้วเยือน)", "The two teams of the match (home, then away)", "home, away", b => b
        .Req("team_id", ColType.String, GuidUnit, "รหัสทีม", "Team id")
        .Req("side", ColType.String, "", "ฝั่งในแมตช์", "Side in the match", "home | away")
        .Opt("name", ColType.String, "", "ชื่อทีม (ว่าง = ไม่ได้กรอก)", "Team name (empty = not entered)")
        .Opt("short_name", ColType.String, "", "ชื่อย่อทีม (ว่าง = ไม่ได้กรอก)", "Short name (empty = not entered)")
        .Unk("kit_primary_hex", ColType.String, "#RRGGBB", "สีเสื้อหลัก (UNKNOWN = ผู้ใช้ไม่ได้เลือก)", "Main kit colour (UNKNOWN = the user did not pick one)")
        .Unk("kit_secondary_hex", ColType.String, "#RRGGBB", "สีเสื้อรอง", "Second kit colour")
        .Unk("goalkeeper_kit_hex", ColType.String, "#RRGGBB", "สีเสื้อผู้รักษาประตู", "Goalkeeper kit colour"));

    public static TableSpec Players { get; } = Build("players", "ผู้เล่นของสองทีม", "Players of the two teams", "team side (home first), shirt number (unknown last), display name, player id", b => b
        .Req("player_id", ColType.String, GuidUnit, "รหัสผู้เล่น", "Player id")
        .Req("team_id", ColType.String, GuidUnit, "รหัสทีม", "Team id")
        .Req("team_side", ColType.String, "", "ฝั่งของทีม", "Side of the team", "home | away")
        .Opt("display_name", ColType.String, "", "ชื่อที่แสดง (ว่าง = ไม่ได้กรอก)", "Display name (empty = not entered)")
        .Unk("shirt_number", ColType.Int64, "", "เบอร์เสื้อ", "Shirt number")
        .Unk("position", ColType.String, "", "ตำแหน่ง", "Position"));

    public static TableSpec Videos { get; } = Build("videos", "วิดีโอที่ผูกกับโปรเจกต์ (ไม่มีพาธไฟล์: video_id คือ SHA-256 ของไฟล์)", "Videos bound to the project (no file path: video_id is the SHA-256 of the file)", "video id", b => b
        .Req("video_id", ColType.String, "sha256 hex", "SHA-256 ของไฟล์วิดีโอทั้งไฟล์ (ใช้อ้างอิงวิดีโอทุกที่)", "SHA-256 of the whole video file (how every other file refers to the video)")
        .Req("width_px", ColType.Int64, "px", "ความกว้างภาพที่แสดง (ไม่หมุน)", "Display width (not rotated)")
        .Req("height_px", ColType.Int64, "px", "ความสูงภาพที่แสดง (ไม่หมุน)", "Display height (not rotated)")
        .Req("frame_count", ColType.Int64, "frame", "จำนวนเฟรมตามดัชนีเฟรม (เฟรมสุดท้ายคือ frame_count - 1)", "Frames in the frame index (the last frame is frame_count - 1)")
        .Req("frame_rate_num", ColType.Int64, "", "เฟรมเรต ตัวตั้ง (เฟรมต่อวินาที = num / den)", "Frame rate numerator (frames per second = num / den)")
        .Req("frame_rate_den", ColType.Int64, "", "เฟรมเรต ตัวหาร", "Frame rate denominator")
        .Req("frame_rate_fps", ColType.Float64, "frame/s", "เฟรมเรตเป็นทศนิยม (num / den) เพื่ออ่านง่าย ค่าที่แม่นคือ num และ den", "Frame rate as a decimal (num / den) for reading; num and den are the exact values")
        .Req("is_constant_frame_rate", ColType.Bool, "", "true = เฟรมเรตคงที่ (เวลาจากเฟรมคำนวณได้) false = เฟรมเรตไม่คงที่ (คอลัมน์เวลาเป็น UNKNOWN)", "true = constant frame rate (time can be worked out from the frame); false = variable (time columns are UNKNOWN)", "true | false")
        .Req("duration_ticks", ColType.Int64, "100 ns", "ความยาววิดีโอ (ใช้แสดงผลเท่านั้น เวลาอ้างอิงคือเฟรม)", "Length of the video (display only; frames are the time reference)")
        .Req("time_base_num", ColType.Int64, "", "time base ของสตรีม ตัวตั้ง", "Stream time base numerator")
        .Req("time_base_den", ColType.Int64, "", "time base ของสตรีม ตัวหาร", "Stream time base denominator")
        .Req("pts_sha256", ColType.String, "sha256 hex", "SHA-256 ของรายการ PTS ทุกเฟรม (พิสูจน์ว่านับเฟรมตรงกับ CV)", "SHA-256 of the list of every frame's PTS (proves the frame count agrees with the CV process)")
        .Req("bound_at", ColType.String, "UTC ISO-8601", "เวลาที่ผูกวิดีโอกับโปรเจกต์", "When the video was bound to the project"));

    public static TableSpec Halves { get; } = Build("halves", "ครึ่งของแมตช์ (period) และทิศบุกของแต่ละทีม ออฟเซ็ตของครึ่งในวิดีโอคือ start_frame", "Halves (periods) of the match and the direction each team attacks; the offset of a half inside its video is start_frame", "half index, video id", b => b
        .Req("match_id", ColType.String, GuidUnit, "รหัสแมตช์", "Match id")
        .Req("half_index", ColType.Int64, "", "ลำดับครึ่ง (1, 2, ต่อเวลา ...)", "Half number (1, 2, extra time ...)")
        .Req("video_id", ColType.String, "sha256 hex", "วิดีโอของครึ่งนี้", "Video of this half")
        .Unk("start_frame", ColType.Int64, "frame", "เฟรมแรกของครึ่งในวิดีโอ (ออฟเซ็ตของครึ่ง)", "First frame of the half in the video (the offset of the half)")
        .Unk("end_frame", ColType.Int64, "frame", "เฟรมสุดท้ายของครึ่งในวิดีโอ (รวมเฟรมนี้)", "Last frame of the half in the video (included)")
        .Unk("start_time_s", ColType.Float64, "s", "เวลาเริ่มครึ่งจากต้นวิดีโอ = start_frame x den / num", "Time the half starts, from the start of the video = start_frame x den / num")
        .Unk("end_time_s", ColType.Float64, "s", "เวลาของเฟรมสุดท้ายของครึ่งจากต้นวิดีโอ", "Time of the last frame of the half, from the start of the video")
        .Unk("home_attacking_direction", ColType.String, "", "ทิศที่ทีมเหย้าบุกในครึ่งนี้ (G1 = ประตูที่เหย้าป้องกันตอนครึ่งแรก ดู domain-v1 §3)", "Direction the home team attacks in this half (G1 = the goal home defends in the first half, see domain-v1 section 3)", "TowardG2 | TowardG1")
        .Unk("away_attacking_direction", ColType.String, "", "ทิศที่ทีมเยือนบุกในครึ่งนี้", "Direction the away team attacks in this half", "TowardG2 | TowardG1"));

    public static TableSpec Events { get; } = Build("events", "เหตุการณ์ที่แท็ก (ไม่รวมที่ถูกลบ) พร้อมพิกัดดิบและพิกัดที่ปรับให้ทีมบุกซ้ายไปขวา", "Tagged events (deleted ones left out) with the raw coordinates and the coordinates turned so the team attacks left to right", "video id, start frame, end frame, event id", b => b
        .Req("event_id", ColType.String, GuidUnit, "รหัสเหตุการณ์", "Event id")
        .Req("command_id", ColType.String, GuidUnit, "รหัสคำสั่งที่สร้างเหตุการณ์", "Id of the command that made the event")
        .Req("match_id", ColType.String, GuidUnit, "รหัสแมตช์", "Match id")
        .Req("video_id", ColType.String, "sha256 hex", "วิดีโอที่ start_frame อ้างถึง", "Video the frames refer to")
        .Req("template_id", ColType.String, GuidUnit, "รหัสแม่แบบแผงปุ่มที่ใช้แท็ก", "Id of the button template used to tag")
        .Req("template_version", ColType.Int64, "", "เวอร์ชันของแม่แบบที่ใช้แท็ก", "Version of the template used to tag")
        .Req("code", ColType.String, "", "รหัสปุ่ม (เช่น SHOT)", "Button code (for example SHOT)")
        .Group("label", "", "ชื่อปุ่ม (จากแม่แบบเวอร์ชันที่ใช้แท็ก) UNKNOWN MissingData = ปุ่มไม่อยู่ในแม่แบบ, NotTagged = ผู้ใช้ปล่อยชื่อว่าง (อีกภาษาหนึ่งที่กรอกไว้ยังอยู่)", "Button label (from the template version used to tag). UNKNOWN: MissingData = the button is not in the template, NotTagged = the user left the label empty (the other language, if filled in, is still there)",
            ("label_th", ColType.String, "ชื่อปุ่มภาษาไทย", "Thai label"), ("label_en", ColType.String, "ชื่อปุ่มภาษาอังกฤษ", "English label"))
        .Unk("spadl_type", ColType.String, "", "ชนิด SPADL ของปุ่ม (ไม่ผูกกับชื่อ code) UNKNOWN: Ambiguous = ปุ่มบอกไม่ได้ (เช่น เตะมุมที่ไม่ได้แท็กว่าเปิดโด่งหรือสั้น), NotApplicable = ปุ่มไม่ใช่การกระทำ SPADL", "SPADL type of the button (not tied to the code name). UNKNOWN: Ambiguous = the button cannot say (for example a corner whose kind was not tagged), NotApplicable = the button is not a SPADL action")
        .Unk("spadl_category", ColType.String, "", "กลุ่มของชนิด SPADL ตามตารางของหน้า Analyze (T20a)", "Group of the SPADL type, from the table of the Analyze page (T20a)", "Shot | Pass | SetPiece | Foul | Tackle | Interception | Clearance | Keeper | Dribble | BadTouch")
        .Req("start_frame", ColType.Int64, "frame", "เฟรมที่เหตุการณ์เริ่ม (เวลาอ้างอิงจริง)", "Frame the event starts (the real time reference)")
        .Req("end_frame", ColType.Int64, "frame", "เฟรมที่เหตุการณ์จบ (เหตุการณ์ชั่วขณะ = start_frame)", "Frame the event ends (an instant event: same as start_frame)")
        .Unk("start_time_s", ColType.Float64, "s", "เวลาของ start_frame จากต้นวิดีโอ = start_frame x den / num (UNKNOWN NotApplicable เมื่อเฟรมเรตไม่คงที่)", "Time of start_frame from the start of the video = start_frame x den / num (UNKNOWN NotApplicable when the frame rate is variable)")
        .Unk("end_time_s", ColType.Float64, "s", "เวลาของ end_frame จากต้นวิดีโอ", "Time of end_frame from the start of the video")
        .Unk("half_index", ColType.Int64, "", "ครึ่งที่ครอบ start_frame (ครึ่งเดียวของวิดีโอนั้นที่ช่วงเฟรมรู้ครบทั้งสองปลาย) UNKNOWN: NotApplicable = ไม่มีครึ่งครอบ, Ambiguous = มีหลายครึ่งหรือครึ่งที่ปลายไม่รู้ครอบได้", "Half that holds start_frame (the one half of that video whose span is fully known and holds it). UNKNOWN: NotApplicable = no half holds it, Ambiguous = several do or a half with an unknown end could")
        .Unk("frame_in_half", ColType.Int64, "frame", "start_frame - start_frame ของครึ่ง (ออฟเซ็ตในครึ่ง)", "start_frame minus the start frame of the half (offset inside the half)")
        .Unk("time_in_half_s", ColType.Float64, "s", "เวลาจากต้นครึ่ง = frame_in_half x den / num", "Time from the start of the half = frame_in_half x den / num")
        .Unk("team_id", ColType.String, GuidUnit, "ทีมที่ทำเหตุการณ์", "Team that made the event")
        .Unk("team_side", ColType.String, "", "ฝั่งของทีม (other = ทีมที่ไม่ใช่เหย้าหรือเยือนของแมตช์นี้)", "Side of the team (other = a team that is neither home nor away of this match)", "home | away | other")
        .Unk("player_id", ColType.String, GuidUnit, "ผู้เล่นที่ทำเหตุการณ์ (ไม่บังคับ ใส่ทีหลังได้)", "Player who made the event (optional, may be added later)")
        .Unk("outcome", ColType.String, "", "ผลของเหตุการณ์ (ค่าตามปุ่ม เช่น goal, saved)", "Outcome (values come from the button, for example goal, saved)")
        .Req("descriptors_json", ColType.String, "JSON", "คำบรรยายเพิ่ม เป็น JSON object คีย์เรียงตามตัวอักษร ({} เมื่อไม่มี)", "Extra descriptors as a JSON object with keys in ordinal order ({} when none)")
        .Unk("time_quality", ColType.String, "", "คุณภาพของเวลา: แท็กจากวิดีโอ หรือคนยืนยันเฟรมแล้ว", "Quality of the time: tagged from video, or the frame confirmed by a person", "VideoTagged | FrameVerified")
        .Group("location", "m", "ตำแหน่งเหตุการณ์ตามพิกัดสนาม domain-v1 §3 (X จากเส้นประตู G1 ไป G2, Y จากเส้นข้าง T1) ค่าดิบที่เก็บไว้ ไม่ปรับทิศ", "Event position on the pitch model of domain-v1 section 3 (X from the G1 goal line to G2, Y from touchline T1); the stored raw value, not turned",
            ("location_x_m", ColType.Float64, "ตำแหน่ง X", "X"), ("location_y_m", ColType.Float64, "ตำแหน่ง Y", "Y"))
        .Group("end_location", "m", "ตำแหน่งจบของเหตุการณ์ (เช่น ปลายทางการส่ง) ค่าดิบ", "End position of the event (for example where a pass ended), raw",
            ("end_location_x_m", ColType.Float64, "X ตำแหน่งจบ", "End X"), ("end_location_y_m", ColType.Float64, "Y ตำแหน่งจบ", "End Y"))
        .Unk("attack_direction", ColType.String, "", "ทิศที่ทีมของเหตุการณ์บุกในครึ่งนั้น (ใช้ปรับพิกัด) UNKNOWN NotTagged เมื่อไม่รู้ครึ่ง ทีม หรือทิศ", "Direction the team of the event attacks in that half (used to turn the coordinates). UNKNOWN NotTagged when the half, the team or the direction is not known", "TowardG2 | TowardG1")
        .Group("location_attack", "m", "ตำแหน่งที่ปรับให้ทีมบุกซ้ายไปขวา (TowardG2 = เดิม, TowardG1 = (L - X, W - Y)) ค่า UNKNOWN เมื่อไม่รู้ตำแหน่ง ทิศ หรือขนาดสนามที่ต้องใช้", "Position turned so the team attacks left to right (TowardG2 = unchanged, TowardG1 = (L - X, W - Y)); UNKNOWN when the position, the direction or the pitch size it needs is unknown",
            ("location_attack_x_m", ColType.Float64, "X ที่ปรับทิศ", "Turned X"), ("location_attack_y_m", ColType.Float64, "Y ที่ปรับทิศ", "Turned Y"))
        .Group("end_location_attack", "m", "ตำแหน่งจบที่ปรับให้ทีมบุกซ้ายไปขวา", "End position turned so the team attacks left to right",
            ("end_location_attack_x_m", ColType.Float64, "X ตำแหน่งจบที่ปรับทิศ", "Turned end X"), ("end_location_attack_y_m", ColType.Float64, "Y ตำแหน่งจบที่ปรับทิศ", "Turned end Y"))
        .Unk("location_source", ColType.String, "", "ที่มาของตำแหน่ง: คนจิ้ม หรือ CV เติมให้ (อนุมานจากแทร็ก)", "Where the position came from: tapped by a person, or filled in by CV (inferred from a track)", "Human | Inferred")
        .Unk("location_track_id", ColType.String, GuidUnit, "แทร็กที่ใช้เติมตำแหน่ง (เมื่อ location_source = Inferred)", "Track the position was taken from (when location_source = Inferred)")
        .Unk("location_frame", ColType.Int64, "frame", "เฟรมที่ใช้เติมตำแหน่ง (เมื่อ location_source = Inferred)", "Frame the position was taken from (when location_source = Inferred)")
        .Unk("location_confidence", ColType.Float64, "0-1", "ความมั่นใจของตำแหน่ง (แยกจากความมั่นใจของเหตุการณ์)", "Confidence of the position (separate from the confidence of the event)")
        .Req("source", ColType.String, "", "ที่มาของเหตุการณ์", "Where the event came from", SourceValues)
        .Unk("confidence", ColType.Float64, "0-1", "ความมั่นใจของเหตุการณ์", "Confidence of the event")
        .Req("created_by", ColType.String, "", "ผู้สร้าง", "Who made it")
        .Req("created_at", ColType.String, "UTC ISO-8601", "เวลาสร้าง", "When it was made"));

    public static TableSpec Tracks { get; } = Build("tracks", "แทร็กของผู้เล่น/กรรมการ (ที่ถูกลบรวมเมื่อเลือก ดูคอลัมน์ is_deleted)", "Tracks of players and referees (deleted ones are included only when asked for; see is_deleted)", "video id, CV run id (none first), CV track id, track id", b => b
        .Req("track_id", ColType.String, GuidUnit, "รหัสแทร็ก (ไม่ใช่รหัสผู้เล่น)", "Track id (not a player id)")
        .Req("video_id", ColType.String, "sha256 hex", "วิดีโอของแทร็ก", "Video of the track")
        .Opt("cv_run_id", ColType.String, GuidUnit, "รอบ CV ที่สร้างแทร็ก (ว่าง = คนสร้างเอง)", "CV run that made the track (empty = made by a person)")
        .Opt("cv_track_id", ColType.Int64, "", "track_id ภายในรอบ CV (ว่าง = คนสร้างเอง)", "track_id inside that CV run (empty = made by a person)")
        .Req("is_pinned", ColType.Bool, "", "true = คนแตะแทร็กนี้แล้ว นำเข้า CV รอบใหม่จะไม่ทับ", "true = a person touched the track, so a new CV import keeps it", "true | false")
        .Req("needs_review", ColType.Bool, "", "true = ระบบติดธงให้คนตรวจ", "true = flagged for a person to check", "true | false")
        .Req("is_deleted", ColType.Bool, "", "true = คนลบแทร็กนี้ใน Review Tracks (T18b) · แทร็กที่ลบจะอยู่ในไฟล์เฉพาะเมื่อเลือกรวมแทร็กที่ลบ (ไม่เช่นนั้นไม่มีแถวนี้เลย จึงไม่มีแถวที่เป็น true)", "true = a person deleted the track in Review Tracks (T18b) · a deleted track is in the file only when 'include deleted tracks' was chosen (otherwise its row is not there at all, so no row is true)", "true | false")
        .Unk("role", ColType.String, "", "บทบาท", "Role", "Player | Goalkeeper | Referee | Other")
        .Unk("team_id", ColType.String, GuidUnit, "ทีมของแทร็ก", "Team of the track")
        .Unk("team_side", ColType.String, "", "ฝั่งของทีม", "Side of the team", "home | away | other")
        .Unk("team_confidence", ColType.Float64, "0-1", "ความมั่นใจของทีม", "Confidence of the team")
        .Group("kit_lab", "", "สีเสื้อที่ตรวจพบในปริภูมิสี CIELAB (L, a, b)", "Kit colour found, in CIELAB (L, a, b)",
            ("kit_lab_l", ColType.Float64, "L*", "L*"), ("kit_lab_a", ColType.Float64, "a*", "a*"), ("kit_lab_b", ColType.Float64, "b*", "b*"))
        .Unk("player_id", ColType.String, GuidUnit, "ผู้เล่นที่คนยืนยันว่าเป็นแทร็กนี้ (ต้องยืนยันก่อนใช้ในสถิติรายคน)", "Player a person confirmed this track to be (needed before per-player statistics)")
        .Req("identity_source", ColType.String, "", "ที่มาของบทบาท ทีม และผู้เล่น (Human เมื่อคนตั้งแล้ว)", "Where role, team and player came from (Human once a person set them)", SourceValues)
        .Req("source", ColType.String, "", "ที่มาของแทร็ก", "Where the track came from", SourceValues)
        .Unk("confidence", ColType.Float64, "0-1", "ความมั่นใจของแทร็ก", "Confidence of the track")
        .Unk("cv_team_label", ColType.String, "", "กลุ่มสีเสื้อที่ CV ให้ (a, b, none = ไม่ใช่ทั้งสองทีม เช่น กรรมการ, unknown = CV ตอบว่าแยกไม่ได้ ซึ่งเป็นคำตอบของ CV ไม่ใช่ค่าที่ขาด จึงเป็นข้อความ unknown ในคอลัมน์นี้ ไม่ใช่ UNKNOWN ว่าง) ว่าง + MissingData = ข้อมูลเก่าหรือคนสร้างแทร็ก", "Colour group the CV gave (a, b, none = neither team, for example a referee, unknown = the CV answered that it could not tell: that is an answer of the CV, not a missing value, so it is the text unknown in this column and not an empty UNKNOWN). Empty + MissingData = older data or a track made by a person", "a | b | none | unknown")
        .Req("point_count", ColType.Int64, "", "จำนวนจุดของแทร็กใน track_points", "Number of points of the track in track_points")
        .Opt("first_frame", ColType.Int64, "frame", "เฟรมแรกที่มีจุด (ว่าง = แทร็กไม่มีจุด)", "First frame with a point (empty = the track has no points)")
        .Opt("last_frame", ColType.Int64, "frame", "เฟรมสุดท้ายที่มีจุด (ว่าง = แทร็กไม่มีจุด)", "Last frame with a point (empty = the track has no points)"));

    public static TableSpec TrackPoints { get; } = Build("track_points", "จุดของแทร็กทีละเฟรม (กล่อง เท้า พิกัดสนาม) เรียงตามแทร็กในตาราง tracks แล้วตามเฟรม", "Points of the tracks, one per frame (box, foot, pitch position), in the order of the tracks table and then by frame", "order of the tracks table, then frame", b => b
        .Req("track_id", ColType.String, GuidUnit, "แทร็กของจุด", "Track of the point")
        .Req("frame", ColType.Int64, "frame", "เฟรม (เฟรมที่ไม่มีแถว = ไม่รู้ ไม่ใช่ \"ไม่เจอ\" สำหรับเฟรมนอกช่วงที่ CV ประมวลผล)", "Frame (a frame without a row is unknown, and for frames outside what the CV run processed it does not mean \"not found\")")
        .Unk("time_s", ColType.Float64, "s", "เวลาของเฟรมจากต้นวิดีโอ (NotApplicable เมื่อเฟรมเรตไม่คงที่)", "Time of the frame from the start of the video (NotApplicable when the frame rate is variable)")
        .Req("bbox_x1_px", ColType.Float64, "px", "กล่อง: ซ้าย (จุดเริ่มซ้ายบนของภาพ)", "Box: left (origin top-left of the picture)")
        .Req("bbox_y1_px", ColType.Float64, "px", "กล่อง: บน", "Box: top")
        .Req("bbox_x2_px", ColType.Float64, "px", "กล่อง: ขวา", "Box: right")
        .Req("bbox_y2_px", ColType.Float64, "px", "กล่อง: ล่าง", "Box: bottom")
        .Req("foot_x_px", ColType.Float64, "px", "จุดเท้า X (กึ่งกลางขอบล่างของกล่อง)", "Foot point X (middle of the bottom edge of the box)")
        .Req("foot_y_px", ColType.Float64, "px", "จุดเท้า Y", "Foot point Y")
        .Group("pitch", "m", "ตำแหน่งบนสนามที่โปรแกรมคำนวณจากจุดเท้าด้วยคาลิเบรตที่ valid (domain-v1 v1.6) UNKNOWN NoCalibration เมื่อไม่มีคาลิเบรตที่ valid ในเฟรมนั้นหรือไม่รู้ขนาดสนาม", "Position on the pitch worked out by the program from the foot point with a valid calibration (domain-v1 v1.6). UNKNOWN NoCalibration when no valid calibration covers the frame or the pitch size is unknown",
            ("pitch_x_m", ColType.Float64, "X", "X"), ("pitch_y_m", ColType.Float64, "Y", "Y"))
        .Unk("in_pitch", ColType.Bool, "", "จุดเท้าอยู่ในสนาม (บนเส้นนับว่าอยู่)", "Foot point is inside the pitch (on a line counts as inside)", "true | false")
        .Req("source", ColType.String, "", "ที่มาของจุด", "Where the point came from", SourceValues)
        .Unk("confidence", ColType.Float64, "0-1", "ความมั่นใจของจุด", "Confidence of the point"));

    public static TableSpec BallPoints { get; } = Build("ball_points", "ตำแหน่งบอลทีละเฟรม (เฟรมที่ไม่มีแถว = ไม่รู้)", "Ball position, one row per frame that has one (a frame without a row is unknown)", "video id, frame", b => b
        .Req("video_id", ColType.String, "sha256 hex", "วิดีโอ", "Video")
        .Req("frame", ColType.Int64, "frame", "เฟรม", "Frame")
        .Unk("time_s", ColType.Float64, "s", "เวลาของเฟรมจากต้นวิดีโอ (NotApplicable เมื่อเฟรมเรตไม่คงที่)", "Time of the frame from the start of the video (NotApplicable when the frame rate is variable)")
        .Unk("state", ColType.String, "", "Visible = เจอบอล, NotVisible = มั่นใจว่ามองไม่เห็น, UNKNOWN = ตัวตรวจไม่เจอและไม่รู้ (ไม่ใช่ NotVisible)", "Visible = ball found, NotVisible = sure it cannot be seen, UNKNOWN = the detector found nothing and does not know (not the same as NotVisible)", "Visible | NotVisible")
        .Group("image", "px", "ตำแหน่งบอลในภาพ (จุดเริ่มซ้ายบน)", "Ball position in the picture (origin top-left)",
            ("image_x_px", ColType.Float64, "X ในภาพ", "Picture X"), ("image_y_px", ColType.Float64, "Y ในภาพ", "Picture Y"))
        .Group("pitch", "m", "ตำแหน่งบอลบนสนาม (คำนวณจากคาลิเบรตที่ valid)", "Ball position on the pitch (worked out with a valid calibration)",
            ("pitch_x_m", ColType.Float64, "X", "X"), ("pitch_y_m", ColType.Float64, "Y", "Y"))
        .Req("source", ColType.String, "", "ที่มาของจุด", "Where the point came from", SourceValues)
        .Unk("confidence", ColType.Float64, "0-1", "ความมั่นใจของจุด", "Confidence of the point")
        .Opt("cv_run_id", ColType.String, GuidUnit, "รอบ CV ที่สร้างจุด (ว่าง = คนสร้างเอง)", "CV run that made the point (empty = made by a person)"));

    public static TableSpec Calibrations { get; } = Build("calibrations", "คาลิเบรตสนาม (ภาพ ไป สนาม) ต่อช่วงเฟรม · คู่จุดอยู่ในตาราง calibration_pairs", "Pitch calibrations (picture to pitch) per frame span; the point pairs are in calibration_pairs", "video id, valid_start_frame, calibration id", b => b
        .Req("calibration_id", ColType.String, GuidUnit, "รหัสคาลิเบรต", "Calibration id")
        .Req("video_id", ColType.String, "sha256 hex", "วิดีโอ", "Video")
        .Req("model", ColType.String, "", "แบบจำลองกล้องที่ใช้: homography = ภาพตรง (T16), cylinder = ภาพพาโนรามาโค้ง (T16p) ดูคอลัมน์ model_params และ matrix_maps", "Camera model used: homography = straight picture (T16), cylinder = curved panorama (T16p); see the columns model_params and matrix_maps", ExportConstants.CalibrationModelHomography + " | " + ExportConstants.CalibrationModelCylinder)
        .Req("valid_start_frame", ColType.Int64, "frame", "เฟรมแรกที่คาลิเบรตนี้ใช้ได้", "First frame this calibration covers")
        .Req("valid_end_frame", ColType.Int64, "frame", "เฟรมสุดท้ายที่คาลิเบรตนี้ใช้ได้ (รวมเฟรมนี้)", "Last frame this calibration covers (included)")
        .Req("is_valid", ColType.Bool, "", "true = ผ่านเกณฑ์ domain-v1 §4 และใช้แปลงพิกัดได้ false = ห้ามแปลงพิกัด", "true = passes the rules of domain-v1 section 4 and may be used to convert coordinates; false = must not be used", "true | false")
        .Unk("g1_side", ColType.String, "", "ด้านของภาพที่เป็นประตู G1", "Side of the picture where the G1 goal is", "Left | Right")
        .Group("homography", "", "เมทริกซ์ 3x3 เรียงทีละแถว ไปสนาม (เมตร) ว่าแปลงจากอะไรให้ดูคอลัมน์ matrix_maps (homography: จากจุดในภาพ px; cylinder: จากภาพที่ทำให้ตรงแล้ว) UNKNOWN NoCalibration เมื่อไม่ valid (เมทริกซ์ศูนย์ = ไม่มีเมทริกซ์)", "3x3 matrix to the pitch (m), row by row; what it maps FROM is in the column matrix_maps (homography: the picture point in px; cylinder: the straightened picture). UNKNOWN NoCalibration when not valid (a zero matrix means no matrix)",
            ("h00", ColType.Float64, "แถว 0 คอลัมน์ 0", "row 0, column 0"), ("h01", ColType.Float64, "แถว 0 คอลัมน์ 1", "row 0, column 1"), ("h02", ColType.Float64, "แถว 0 คอลัมน์ 2", "row 0, column 2"),
            ("h10", ColType.Float64, "แถว 1 คอลัมน์ 0", "row 1, column 0"), ("h11", ColType.Float64, "แถว 1 คอลัมน์ 1", "row 1, column 1"), ("h12", ColType.Float64, "แถว 1 คอลัมน์ 2", "row 1, column 2"),
            ("h20", ColType.Float64, "แถว 2 คอลัมน์ 0", "row 2, column 0"), ("h21", ColType.Float64, "แถว 2 คอลัมน์ 1", "row 2, column 1"), ("h22", ColType.Float64, "แถว 2 คอลัมน์ 2", "row 2, column 2"))
        .Unk("reprojection_error_px", ColType.Float64, "px", "ความคลาดของจุดที่ใช้คำนวณ (UNKNOWN NotApplicable เมื่อมี 4 คู่พอดี)", "Error of the pairs used to compute it (UNKNOWN NotApplicable with exactly 4 pairs)")
        .Unk("check_error_m", ColType.Float64, "m", "ความคลาดเฉลี่ยของจุดตรวจที่ไม่ได้ใช้คำนวณ (UNKNOWN NotObserved เมื่อไม่มีจุดตรวจ)", "Mean error of the check points that were not used to compute it (UNKNOWN NotObserved without check points)")
        .Req("pair_count", ColType.Int64, "", "จำนวนคู่จุดทั้งหมด (รวมจุดตรวจ)", "Number of point pairs (check points included)")
        .Req("check_pair_count", ColType.Int64, "", "จำนวนจุดตรวจ", "Number of check points")
        .Unk("confirmed_by", ColType.String, "", "ผู้ยืนยันคาลิเบรต", "Who confirmed the calibration")
        .Req("model_params", ColType.String, "JSON", "ตัวเลขเพิ่มของแบบจำลอง เป็นอาร์เรย์ JSON: homography = [] · cylinder = [f, cy] (f = ความยาวโฟกัสของทรงกระบอกเป็นพิกเซล, cy = แถวของแกนในภาพเป็นพิกเซล; แกนอยู่ที่คอลัมน์กึ่งกลางความกว้างภาพ)", "Extra numbers of the model, a JSON array: homography = [] ; cylinder = [f, cy] (f = focal length of the cylinder in pixels, cy = picture row of the axis in pixels; the axis is at the middle column of the picture width)")
        .Req("matrix_maps", ColType.String, "", "เมทริกซ์ h00..h22 แปลงจากอะไรไปสนาม: image_to_pitch = จากจุดในภาพ (px) โดยตรง (homography) · straightened_image_to_pitch = จากภาพที่ทำให้ตรงแล้ว (cylinder): x = f*tan((u - cx)/f), y = (v - cy)/cos((u - cx)/f) โดย cx = ครึ่งหนึ่งของความกว้างภาพ แล้วจึงใช้เมทริกซ์", "What the matrix h00..h22 maps to the pitch: image_to_pitch = the picture point (px) directly (homography); straightened_image_to_pitch = the straightened picture (cylinder): x = f*tan((u - cx)/f), y = (v - cy)/cos((u - cx)/f) with cx = half the picture width, then the matrix is applied", ExportConstants.CalibrationMatrixImage + " | " + ExportConstants.CalibrationMatrixStraightened));

    public static TableSpec CalibrationPairs { get; } = Build("calibration_pairs", "คู่จุดของคาลิเบรต (จุดในภาพ กับจุดบนสนาม)", "Point pairs of the calibrations (a picture point and a pitch point)", "order of the calibrations table, then pair_index", b => b
        .Req("calibration_id", ColType.String, GuidUnit, "คาลิเบรตของคู่จุด", "Calibration of the pair")
        .Req("pair_index", ColType.Int64, "", "ลำดับคู่ในคาลิเบรต เริ่มที่ 0", "Position of the pair in the calibration, from 0")
        .Req("image_x_px", ColType.Float64, "px", "จุดในภาพ X", "Picture point X")
        .Req("image_y_px", ColType.Float64, "px", "จุดในภาพ Y", "Picture point Y")
        .Req("pitch_x_m", ColType.Float64, "m", "จุดบนสนาม X", "Pitch point X")
        .Req("pitch_y_m", ColType.Float64, "m", "จุดบนสนาม Y", "Pitch point Y")
        .Req("is_check", ColType.Bool, "", "true = จุดตรวจ ไม่ใช้คำนวณ homography", "true = check point, not used to compute the homography", "true | false"));

    public static TableSpec CvRuns { get; } = Build("cv_runs", "การนำเข้าผล CV แต่ละรอบ (โมเดล hash น้ำหนัก ค่าตั้งที่ใช้จริง) เพื่อทำซ้ำผลได้", "Each CV import (models, weight hashes, the settings really used) so the results can be reproduced", "video id, imported_at, CV run id", b => b
        .Req("cv_run_id", ColType.String, GuidUnit, "รหัสรอบ CV", "CV run id")
        .Req("video_id", ColType.String, "sha256 hex", "วิดีโอ", "Video")
        .Req("contract_version", ColType.String, "", "สัญญาไฟล์ผลลัพธ์ของ CV (เช่น cv-io-v1)", "Contract of the CV result files (for example cv-io-v1)")
        .Req("status", ColType.String, "", "สถานะรอบที่นำเข้า (Cancelled = นำเข้าเฉพาะช่วง frames_start..frames_end)", "Status of the imported run (Cancelled = only frames_start..frames_end were imported)", "Completed | Cancelled")
        .Req("imported_at", ColType.String, "UTC ISO-8601", "เวลาที่นำเข้า", "When it was imported")
        .Req("imported_by", ColType.String, "", "ผู้นำเข้า", "Who imported it")
        .Req("frames_start", ColType.Int64, "frame", "เฟรมแรกที่ CV ประมวลผล", "First frame the CV run processed")
        .Req("frames_end", ColType.Int64, "frame", "เฟรมสุดท้ายที่ CV ประมวลผล (เฟรมนอกช่วงนี้ไม่รู้)", "Last frame the CV run processed (frames outside are unknown)")
        .Unk("team_a_id", ColType.String, GuidUnit, "ทีมที่กลุ่มสี a หมายถึง", "Team that colour group a stands for")
        .Unk("team_b_id", ColType.String, GuidUnit, "ทีมที่กลุ่มสี b หมายถึง", "Team that colour group b stands for")
        .Group("models", "", "โมเดลที่ใช้ (หลายโมเดลคั่นด้วย ; ตามลำดับเดียวกันทุกคอลัมน์) UNKNOWN MissingData เมื่อ manifest ของ CV ไม่มีข้อมูลนี้", "Models used (several models are joined with ; in the same order in every column). UNKNOWN MissingData when the CV manifest does not have this",
            ("model_names", ColType.String, "ชื่อโมเดล", "Model names"), ("model_onnx_sha256s", ColType.String, "SHA-256 ของไฟล์ ONNX", "SHA-256 of the ONNX files"),
            ("model_source_sha256s", ColType.String, "SHA-256 ของน้ำหนักต้นฉบับ", "SHA-256 of the source weights"), ("model_weights_licenses", ColType.String, "ไลเซนส์ของน้ำหนัก", "Licences of the weights"))
        .Group("runtime", "", "เครื่องที่รัน CV: อุปกรณ์และ provider ของ ONNX Runtime (provider คั่นด้วย ;)", "Where the CV ran: device and ONNX Runtime providers (providers joined with ;)",
            ("device", ColType.String, "อุปกรณ์ (dml, cuda, cpu)", "Device (dml, cuda, cpu)"), ("providers", ColType.String, "provider", "Providers"))
        .Unk("cv_created_at", ColType.String, "UTC ISO-8601", "เวลาที่ CV เขียน manifest", "When the CV process wrote its manifest")
        .Unk("config_effective_json", ColType.String, "JSON", "ค่าตั้งที่ CV ใช้จริงทั้งหมด (config_effective ใน manifest; พาธเต็มเหลือเฉพาะชื่อไฟล์เหมือน manifest_json)", "Every setting the CV really used (config_effective of the manifest; full paths are reduced to file names, as in manifest_json)")
        .Req("manifest_sha256", ColType.String, "sha256 hex", "SHA-256 ของข้อความ manifest.json ของ CV ตามที่เก็บไว้ในโปรเจกต์ก่อนตัดพาธออก (ไว้ตรวจที่มา)", "SHA-256 of the text of the CV manifest.json as stored in the project, before the paths were taken out (to check where manifest_json came from)")
        .Req("manifest_json", ColType.String, "JSON", "manifest.json ของ CV ทั้งก้อน แต่ตัดพาธของเครื่องผู้ใช้ออก: video.path เป็น null และข้อความที่เป็นพาธเต็มเหลือเฉพาะชื่อไฟล์", "The whole CV manifest.json with the paths of the user's machine taken out: video.path is null and every text that is a full path is reduced to its file name"));

    /// <summary>Every table in the order of the files of the export.</summary>
    public static IReadOnlyList<TableSpec> All { get; } = [Match, Teams, Players, Videos, Halves, Events, Tracks, TrackPoints, BallPoints, Calibrations, CalibrationPairs, CvRuns];

    /// <summary>The dictionary describes itself too, so every file the export writes is covered.</summary>
    public static TableSpec DictionaryTable { get; } = Build("data_dictionary", "พจนานุกรมข้อมูลนี้: หนึ่งแถวต่อหนึ่งคอลัมน์ของทุกไฟล์ (รวมตัวมันเอง)", "This data dictionary: one row per column of every file (including itself)", "table order of the export, then column position", b => b
        .Req("file", ColType.String, "", "ชื่อตาราง (ไฟล์ <ชื่อ>.csv และ <ชื่อ>.parquet)", "Table name (files <name>.csv and <name>.parquet)")
        .Req("position", ColType.Int64, "", "ลำดับคอลัมน์ในไฟล์ เริ่มที่ 1", "Column position in the file, from 1")
        .Req("column", ColType.String, "", "ชื่อคอลัมน์", "Column name")
        .Req("type", ColType.String, "", "ชนิด: int64, float64, bool หรือ string (ใน Parquet คือ INT64, DOUBLE, BOOLEAN, UTF-8)", "Type: int64, float64, bool or string (in Parquet: INT64, DOUBLE, BOOLEAN, UTF-8)", "int64 | float64 | bool | string")
        .Opt("unit", ColType.String, "", "หน่วยหรือรูปแบบ (ว่าง = ไม่มี)", "Unit or format (empty = none)")
        .Req("nullability", ColType.String, "", "ค่าว่างหมายถึงอะไร: never = ไม่เคยว่าง, unknown = ว่าง = UNKNOWN (ดูคอลัมน์ reason_column), structural = ว่างเพราะโครงสร้าง, reason = คอลัมน์เหตุผล", "What empty means: never = never empty, unknown = empty = UNKNOWN (see reason_column), structural = empty by construction, reason = a reason column", "never | unknown | structural | reason")
        .Opt("reason_column", ColType.String, "", "ชื่อคอลัมน์ที่บอกเหตุผลเมื่อค่านี้ว่าง (ว่างถ้าไม่มี)", "Name of the column that says why this one is empty (empty if none)")
        .Req("description_th", ColType.String, "", "คำอธิบายภาษาไทย", "Description in Thai")
        .Req("description_en", ColType.String, "", "คำอธิบายภาษาอังกฤษ", "Description in English")
        .Opt("values", ColType.String, "", "ค่าที่เป็นไปได้ (ว่าง = ค่าอิสระ)", "Possible values (empty = free value)"));

    // ------------------------------------------------------------------ export-v1.1 (T21b): the track statistics (T21a). Present only when the export asked for them; the 12 tables above are unchanged.

    public static TableSpec TrackStatsSubjects { get; } = Build("track_stats_subjects",
        "สถิติกายภาพจากแทร็ก: หนึ่งแถวต่อ (ผู้เล่นที่ยืนยันแล้ว หรือแทร็กที่ยังไม่มีผู้เล่น) ต่อครึ่ง และแถว total ของทั้งแมตช์ (ประมาณจากกล้องตัวเดียว ไม่ใช่ค่าวัดจริง; ค่าที่ไม่รู้ว่าง + เหตุผล)",
        "Physical statistics from the tracks: one row per (confirmed player, or a track with no player) per half, and a total row for the whole match (an estimate from one camera, not a measurement; UNKNOWN is empty plus a reason)",
        "subject order of the statistics (team in match order, players before unnamed tracks, then id); for each subject the halves in order, the frames outside every known half if there are any, then the total row", b => b
            .Req("scope", ColType.String, "", "ขอบเขตของแถว: half = หนึ่งครึ่ง, outside_halves = เฟรมที่ไม่อยู่ในครึ่งใดที่รู้ขอบ, total = ทั้งแมตช์", "Scope of the row: half = one half, outside_halves = frames that lie in no half with known ends, total = the whole match", "half | outside_halves | total")
            .Unk("half_index", ColType.Int64, "", "ลำดับครึ่ง (UNKNOWN: NotTagged = เฟรมนอกครึ่งที่รู้ขอบ, NotApplicable = แถว total)", "Half number (UNKNOWN: NotTagged = frames outside the known halves, NotApplicable = the total row)")
            .Unk("team_id", ColType.String, GuidUnit, "ทีมของผู้เล่นหรือแทร็ก (ผู้เล่นที่ยืนยันใช้ทีมตามรายชื่อ)", "Team of the player or track (a confirmed player takes the roster team)")
            .Unk("team_side", ColType.String, "", "ฝั่งของทีม (other = ทีมที่ไม่ใช่เหย้าหรือเยือนของแมตช์นี้)", "Side of the team (other = a team that is neither home nor away of this match)", "home | away | other")
            .Unk("player_id", ColType.String, GuidUnit, "ผู้เล่นที่คนยืนยันว่าเป็นแทร็กเหล่านี้ (UNKNOWN NotTagged = ยังไม่มีใครยืนยัน แถวนี้เป็นของแทร็กเดียว)", "Player a person confirmed these tracks to be (UNKNOWN NotTagged = nobody confirmed; the row is about one track)")
            .Req("track_ids", ColType.String, "guid; guid ...", "แทร็กที่ใช้ เรียงตามรหัส คั่นด้วย ;", "The tracks used, in id order, joined with ;")
            .Unk("role", ColType.String, "", "บทบาท (UNKNOWN เมื่อแทร็กไม่ตรงกัน)", "Role (UNKNOWN when the tracks disagree)", "Player | Goalkeeper | Referee | Other")
            .Metrics());

    public static TableSpec TrackStatsTeams { get; } = Build("track_stats_teams",
        "สถิติกายภาพรวมต่อทีม: หนึ่งแถวต่อ (ทีม, ครึ่ง) และแถว total (ระยะและเวลารวมกัน ความเร็วสูงสุดคือค่าสูงสุดของทุกคน)",
        "Physical statistics added up per team: one row per (team, half) and a total row (distances and times add up; the maximum speed is the largest of all)",
        "teams in match order, then teams not in the match, then the group with no known team; for each the halves in order, the frames outside every known half if there are any, then the total row", b => b
            .Req("scope", ColType.String, "", "ขอบเขตของแถว", "Scope of the row", "half | outside_halves | total")
            .Unk("half_index", ColType.Int64, "", "ลำดับครึ่ง", "Half number")
            .Unk("team_id", ColType.String, GuidUnit, "ทีม (UNKNOWN = กลุ่มของผู้เล่นที่ไม่รู้ทีม)", "Team (UNKNOWN = the group of subjects with no known team)")
            .Unk("team_side", ColType.String, "", "ฝั่งของทีม", "Side of the team", "home | away | other")
            .Req("subject_count", ColType.Int64, "", "จำนวนผู้เล่น/แทร็กที่รวมกัน", "Number of players or tracks added together")
            .Metrics());

    public static TableSpec TeamShape { get; } = Build("team_shape",
        "รูปทรงทีมตามเวลา: หนึ่งแถวต่อ (ทีม, ช่วงเวลา) ตามช่วงของ shape_interval_seconds ใน manifest (ค่าที่ไม่รู้ว่าง + เหตุผล; ไม่มีแถวสำหรับช่วงที่ทีมไม่มีใครมีตำแหน่งเลย)",
        "Team shape over time: one row per (team, instant) at the interval of shape_interval_seconds in the manifest (UNKNOWN is empty plus a reason; there is no row for an instant at which nobody of the team has a position)",
        "team in match order, then video id, then frame", b => b
            .Req("team_id", ColType.String, GuidUnit, "ทีม", "Team")
            .Req("team_side", ColType.String, "", "ฝั่งของทีม", "Side of the team", "home | away | other")
            .Req("video_id", ColType.String, "sha256 hex", "วิดีโอของช่วงเวลานี้", "Video of this instant")
            .Req("frame", ColType.Int64, "frame", "เฟรมของช่วงเวลา (เวลาอ้างอิงจริง)", "Frame of the instant (the real time reference)")
            .Req("time_s", ColType.Float64, "s", "เวลาของเฟรมจากต้นวิดีโอ", "Time of the frame from the start of the video")
            .Unk("half_index", ColType.Int64, "", "ครึ่งของช่วงเวลา", "Half of the instant")
            .Req("players_used", ColType.Int64, "", "จำนวนผู้เล่นที่เห็นและใช้คำนวณรูปทรง", "Players seen at the instant and used for the shape")
            .Unk("width_m", ColType.Float64, "m", "ความกว้าง = ช่วงตามแกน Y (UNKNOWN เมื่อเห็นผู้เล่นน้อยกว่าเกณฑ์ min_players_for_shape)", "Width = extent along Y (UNKNOWN when fewer players than min_players_for_shape were seen)")
            .Unk("length_m", ColType.Float64, "m", "ความยาว = ช่วงตามแกน X", "Length = extent along X")
            .Unk("hull_area_m2", ColType.Float64, "m2", "พื้นที่ convex hull", "Area of the convex hull")
            .Unk("defensive_line_height_m", ColType.Float64, "m", "ระยะจากเส้นประตูตัวเองถึงผู้เล่นที่ถอยลึกสุดที่ไม่ใช่ผู้รักษาประตู (ต้องรู้ทิศบุกและขนาดสนาม)", "Distance from the own goal line to the rearmost player who is not a goalkeeper (needs the attacking direction and the pitch size)")
            .Unk("line_means_x_m", ColType.String, "JSON array of m", "ค่าเฉลี่ย X ของแต่ละแนว จากประตูตัวเองไปประตูที่บุก (หมุนให้บุกซ้ายไปขวา) เป็นอาร์เรย์ JSON", "Mean X of each line from the own goal toward the attacked goal (turned to attack left to right), a JSON array")
            .Unk("line_spacings_m", ColType.String, "JSON array of m", "ระยะห่างระหว่างแนวที่ติดกัน เป็นอาร์เรย์ JSON", "Distances between neighbouring lines, a JSON array"));

    /// <summary>The three tables of export-v1.1 (the track statistics), in file order. They are written only when the export asks for them.</summary>
    public static IReadOnlyList<TableSpec> TrackStatsTables { get; } = [TrackStatsSubjects, TrackStatsTeams, TeamShape];

    /// <summary>Every data table including the track statistics tables, then the dictionary: what the dictionary of an export with statistics, and section 7 of the contract, describe.</summary>
    public static IReadOnlyList<TableSpec> AllWithTrackStats { get; } = [.. All, .. TrackStatsTables, DictionaryTable];

    /// <summary>The table of a name, or null.</summary>
    public static TableSpec? Find(string name) => All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

    /// <summary>Position of <paramref name="column"/> in <paramref name="table"/> (0-based); throws when there is no such column.</summary>
    public static int IndexOf(TableSpec table, string column)
    {
        for (var i = 0; i < table.Columns.Count; i++)
        {
            if (string.Equals(table.Columns[i].Name, column, StringComparison.Ordinal)) return i;
        }

        throw new ArgumentException($"Table {table.Name} has no column {column}.", nameof(column));
    }

    private static TableSpec Build(string name, string th, string en, string order, Func<TableBuilder, TableBuilder> columns) =>
        new(name, th, en, order, columns(new TableBuilder()).Columns);

    private sealed class TableBuilder
    {
        private readonly List<ColumnSpec> _columns = [];

        public IReadOnlyList<ColumnSpec> Columns => _columns;

        /// <summary>The columns every group of the track statistics has (T21b): coverage, distance, zones, speed, sprints and what was not counted. Zone <c>i</c> is zone <c>i</c> of <c>track_stats_options.speed_zones_kmh</c> in the manifest.</summary>
        public TableBuilder Metrics()
        {
            Req("observed_s", ColType.Float64, "s", "เวลาที่มีตำแหน่งใช้ได้", "Time that has a usable position");
            Req("observed_frames", ColType.Int64, "frame", "จำนวนเฟรมที่มีตำแหน่งใช้ได้", "Frames that have a usable position");
            Req("points_given", ColType.Int64, "", "จำนวนจุดที่ได้รับ (ภายในตัวกรอง) ก่อนตัดทิ้ง", "Points given (inside the filter), before any were thrown away");
            Req("points_dropped", ColType.Int64, "", "จำนวนจุดที่ถูกตัดทิ้ง (ไม่มีตำแหน่งสนาม ไม่ใช่ตัวเลข เฟรมซ้ำ จุดกระโดด ท่อนสั้น หรือจุดที่ CV เติม) นับแยกตามเหตุผลในโปรแกรม", "Points thrown away (no pitch position, not a number, a doubled frame, a spike, a short segment or a point CV filled in), counted by reason inside the program");
            Unk("window_frames", ColType.Int64, "frame", "จำนวนเฟรมของครึ่งในตัวกรอง (UNKNOWN เมื่อไม่รู้ครึ่ง หรือเป็นแถวของทีม)", "Frames of the half inside the filter (UNKNOWN without a known half, and for a team row)");
            Unk("fraction_of_window", ColType.Float64, "0-1", "เฟรมที่มีตำแหน่ง ÷ window_frames (% ครอบคลุมของครึ่ง)", "Observed frames divided by window_frames (coverage of the half)");
            Req("span_frames", ColType.Int64, "frame", "จำนวนเฟรมจากเฟรมแรกถึงเฟรมสุดท้ายที่มีตำแหน่ง", "Frames from the first to the last observed frame");
            Unk("fraction_of_span", ColType.Float64, "0-1", "เฟรมที่มีตำแหน่ง ÷ span_frames (% ครอบคลุมของช่วงที่แทร็กมีอยู่)", "Observed frames divided by span_frames (coverage of the life of the track)");
            Unk("total_distance_m", ColType.Float64, "m", "ระยะรวม (ประมาณจากกล้อง; ไม่รวมก้าวที่ช้ากว่า zone_deadband_kmh; UNKNOWN เมื่อวัดก้าวไม่ได้เลย)", "Total distance (estimated from the camera; steps slower than zone_deadband_kmh are not counted; UNKNOWN when no step could be measured)");
            for (var zone = 1; zone <= TrackStatsExportConstants.ZoneCount; zone++)
            {
                Unk($"zone{zone}_m", ColType.Float64, "m", $"ระยะในโซนความเร็วที่ {zone} (ขอบเขตของโซนอยู่ใน manifest: track_stats_options.speed_zones_kmh)", $"Distance in speed zone {zone} (the bounds of the zones are in the manifest: track_stats_options.speed_zones_kmh)");
            }

            Unk("max_speed_kmh", ColType.Float64, "km/h", "ความเร็วสูงสุด (จากตัวอย่างที่มีหน้าต่างเต็มเท่านั้น; ต่ำกว่าจริงได้สำหรับช่วงที่สั้นกว่า ~1 วินาที)", "Maximum speed (from samples with a full window only; it reads low for efforts shorter than about a second)");
            Unk("mean_speed_kmh", ColType.Float64, "km/h", "ความเร็วเฉลี่ย = ระยะ ÷ เวลาของก้าว", "Mean speed = distance / step time");
            Unk("sprints", ColType.Int64, "", "จำนวนสปรินต์ (ช่วงต่อเนื่องที่ความเร็ว ≥ sprint_threshold_kmh นาน ≥ min_sprint_seconds)", "Number of sprints (an unbroken run at or above sprint_threshold_kmh that lasts at least min_sprint_seconds)");
            Req("step_s", ColType.Float64, "s", "เวลาที่ก้าวที่วัดได้ครอบคลุม (ฐานของระยะ ไม่เท่ากับ observed_s)", "Time covered by the measured steps (the basis of the distance; not the same as observed_s)");
            Req("no_speed_s", ColType.Float64, "s", "วินาทีที่มีตำแหน่งแต่ไม่มีความเร็วใช้ได้ จึงไม่มีระยะ (ท่อนสั้นกว่าหน้าต่าง) เช่น ช่วงสั้นกว่า 1 วินาทีไม่มีความเร็ว", "Observed seconds with no usable speed, so no distance (a segment shorter than the window), for example a stretch shorter than one second has no speed");
            Req("held_edge_s", ColType.Float64, "s", "วินาทีของก้าวที่ใช้ความเร็วจากตัวอย่างที่ใกล้ที่สุดที่มีหน้าต่างเต็ม (ขอบท่อน) ไม่ใช้กับความเร็วสูงสุดและสปรินต์", "Seconds of steps whose speed was held from the nearest full window at a segment edge; not used for the maximum speed or the sprints");
            Req("distance_below_stationary_m", ColType.Float64, "m", "ระยะของก้าวที่ช้ากว่า zone_deadband_kmh ซึ่งไม่ได้นับใน total_distance_m (ส่วนใหญ่คือสัญญาณรบกวนของตำแหน่ง)", "Distance of steps slower than zone_deadband_kmh, which is not in total_distance_m (mostly position noise)");
            Req("zone_deadband_kmh", ColType.Float64, "km/h", "ความเร็ว (กม./ชม.) ที่ต่ำกว่านี้ถือว่ายืนนิ่ง ไม่นับระยะ (0 = ปิด) ดังนั้นโซนแรกเริ่มที่ค่านี้จริง ๆ", "Speed (km/h) below which a step counts as standing still and adds no distance (0 = off), so the first zone really starts here");
            return this;
        }

        public TableBuilder Req(string name, ColType type, string unit, string th, string en, string values = "")
        {
            _columns.Add(new ColumnSpec(name, type, unit, ColNullability.Never, null, th, en, values));
            return this;
        }

        public TableBuilder Opt(string name, ColType type, string unit, string th, string en, string values = "")
        {
            _columns.Add(new ColumnSpec(name, type, unit, ColNullability.Structural, null, th, en, values));
            return this;
        }

        /// <summary>A value that may be UNKNOWN, followed by its reason column.</summary>
        public TableBuilder Unk(string name, ColType type, string unit, string th, string en, string values = "")
        {
            var reason = name + ReasonSuffix;
            _columns.Add(new ColumnSpec(name, type, unit, ColNullability.Unknown, reason, th, en, values));
            _columns.Add(ReasonColumn(reason, name));
            return this;
        }

        /// <summary>Several columns that are known or unknown together, followed by ONE reason column named after the group.</summary>
        public TableBuilder Group(string group, string unit, string th, string en, params (string Name, ColType Type, string Th, string En)[] parts)
        {
            var reason = group + ReasonSuffix;
            foreach (var part in parts)
            {
                _columns.Add(new ColumnSpec(part.Name, part.Type, unit, ColNullability.Unknown, reason, part.Th + " · " + th, part.En + " - " + en, ""));
            }

            _columns.Add(ReasonColumn(reason, string.Join(", ", parts.Select(p => p.Name))));
            return this;
        }

        private static ColumnSpec ReasonColumn(string name, string covers) => new(name, ColType.String, "", ColNullability.Reason, null,
            $"เหตุผลที่ไม่รู้ค่าของ {covers} (ว่างเมื่อรู้ค่า)", $"Why {covers} is unknown (empty when the value is known)", ReasonValues);
    }

    /// <summary>Every table whose columns the dictionary describes: the data tables in file order, then the dictionary itself.</summary>
    public static IReadOnlyList<TableSpec> AllWithDictionary { get; } = [.. All, DictionaryTable];
}
