using System.Diagnostics.CodeAnalysis;
using Refresh.Common;
using Refresh.Common.Verification;
using Refresh.Core.Configuration;
using Refresh.Core.Importing;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Playlists;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Workers;
using Refresh.Workers;
using Refresh.Workers.State;

namespace Refresh.Interfaces.Workers.Repeating;

public class UnusedAssetRemoverJob : RepeatingJob
{
    // TODO maybe make these configurable too?
    protected override int Interval => 60_000 * 10; // 10 minutes
    private int PageSize = 100; // 3711
    private UnusedAssetBehaviour Config;

    public UnusedAssetRemoverJob(UnusedAssetBehaviour config) {
        this.Config = config;
    }

    [SuppressMessage("ReSharper.DPA", "DPA0005: Database issues")]
    public override void ExecuteJob(WorkContext context)
    {
        // PART 1 - Schedule assets for deletion
        // Get all hashes from root or psp directory first
        IEnumerable<string> paths = context.DataStore.GetKeysFromStore()
            .Where(h => (h.StartsWith("psp/") && h.Length == 44 && CommonPatterns.Sha1Regex().IsMatch(h[4..]))
                    || (!h.Contains("/") && h.Length == 40 && CommonPatterns.Sha1Regex().IsMatch(h)));
        
        SimplePaginationState? state = (SimplePaginationState?)context.Database.GetJobState(nameof(UnusedAssetRemoverJob), typeof(SimplePaginationState), WorkerClass.Refresh);
        int totalCount = paths.Count();

        // Instead of taking care of all of them at once, we should paginate them using our job state.
        // Reset state if we've reached the end.
        if (state == null || state.Processed >= totalCount)
        {
            state = new();
        }

        // Now filter our hashes so we only have our page
        paths = paths.Skip(state.Processed).Take(this.PageSize);
        int takenCount = paths.Count();

        DateTimeOffset now = context.TimeProvider.Now;
        AssetImporter importer = new(context.Logger, context.TimeProvider);

        int deletedCount = 0;
        int scheduledCount = 0;
        int unscheduledCount = 0;

        context.Logger.LogDebug(RefreshContext.Worker, $"Checking {takenCount}/{totalCount} assets for deletion (pagination offset {state.Processed}).");
        foreach (string path in paths.ToList())
        {
            string hash = path;
            bool isPSP = false;
            if (path.StartsWith("psp/"))
            {
                hash = path[4..];
                isPSP = true;
            }

            GameAsset? asset = context.Database.GetAssetFromHash(hash);
            if (asset == null) // Import manually if missing (TODO move this to a separate job)
            {
                asset = importer.ReadAndVerifyAsset(hash, context.DataStore.GetDataFromStore(path),
                    isPSP ? TokenPlatform.PSP : TokenPlatform.PS3, context.Database); // just default to PS3

                // Corrupt asset can't be used anywhere. This should've been caught beforehand, so don't bother handling this case.
                if (asset == null)
                {
                    context.Logger.LogDebug(RefreshContext.Worker, $"Asset '{path}' couldn't be imported, not checking usage. Skipping.");
                    continue;
                }

                context.Logger.LogDebug(RefreshContext.Worker, $"Manually imported asset '{path}' ({asset.AssetType}).");
                context.Database.AddAssetToDatabase(asset);
            }

            // Don't do anything with this asset if it was just uploaded; the client likely didn't get to uploading the dependent entity yet.
            else if (asset.UploadDate >= now - TimeSpan.FromMinutes(10))
            {
                context.Logger.LogDebug(RefreshContext.Worker, $"Asset '{path}' ({asset.AssetType}) was just uploaded at {asset.UploadDate}, not checking usage. Skipping.");
                continue;
            }

            context.Logger.LogDebug(RefreshContext.Worker, $"Checking asset '{path}' ({asset.AssetType}) for deletion (is PSP asset {isPSP}, uploader {asset!.OriginalUploader}).");

            // TODO These are a lot of DB calls per asset hash; we should either somehow get them with one SQL query (using unions maybe?),
            // or cache them in a GameAssetStatistics table similarly to levels and users, but then we'll have to make sure to
            // update/mark the stats as dirty every time a new entity starts referencing the asset.
            //
            // Incase this asset should be deleted: this check will make sure the asset hasn't become used again
            // after it was scheduled.
            int assetReferenceCount = context.Database.GetAssetsDependingOnAssetCount(hash);
            int challengeScoreReferenceCount = context.Database.GetChallengeScoresDependingOnAssetCount(hash);
            int levelReferenceCount = context.Database.GetLevelsDependingOnAssetCount(hash);
            int levelRevisionReferenceCount = context.Database.GetLevelRevisionsDependingOnAssetCount(hash);
            int photoReferenceCount = context.Database.GetPhotosDependingOnAssetCount(hash);
            int playlistReferenceCount = context.Database.GetPlaylistsDependingOnAssetCount(hash);
            int griefReportReferenceCount = context.Database.GetGriefReportsDependingOnAssetCount(hash);
            int userReferenceCount = context.Database.GetUsersDependingOnAssetCount(hash);
            
            int totalReferenceCount = assetReferenceCount
                + challengeScoreReferenceCount
                + levelReferenceCount
                + levelRevisionReferenceCount
                + photoReferenceCount
                + playlistReferenceCount
                + griefReportReferenceCount
                + userReferenceCount;
            
            context.Logger.LogDebug(RefreshContext.Worker, $"Asset '{path}' ({asset.AssetType}) is referenced by {totalReferenceCount} dependents ({assetReferenceCount} assets, "
                + $"{levelReferenceCount} levels, {levelRevisionReferenceCount} level revisions, {photoReferenceCount} photos, {playlistReferenceCount} playlists, "
                + $"{griefReportReferenceCount} grief reports, {userReferenceCount} users, {challengeScoreReferenceCount} challenge scores).");
            
            if (totalReferenceCount == 0)
            {
                if (asset.ShouldBeDeletedAt != null && asset.ShouldBeDeletedAt <= now)
                {
                    context.Logger.LogWarning(RefreshContext.Worker, $"Asset '{path}' ({asset.AssetType})s deletion was scheduled for now, and it's still unused, so it will now be deleted.");
                    context.DataStore.RemoveFromStore(path);
                    context.Database.RemoveAssetFromDatabase(hash);
                    deletedCount++;
                }
                else if (asset.ShouldBeDeletedAt == null)
                {
                    // TODO allow operator to configure time span
                    // TODO separate time span for plans, since those will be unreferenced if they're only used for the PSN item gifting feature
                    DateTimeOffset deleteAt = now + TimeSpan.FromDays(this.Config.TimeUntilDeletionDays);
                    context.Logger.LogInfo(RefreshContext.Worker, $"Asset '{path}' ({asset.AssetType}) is no longer used, marking for deletion at {deleteAt}.");
                    context.Database.ScheduleAssetForDeletion(asset, deleteAt);
                    scheduledCount++;
                }
            }
            else if (asset.ShouldBeDeletedAt != null)
            {
                context.Logger.LogInfo(RefreshContext.Worker, $"Asset '{path}' ({asset.AssetType}) has {totalReferenceCount} usages again, unscheduling it from deletion.");
                context.Database.ScheduleAssetForDeletion(asset, null);
                unscheduledCount++;
            }
        }
        
        context.Logger.LogInfo(RefreshContext.Worker, $"Checked {takenCount} assets for deletion (scheduled {scheduledCount} for deletion, unscheduled {unscheduledCount}, deleted {deletedCount}).");
    
        state.Processed += this.PageSize;
        context.Database.UpdateOrCreateJobState(nameof(UnusedAssetRemoverJob), state, WorkerClass.Refresh);
    }
}