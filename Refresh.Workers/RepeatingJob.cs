using Refresh.Common.Time;

namespace Refresh.Workers;

public abstract class RepeatingJob : WorkerJob
{
    /// <summary>
    /// How often to perform work, in milliseconds
    /// </summary>
    protected abstract int Interval { get; }

    protected IDateTimeProvider TimeProvider { get; set; } = null!;
    private long _lastExecute = 0;

    public void Initialize(IDateTimeProvider provider)
    {
        this.TimeProvider = provider;
    }

    public override bool CanExecute()
    {
        long now = this.TimeProvider.Now.ToUnixTimeMilliseconds();
        if(now - _lastExecute < this.Interval) return false;
                
        this._lastExecute = now;
        return true;
    }
}