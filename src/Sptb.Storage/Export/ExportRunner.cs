namespace Sptb.Storage.Export;

/// <summary>Counts rows and reports progress about every few thousand rows; tells the writer when it is time to look at the cancellation token.</summary>
internal sealed class ExportProgressSink
{
    private readonly IProgress<ExportProgress>? _progress;
    private long _total;
    private long _done;
    private int _sinceTick;

    public ExportProgressSink(IProgress<ExportProgress>? progress) => _progress = progress;

    public void SetTotal(long total) => _total = total;

    public void Report(string stage, string? table) => _progress?.Report(new ExportProgress(stage, table, _done, _total));

    /// <summary>One row was written. True once every <paramref name="tick"/> rows (the caller then checks for cancellation); the progress is reported at the same moment.</summary>
    public bool RowDone(string table, int tick)
    {
        _done++;
        if (++_sinceTick < tick) return false;
        _sinceTick = 0;
        _progress?.Report(new ExportProgress("tables", table, _done, _total));
        return true;
    }
}
