using Bunkum.Core.Storage;
using NotEnoughLogs;
using Refresh.Common.Time;
using Refresh.Database;
using Refresh.Interfaces.Workers.Migrations;
using Refresh.Interfaces.Workers.Repeating;
using Refresh.Workers;

namespace Refresh.Interfaces.Workers;

public static class RefreshWorkerManager
{
    public static WorkerManager Create(Logger logger, IDataStore dataStore, GameDatabaseProvider databaseProvider, IDateTimeProvider timeProvider)
    {
        WorkerManager manager = new(logger, dataStore, databaseProvider, timeProvider);
        
        manager.AddJob<PunishmentExpiryJob>();
        manager.AddJob<CleanupExpiredObjectsJob>();
        manager.AddJob<CoolLevelsJob>();
        manager.AddJob<RequestStatisticSubmitJob>();
        manager.AddJob<ObjectStatisticsJob>();
        manager.AddJob<UnusedAssetRemoverJob>();
        
        manager.AddJob<BackfillRevisionMigration>();
        manager.AddJob<EnsureDeletedUsersDeletedMigration>();
        manager.AddJob<BackfillLevelAttributesMigration>();
        manager.AddJob<BackfillReviewLabelsMigration>();
        manager.AddJob<ClampPlayerLimitsMigration>();
        manager.AddJob<BackfillModdedPlanetFlagsMigration>();
        manager.AddJob<CorrectWebsitePinProgressPlatformMigration>();
        manager.AddJob<CalculateScoreRanksMigration>();
        manager.AddJob<MoveSubjectsOutOfGamePhotosMigration>();
        manager.AddJob<MovePlayersOutOfLevelScoresMigration>();
        manager.AddJob<CorrectLevelModdedStatusMigration>();
        manager.AddJob<ResetInvalidFaceIconsMigration>();

        return manager;
    }
}