using System.Diagnostics.CodeAnalysis;

namespace Sptb.CvHost;

/// <summary>Stable error codes of the CV host (the UI maps a code to its own TH/EN resource text, MASTER §3 invariant 9).</summary>
public static class CvHostErrorCodes
{
    /// <summary>No Python interpreter was found (see <see cref="CvPythonLocator"/>).</summary>
    public const string PythonNotFound = "CV-PYTHON-NOT-FOUND";

    /// <summary>The request is wrong (relative path, unreadable config, missing video).</summary>
    public const string BadRequest = "CV-BAD-REQUEST";

    /// <summary>The CV process could not be started or could not be placed in its Job Object.</summary>
    public const string StartFailed = "CV-START-FAILED";

    /// <summary>A file system error (I/O or access denied) in the host itself, for example while the import reads the run folder or the project file.</summary>
    public const string Io = "CV-HOST-IO";

    /// <summary>A value in the typed CV config cannot be written (not finite, frame range outside the video, relative path, and so on).</summary>
    public const string BadConfig = "CV-BAD-CONFIG";

    /// <summary>The video has a variable frame rate (VFR); the CV only accepts constant frame rate (cv-io-v1 §3), so the app refuses before writing a config.</summary>
    public const string VfrNotSupported = "CV-VFR-NOT-SUPPORTED";
}

/// <summary>A failure of the CV host before the CV process was running. Carries a <see cref="Code"/> (<see cref="CvHostErrorCodes"/>).</summary>
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every host exception must carry a code; a code-less constructor would defeat that.")]
public sealed class CvHostException : Exception
{
    /// <summary>Creates the exception.</summary>
    public CvHostException(string code, string message, Exception? inner = null)
        : base($"{code}: {message}", inner)
    {
        Code = code;
    }

    /// <summary>Stable error code.</summary>
    public string Code { get; }
}

/// <summary>
/// Thai and English text for the codes the user has to act on, as plain constants for the Desktop resource files (like <c>StorageErrorText</c>).
/// Covers the host codes and the <c>code</c> values a CV <c>failed</c> message can carry (cv-io-v1 §4).
/// </summary>
public static class CvHostErrorText
{
    /// <summary>Thai text for <paramref name="code"/>, or null when the code has no user text here.</summary>
    public static string? Thai(string code) => code switch
    {
        CvHostErrorCodes.PythonNotFound => "ไม่พบ Python สำหรับตัววิเคราะห์ภาพ (CV) กรุณาตั้งค่าตัวแปร SPTB_CV_PYTHON ให้ชี้ไปที่ python.exe หรือติดตั้งตัว CV ตามคู่มือ",
        CvHostErrorCodes.BadRequest => "ค่าที่ส่งให้ตัว CV ไม่ถูกต้อง (ที่อยู่ไฟล์ต้องเป็นแบบเต็ม และไฟล์วิดีโอต้องมีอยู่จริง)",
        CvHostErrorCodes.StartFailed => "เริ่มโปรเซส CV ไม่สำเร็จ",
        CvHostErrorCodes.Io => "อ่านหรือเขียนไฟล์ไม่สำเร็จ (ไฟล์ถูกใช้งานอยู่ ไม่มีสิทธิ์ หรือดิสก์มีปัญหา) ไม่ได้นำผลเข้าโปรเจกต์",
        CvHostErrorCodes.BadConfig => "ค่าตั้งของงาน CV ไม่ถูกต้อง (เช่น ช่วงเฟรมอยู่นอกวิดีโอ หรือค่าตัวเลขใช้ไม่ได้) ยังไม่ได้เริ่มงาน",
        CvHostErrorCodes.VfrNotSupported => "วิดีโอนี้เฟรมเรตไม่คงที่ (VFR) จึงรัน CV ไม่ได้ ต้องแปลงเป็นเฟรมเรตคงที่ (CFR) ก่อน ยังไม่ได้เริ่มงาน",
        "usage" => "ค่าตั้งของงาน CV ไม่ถูกต้อง",
        "model_hash_mismatch" => "ไฟล์โมเดลไม่ตรงกับที่ลงทะเบียนไว้ (hash ไม่ตรง)",
        "decode_error" => "อ่านวิดีโอไม่ได้ระหว่างวิเคราะห์ (เฟรมเสีย)",
        "frame_count_mismatch" => "จำนวนเฟรมที่ถอดรหัสได้ไม่ตรงกับดัชนีเฟรม ไม่นำผลมาใช้",
        "vfr_not_supported" => "วิดีโอนี้เฟรมเรตไม่คงที่ (VFR) ตัว CV ยังไม่รองรับ",
        "rotated_video_not_supported" => "วิดีโอนี้มีการหมุนภาพ ตัว CV ยังไม่รองรับ",
        "resume_mismatch" => "ทำต่อไม่ได้ เพราะวิดีโอ ค่าตั้ง หรืออุปกรณ์ไม่ตรงกับรอบเดิม",
        "internal" => "ตัว CV ผิดพลาดภายใน ดูรายละเอียดในไฟล์ log",
        _ => null,
    };

    /// <summary>English text for <paramref name="code"/>, or null when the code has no user text here.</summary>
    public static string? English(string code) => code switch
    {
        CvHostErrorCodes.PythonNotFound => "No Python interpreter was found for the CV analyser. Set the SPTB_CV_PYTHON environment variable to a python.exe or install the CV runtime as described in the guide.",
        CvHostErrorCodes.BadRequest => "The CV request is invalid (paths must be absolute and the video file must exist).",
        CvHostErrorCodes.StartFailed => "The CV process could not be started.",
        CvHostErrorCodes.Io => "A file could not be read or written (in use, access denied or a disk problem); the result was not imported into the project.",
        CvHostErrorCodes.BadConfig => "A CV run setting is invalid (for example a frame range outside the video, or an unusable number). The run was not started.",
        CvHostErrorCodes.VfrNotSupported => "This video has a variable frame rate (VFR), so CV cannot run on it; convert it to a constant frame rate (CFR) first. The run was not started.",
        "usage" => "The CV run settings are invalid.",
        "model_hash_mismatch" => "A model file does not match the registered hash.",
        "decode_error" => "The video could not be decoded during the analysis (damaged frame).",
        "frame_count_mismatch" => "The number of decoded frames differs from the frame index; the result is not used.",
        "vfr_not_supported" => "This video has a variable frame rate (VFR), which the CV analyser does not support yet.",
        "rotated_video_not_supported" => "This video carries a rotation, which the CV analyser does not support yet.",
        "resume_mismatch" => "The run cannot be resumed: the video, settings or device differ from the earlier run.",
        "internal" => "The CV analyser failed internally. See the log file for details.",
        _ => null,
    };
}
