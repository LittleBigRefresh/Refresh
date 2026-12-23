using Refresh.Common.Time;

namespace Refresh.Workers;

public abstract class RepeatingJob : WorkerJob
{
    /// <summary>
    /// How often to perform work, in milliseconds
    /// </summary>
    protected abstract int Interval { get; }

    private long _lastExecute = 0;

    public override bool CanExecute(WorkContext context)
    {
        long now = context.TimeProvider.TimestampMilliseconds;
        if(now - _lastExecute < this.Interval) return false;
                
        this._lastExecute = now;
        return true;
    }
}