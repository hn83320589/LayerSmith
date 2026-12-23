namespace LayerSmith.Core.Jobs;

/// <summary>整體進度，0 到 1。</summary>
public readonly record struct JobProgress(double Fraction, string Stage);

/// <summary>
/// 彙整多執行緒的進度。計數與回報在同一個鎖內完成，因此回報值必定單調遞增。
/// </summary>
internal sealed class ProgressTracker(IProgress<JobProgress>? target)
{
    private readonly Lock _lock = new();
    private double _start, _weight, _last = -1;
    private int _done, _total;
    private string _stage = "";

    public void BeginStage(string stage, double weight, int steps)
    {
        lock (_lock)
        {
            _start += _weight;
            (_stage, _weight, _done, _total) = (stage, weight, 0, Math.Max(1, steps));
            Report(_start);
        }
    }

    public void Step()
    {
        lock (_lock)
        {
            _done++;
            Report(_start + _weight * Math.Min(1, (double)_done / _total));
        }
    }

    public void Complete()
    {
        lock (_lock)
        {
            Report(1);
        }
    }

    private void Report(double fraction)
    {
        if (fraction > _last)
        {
            _last = Math.Min(1, fraction);
            target?.Report(new JobProgress(_last, _stage));
        }
    }
}
