using Refresh.Database.Models.Assets;

namespace Refresh.Core.Configuration;

public class UnusedAssetBehaviour
{
    public UnusedAssetBehaviour() {}

    public bool ScheduleForDeletionIfUnused { get; set; } = false;
    public int TimeUntilDeletionDays { get; set; } = 7;
    // TODO separate time span for plans? Since they will be unreferenced if used as PSN item gifts.
}