using Bunkum.Core.Storage;
using NotEnoughLogs;
using Refresh.Common;
using Refresh.Common.Time;
using Refresh.Database;
using Refresh.Database.Models.Workers;
using Refresh.Workers.State;

namespace Refresh.Workers;

public class WorkerManager
{
    private readonly Logger _logger;
    private readonly IDataStore _dataStore;
    private readonly GameDatabaseProvider _databaseProvider;
    private readonly IDateTimeProvider _timeProvider;

    private readonly int _workerId;
    
    private Thread? _thread = null;
    private bool _threadShouldRun = false;

    private long _lastContactUpdate = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private readonly List<WorkerJob> _jobs = [];

    public WorkerManager(Logger logger, IDataStore dataStore, GameDatabaseProvider databaseProvider, IDateTimeProvider timeProvider)
    {
        this._dataStore = dataStore;
        this._databaseProvider = databaseProvider;
        this._logger = logger;
        this._timeProvider = timeProvider;
        
        using GameDatabaseContext context = this._databaseProvider.GetContext();
        this._workerId = context.CreateWorker();
        context.Dispose();
    }

    public void AddJob<TJob>() where TJob : WorkerJob, new()
    {
        TJob job = new();
        this.AddJob(job);
    }
    public void AddJob(WorkerJob job)
    {
        this._jobs.Add(job);
        this._logger.LogTrace(RefreshContext.Worker, $"Added job {job.GetType().Name} to worker.");
    }

    public void RunWorkCycle()
    {
        using GameDatabaseContext database = this._databaseProvider.GetContext();
        WorkContext context = new()
        {
            Database = database,
            Logger = this._logger,
            DataStore = this._dataStore,
            TimeProvider = this._timeProvider,
        };
        
        foreach (WorkerJob job in this._jobs)
        {
            // Ensure CanExecute() only gets called once per cycle, incase calling it changes what it'll return next time
            // (e.g. RepeatingJob updating last execution timestamp whenever it's called).
            // If it depends on job's state, call it after loading state, otherwise do it immediately.
            
            IJobStoresState? jobWithState = job as IJobStoresState;
            if (jobWithState != null)
            {
                if (!jobWithState.CanExecuteDependsOnState && !job.CanExecute(context))
                {
                    this._logger.LogTrace(RefreshContext.Worker, $"First con FAIL for {job.GetType().Name}");
                    continue;
                }

                object? jobState = context.Database.GetJobState(jobWithState.JobId, jobWithState.JobStateType, jobWithState.JobClass);
                jobState ??= Activator.CreateInstance(jobWithState.JobStateType);

                jobWithState.JobState = jobState!;

                if (jobWithState.CanExecuteDependsOnState && !job.CanExecute(context))
                {
                    this._logger.LogTrace(RefreshContext.Worker, $"Second con FAIL for {job.GetType().Name}");
                    continue;
                }
            }
            else if (!job.CanExecute(context))
            {
                this._logger.LogTrace(RefreshContext.Worker, $"Third con FAIL for {job.GetType().Name}");
                continue;
            }
            
            this._logger.LogTrace(RefreshContext.Worker, $"Running work cycle for {job.GetType().Name}");
            
            try
            {
                job.ExecuteJob(context);
                job.FirstCycle = false;
            }
            catch(Exception e)
            {
                this._logger.LogError(RefreshContext.Worker, $"Unhandled exception while running work cycle for {job.GetType().Name}: {e}");
            }

            if (jobWithState != null)
                context.Database.UpdateOrCreateJobState(jobWithState.JobId, jobWithState.JobState, jobWithState.JobClass);
        }
        
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now - this._lastContactUpdate < 5000)
            return;

        this._lastContactUpdate = now;
        bool updated = context.Database.MarkWorkerContacted(this._workerId);

        if (!updated)
        {
            this._logger.LogInfo(RefreshContext.Worker, "Worker is shutting down as we've been replaced.");
            this.Stop(false);
        }
    }

    public void RemoveUnusedJobStates()
    {
        using GameDatabaseContext database = this._databaseProvider.GetContext();
        string[] jobsFromWorkerManager = this._jobs.Select(j => j.GetType().Name).ToArray();
        string[] jobsFromDatabase = database.GetAllJobIds(WorkerClass.Refresh).ToArray();
        
        foreach (string jobId in jobsFromDatabase)
        {
            if (!jobsFromWorkerManager.Any(j => j == jobId))
            {
                this._logger.LogInfo(RefreshContext.Worker, $"Removing job state for {jobId} because it doesn't exist in RefreshWorkerManager (likely from a newer/different Refresh build).");
                database.RemoveJobState(jobId, false);
            }
        }
        database.SaveChanges();
    }

    public void Start()
    {
        this._logger.LogDebug(RefreshContext.Startup, "Starting the worker thread");
        this._threadShouldRun = true;
        Thread thread = new(() =>
        {
            this.RemoveUnusedJobStates();

            while (this._threadShouldRun)
            {
                try
                {
                    Thread.Sleep(500);
                    this.RunWorkCycle();
                }
                catch(Exception e)
                {
                    this._logger.LogCritical(RefreshContext.Worker, "Critical exception while running work cycle: " + e);
                    this._logger.LogCritical(RefreshContext.Startup, "Waiting for 1 second before trying to run another cycle.");
                    Thread.Sleep(1000);
                }
            }
        });
        
        thread.Start();

        this._thread = thread;
    }
    
    public void Stop(bool join = true)
    {
        if (this._thread == null) return;
        this._logger.LogDebug(RefreshContext.Worker, "Stopping the worker thread");
        
        this._threadShouldRun = false;
        if(join)
            this._thread.Join();
    }

    public void WaitForExit()
    {
        while(this._thread == null)
            Thread.Sleep(20);

        this._thread.Join();
    }
}