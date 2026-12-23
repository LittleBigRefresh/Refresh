using System.Security.Cryptography;
using System.Text;
using Bunkum.Core.Storage;
using Refresh.Core.Configuration;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Workers;
using Refresh.Interfaces.Workers.Repeating;
using Refresh.Workers;
using Refresh.Workers.State;

namespace RefreshTests.GameServer.Tests.Workers;

public class UnusedAssetRemoverJobTests : GameServerTest
{
    private const string IconHash = "9488801db61c5313db3bb15db7d66fd26df7e789"; // hash of "TEX "
    private const string IconHashB = "ce58c583988c5a9f60c00f8145b97a04f4734bb8"; // hash of "TEX B"
    private const string IconHashC = "b84db283f8bfb5647ebb3c3f7a91db40901fe5a0"; // hash of "TEX C"
    private const string PlanHash = "7ea4df0f7f357b33acfcda687ba8fa49a558d345"; // hash of "PLNb"

    private WorkerManager InitWorkerManager(TestContext context)
    {
        WorkerManager manager = new(context.Server.Value.Logger, context.GetDataStore(), context.DatabaseProvider, context.Time);
        manager.AddJob(new UnusedAssetRemoverJob(context.Server.Value.GameServerConfig.UnusedAssetBehaviour));
        return manager;
    }

    private SimplePaginationState RunJob(TestContext context, WorkerManager manager, bool skipToNextInterval = true)
    {
        if (skipToNextInterval)
        {
            context.Time.TimestampMilliseconds += 1000 * 60;
        }
        manager.RunWorkCycle();
        context.RefreshDatabase();

        object? stateObj = context.Database.GetJobState(nameof(UnusedAssetRemoverJob), typeof(SimplePaginationState), WorkerClass.Refresh);
        Assert.That(stateObj, Is.Not.Null);
        Assert.That(stateObj!, Is.TypeOf(typeof(SimplePaginationState)));
        return (SimplePaginationState)stateObj;
    }

    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public void RemovesAssetIfUnused(bool isPSP)
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        UnusedAssetBehaviour config = context.Server.Value.GameServerConfig.UnusedAssetBehaviour;
        config.TimeUntilDeletionDays = 1;
        config.ScheduleForDeletionIfUnused = true;

        WorkerManager manager = this.InitWorkerManager(context);
        string path = isPSP ? "psp/" + IconHash : IconHash;

        // Upload an asset and don't use it
        dataStore.WriteToStore(path, "TEX "u8);
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore().Length, Is.EqualTo(1));

        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHash,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 4,
            IsPSP = isPSP,
        });

        // Run the job
        context.Database.Refresh();
        this.RunJob(context, manager);

        // Ensure the asset still exists, but was marked for deletion
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedAsset, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt!, Is.EqualTo(context.Time.Now + TimeSpan.FromDays(1)));

        // Fast forward and run the job again
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24;

        context.Database.Refresh();
        this.RunJob(context, manager);

        // Ensure the asset file and DB entity were both removed
        Assert.That(dataStore.ExistsInStore(path), Is.False);
        Assert.That(dataStore.GetKeysFromStore().Length, Is.Zero);

        updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedAsset, Is.Null);
    }

    [Test]
    [TestCase("lol")]
    [TestCase("psp/lol")]
    [TestCase($"idk/{IconHash}")]
    [TestCase($"psp/idk/{IconHash}")]
    public void IgnoresAssetIfNotHashedOrInUnknownDirectory(string path)
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        UnusedAssetBehaviour config = context.Server.Value.GameServerConfig.UnusedAssetBehaviour;
        config.TimeUntilDeletionDays = 1;
        config.ScheduleForDeletionIfUnused = true;

        WorkerManager manager = this.InitWorkerManager(context);

        // Upload an asset and don't use it
        dataStore.WriteToStore(path, "TEX "u8);
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore().Length, Is.EqualTo(1));

        // Run the job
        context.Database.Refresh();
        this.RunJob(context, manager);

        // Ensure the asset still exists, but was marked for deletion
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedAsset, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt!, Is.EqualTo(context.Time.Now + TimeSpan.FromDays(1)));

        // Fast forward and run the job again
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24;
        this.RunJob(context, manager);

        // Ensure the asset file still exists
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore().Length, Is.EqualTo(1));
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public void PaginatesThroughAssetsCorrectly(bool keepOneAsset)
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        UnusedAssetBehaviour config = context.Server.Value.GameServerConfig.UnusedAssetBehaviour;
        config.TimeUntilDeletionDays = 1;
        config.NumberOfCheckedAssetsPerCycle = 2;
        config.TimeBetweenCyclesMinutes = 1;
        config.ScheduleForDeletionIfUnused = true;

        WorkerManager manager = this.InitWorkerManager(context);
        string assetPathToRemove = "";
        string assetPathToUse = "";
        string assetHashToUse = "";

        // Upload 6 assets so we'd have 3 cycles to scan all
        for (int i = 0; i < 6; i++)
        {
            ReadOnlySpan<byte> assetData = new(Encoding.ASCII.GetBytes($"TEX  {i}"));
            string assetHash = BitConverter.ToString(SHA1.HashData(assetData)).Replace("-", "").ToLower();

            // Mix in PSP and non PSP assets, shouldn't matter
            bool isPSP = i % 2 == 0;
            string path = isPSP ? "psp/" + assetHash : assetHash;
            dataStore.WriteToStore(path, assetData);

            if (i == 0) 
            {
                assetPathToRemove = path;
            }
            if (keepOneAsset && i == 1) 
            {
                assetHashToUse = assetHash;
                assetPathToUse = path;
            }

            context.Database.AddAssetToDatabase(new GameAsset
            {
                AssetHash = assetHash,
                AssetType = GameAssetType.Texture,
                SizeInBytes = 6,
                IsPSP = isPSP,
            });
        }

        // Ensure one of the assets won't get deleted later, to test pagination after all assets are deleted
        // vs after all but a few are deleted.
        if (keepOneAsset)
        {
            GameUser user = context.CreateUser();
            context.Database.UpdateUserFaceIcons(user, assetHashToUse, "0", "0");
            context.RefreshDatabase();
        }

        // Run a few times and then check state
        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(2));

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(6));

        // Ensure it now wraps back to 2
        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(2));

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));

        // Remove one, and ensure it still wraps back correctly
        Assert.That(dataStore.RemoveFromStore(assetPathToRemove), Is.True);
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(5));

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(5)); // Doesn't increment to 6

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(2)); // Back to 2 again

        // Fast forward, and then ensure all remaining assets get deleted, without breaking pagination.
        // Ensure the one asset we
        // Since our offset is already 2, we'll first delete asset #3 and #4, then only #5 since it's the last one,
        // then we'll wrap back to assets #1 and #2, and then we'll no longer have any assets left, so offset should be 0 after one more cycle.
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24;

        // Reset offset to 0
        context.Database.UpdateOrCreateJobState(nameof(UnusedAssetRemoverJob), new SimplePaginationState
        {
            Processed = 0
        }, WorkerClass.Refresh);

        if (keepOneAsset)
        {
            // Our asset to keep gets ignored, because it's #1, therefore it'll be the second one in the list.
            // Ensure this causes offset to get incremented, and asset count to not decrement by 2 in the first cycle.
            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.EqualTo(1));
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(4));

            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.EqualTo(1));
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(2));

            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.EqualTo(1));
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));

            // Offset wraps back since the end of the list was reached last time, but gets incremented to 1 again,
            // since the one used asset doesn't get deleted.
            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.EqualTo(1));
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));
            Assert.That(dataStore.ExistsInStore(assetPathToUse), Is.True);
        }
        else
        {
            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.Zero);
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(3));

            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.Zero);
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));

            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.Zero);
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.Zero);

            // No more assets left, next run won't change state
            state = this.RunJob(context, manager);
            Assert.That(state.Processed, Is.Zero);
            Assert.That(dataStore.GetKeysFromStore(), Has.Length.Zero);
        }
    }

    [Test]
    public void IgnoresAssetIfTooNew()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByAsset()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByLevel()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByLevelRevision()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByUser()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByPlaylist()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByPhoto()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByGriefReport()
    {
        
    }

    [Test]
    public void IgnoresAssetIfUsedByChallengeScore()
    {
        
    }

    [Test]
    public void IgnoresUnusedAssetsIfConfigNotEnabled()
    {
        
    }
}