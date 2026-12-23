using Bunkum.Core.Storage;
using NotEnoughLogs;
using Refresh.Common.Time;
using Refresh.Database;

namespace Refresh.Workers;

public class WorkContext : IDataContext
{
    public required GameDatabaseContext Database { get; init; }
    public required Logger Logger { get; init; }
    public required IDataStore DataStore { get; init; }
    // TODO use this on more jobs which require current time, so we could easily test them
    public required IDateTimeProvider TimeProvider { get; init; }
}