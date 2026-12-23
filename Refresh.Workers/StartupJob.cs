namespace Refresh.Workers;

public abstract class StartupJob : WorkerJob
{
    public override bool CanExecute(WorkContext context) => this.FirstCycle;
}