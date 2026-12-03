namespace Sptb.CvHost;

/// <summary>How a CV run ended (T15 item 5).</summary>
public enum CvRunOutcomeKind
{
    /// <summary>Exit code 0 and a <c>completed</c> message.</summary>
    Completed,

    /// <summary>Exit code 2: the run was cancelled and the part done is readable (<see cref="CvRunResult.FramesDone"/>).</summary>
    Cancelled,

    /// <summary>Exit code 1: the CV reported a failure (<see cref="CvRunResult.FailureCode"/>).</summary>
    Failed,

    /// <summary>Exit code 64: wrong command or settings.</summary>
    UsageError,

    /// <summary>No valid message for longer than the stall timeout; the host killed the whole process tree.</summary>
    Stalled,

    /// <summary>Cancel was requested but the process did not stop within the grace time; the host killed the whole process tree. The result folder is not trustworthy.</summary>
    CancelTimedOut,

    /// <summary>The process ended in a way the contract does not allow (unknown exit code, exit 0 without <c>completed</c>, or it was killed from outside).</summary>
    Crashed,
}

/// <summary>The final state of one CV run.</summary>
public sealed record CvRunResult
{
    /// <summary>How it ended.</summary>
    public required CvRunOutcomeKind Kind { get; init; }

    /// <summary>The process exit code, or null when the process never ran.</summary>
    public int? ExitCode { get; init; }

    /// <summary>The CV <c>failed</c> code (cv-io-v1 §4) or a host code (<c>no_terminal_message</c>, <c>stalled</c>, <c>cancel_timeout</c>, <c>exit_code</c>).</summary>
    public string? FailureCode { get; init; }

    /// <summary>English text for logs.</summary>
    public string? Message { get; init; }

    /// <summary>Frames the CV reports as done (completed or cancelled); null when it did not say.</summary>
    public long? FramesDone { get; init; }

    /// <summary>The CV says the run can continue with <c>--resume</c>; null when nobody can tell (the process was killed: the CV decides at the next start).</summary>
    public bool? Resumable { get; init; }

    /// <summary>The result folder (<c>--out</c>).</summary>
    public required string OutDir { get; init; }

    /// <summary>The stderr log (outside <see cref="OutDir"/>).</summary>
    public required string StderrLogPath { get; init; }

    /// <summary>The <c>started</c> message, when there was one.</summary>
    public CvStarted? Started { get; init; }

    /// <summary>Warnings the CV sent (for example <c>provider_fallback</c>).</summary>
    public IReadOnlyList<CvWarning> Warnings { get; init; } = [];

    /// <summary>How many stdout lines were not valid messages.</summary>
    public int ProtocolErrorCount { get; init; }

    /// <summary>The first few of them.</summary>
    public IReadOnlyList<CvProtocolError> ProtocolErrors { get; init; } = [];

    /// <summary>True when <see cref="Kind"/> allows an import (completed, or cancelled: only the frames done).</summary>
    public bool IsImportable => Kind is CvRunOutcomeKind.Completed or CvRunOutcomeKind.Cancelled;
}
