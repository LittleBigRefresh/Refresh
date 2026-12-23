using System.Security.Cryptography;
using System.Text;
using Bunkum.Core.Storage;
using Refresh.Core.Configuration;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Workers;
using Refresh.Interfaces.Game.Endpoints.DataTypes.Request;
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
    private const string LevelHash = "acddf3f9251c1ddb675ad81ba34ba16135b54aca"; // hash of "LVLb"
    private const string LevelHashB = "c45e7e647095266184bd210d755a820328b494b1"; // hash of "LVLbB"

    private WorkerManager InitWorkerManager(TestContext context, int timeUntilDeletionDays, int jobIntervallMinutes, int assetsPerCycle)
    {
        UnusedAssetBehaviour config = context.Server.Value.GameServerConfig.UnusedAssetBehaviour;
        config.ScheduleForDeletionIfUnused = true;
        config.TimeUntilDeletionDays = timeUntilDeletionDays;
        config.TimeBetweenCyclesMinutes = jobIntervallMinutes;
        config.NumberOfCheckedAssetsPerCycle = assetsPerCycle;

        WorkerManager manager = context.Server.Value.GetWorkerManager();
        manager.AddJob(new UnusedAssetRemoverJob(config));
        return manager;
    }

    private SimplePaginationState RunJob(TestContext context, WorkerManager manager, bool skipToNextInterval = true)
    {
        UnusedAssetBehaviour config = context.Server.Value.GameServerConfig.UnusedAssetBehaviour;

        if (skipToNextInterval)
        {
            context.IncrementTime(config.TimeBetweenCyclesMinutes * 60 * 1000); // minutes -> milliseconds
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
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        string path = isPSP ? "psp/" + IconHash : IconHash;

        // Upload an asset and don't use it
        dataStore.WriteToStore(path, "TEX "u8);
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));

        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHash,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = isPSP,
        });

        context.IncrementTime(1000 * 60 * 10); // Ensure the asset isn't too young to be scheduled

        // Run the job
        context.Database.Refresh();
        this.RunJob(context, manager);

        // Ensure the asset still exists, but was marked for deletion
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedAsset, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt!, Is.EqualTo(context.Time.Now + TimeSpan.FromDays(1)));

        // Fast forward and run the job again
        context.IncrementTime(1000 * 60 * 60 * 24);

        context.Database.Refresh();
        this.RunJob(context, manager);

        // Ensure the asset file and DB entity were both removed
        Assert.That(dataStore.ExistsInStore(path), Is.False);
        Assert.That(dataStore.GetKeysFromStore(), Is.Empty);

        updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedAsset, Is.Null);
    }

    [Test]
    [TestCase("lol")] // unhashed root file
    [TestCase("psp/lol")] // unhashed psp file
    [TestCase($"idk/{IconHash}")] // hashed file in unknown root subdirectory
    [TestCase($"psp/idk/{IconHash}")] // hashed file in unknown psp subdirectory
    public void IgnoresAssetIfNotHashedOrInUnknownDirectory(string path)
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        // Upload an asset and don't use it
        dataStore.WriteToStore(path, "TEX "u8);
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));

        // Run the job
        context.Database.Refresh();
        this.RunJob(context, manager);

        // Ensure the asset still exists, and doesn't exist in DB
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(context.Database.GetAssetFromHash(IconHash), Is.Null);

        // Fast forward and run the job again
        context.IncrementTime(1000 * 60 * 60 * 24);
        this.RunJob(context, manager);

        // Ensure the asset file still exists
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));
        updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(context.Database.GetAssetFromHash(IconHash), Is.Null);
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public void PaginatesThroughAssetsCorrectly(bool keepOneAsset)
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 2); // Only 2 assets per cycle for easier testing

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
                UploadDate = context.Time.Now,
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

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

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
        context.IncrementTime(1000 * 60 * 60 * 24);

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
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        dataStore.WriteToStore(IconHash, "TEX "u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHash,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });
        
        // This way only the second asset will be uploaded less than 10 minutes ago,
        // first asset will be old enough to be checked (and marked for deletion).
        context.IncrementTime(1000 * 60 * 10);

        dataStore.WriteToStore(IconHashB, "TEX B"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHashB,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 5,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        SimplePaginationState state = this.RunJob(context, manager, false);
        Assert.That(state.Processed, Is.EqualTo(2)); // Offset was incremented to 2, since nothing was deleted yet
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(2));

        GameAsset? updatedA = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.UploadDate.AddMinutes(10), Is.EqualTo(context.Time.Now));
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Not.Null); // Was marked, since it's at least 10 minutes old

        GameAsset? updatedB = context.Database.GetAssetFromHash(IconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.UploadDate, Is.EqualTo(context.Time.Now));
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Was not marked, since it's less than 10 minutes old
    }

    [Test]
    public void IgnoresAssetIfUsedByAsset()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        dataStore.WriteToStore(PlanHash, "PLNb"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = PlanHash,
            AssetType = GameAssetType.Plan,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(IconHash, "TEX "u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHash,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(IconHashB, "TEX B"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHashB,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 5,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(IconHashC, "TEX C"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHashC,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 5,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        context.Database.AddOrOverwriteAssetDependencyRelations(PlanHash, [IconHash, IconHashC]);
        context.Database.AddOrOverwriteAssetDependencyRelations(IconHashC, [IconHash, IconHashB]);
        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(4));

        // Ensure Plan was scheduled, since it's the root asset, but all others weren't, since they're dependencies
        GameAsset? updatedPlan = context.Database.GetAssetFromHash(PlanHash);
        Assert.That(updatedPlan, Is.Not.Null);
        Assert.That(updatedPlan!.ShouldBeDeletedAt, Is.Not.Null); // Is marked

        GameAsset? updatedA = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedB = context.Database.GetAssetFromHash(IconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedC = context.Database.GetAssetFromHash(IconHashC);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        // Fast forward and then run job again so plan gets deleted.
        // Second cycle right after is intended to ensure that IconHashC gets scheduled, since nothing depends on it anymore,
        // but IconHash and IconHashC don't get scheduled, since IconHashC also depends on them, not just the plan.
        context.IncrementTime(1000 * 60 * 60 * 24);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(3));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(3));
        Assert.That(context.Database.GetAssetFromHash(PlanHash), Is.Null);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(3));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(3));

        updatedA = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedB = context.Database.GetAssetFromHash(IconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedC = context.Database.GetAssetFromHash(IconHashC);
        Assert.That(updatedC, Is.Not.Null);
        Assert.That(updatedC!.ShouldBeDeletedAt, Is.Not.Null); // Is marked

        // Fast forward and then run job again so icon C gets deleted.
        // Second cycle right after should flag the remaining icons.
        context.IncrementTime(1000 * 60 * 60 * 24);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(2));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(2));
        Assert.That(context.Database.GetAssetFromHash(IconHashC), Is.Null);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(2));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(2));

        updatedA = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Not.Null); // Is marked

        updatedB = context.Database.GetAssetFromHash(IconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Not.Null); // Is marked
    }

    [Test]
    public void IgnoresAssetIfUsedByLevel()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        dataStore.WriteToStore(LevelHash, "LVLb"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = LevelHash,
            AssetType = GameAssetType.Level,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(PlanHash, "PLNb"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = PlanHash,
            AssetType = GameAssetType.Plan,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(IconHash, "TEX "u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHash,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(IconHashB, "TEX B"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHashB,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 5,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        context.Database.AddOrOverwriteAssetDependencyRelations(PlanHash, [IconHashB]);
        context.Database.AddOrOverwriteAssetDependencyRelations(LevelHash, [PlanHash]);
        context.CreateLevelWithRootResource(context.CreateUser(), LevelHash, iconHash: IconHash);

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(4));

        // Direct dependencies are counted (here it's the root level and icon)
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(LevelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(IconHash), Is.EqualTo(1));

        // Transient dependencies aren't counted
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(PlanHash), Is.Zero);
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(IconHashB), Is.Zero);

        // Ensure no assets were marked
        GameAsset? updatedPlan = context.Database.GetAssetFromHash(PlanHash);
        Assert.That(updatedPlan, Is.Not.Null);
        Assert.That(updatedPlan!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedA = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedB = context.Database.GetAssetFromHash(IconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedLevel = context.Database.GetAssetFromHash(LevelHash);
        Assert.That(updatedLevel, Is.Not.Null);
        Assert.That(updatedLevel!.ShouldBeDeletedAt, Is.Null); // Not marked
    }

    [Test]
    public void IgnoresAssetIfUsedByLevelRevision()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        dataStore.WriteToStore(LevelHash, "LVLb"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = LevelHash,
            AssetType = GameAssetType.Level,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(LevelHashB, "LVLbB"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = LevelHashB,
            AssetType = GameAssetType.Level,
            SizeInBytes = 5,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(PlanHash, "PLNb"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = PlanHash,
            AssetType = GameAssetType.Plan,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(IconHash, "TEX "u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHash,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 4,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        dataStore.WriteToStore(IconHashB, "TEX B"u8);
        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = IconHashB,
            AssetType = GameAssetType.Texture,
            SizeInBytes = 5,
            UploadDate = context.Time.Now,
            IsPSP = false,
        });

        context.Database.AddOrOverwriteAssetDependencyRelations(LevelHash, [PlanHash]);
        context.Database.AddOrOverwriteAssetDependencyRelations(LevelHashB, [IconHashB]);

        // Create level and ensure nothing was removed yet. LevelHashB will be scheduled here,
        // ensure it gets unscheduled after the level is updated. This also creates a revision for the old root hash and icon.
        GameLevel level = context.CreateLevelWithRootResource(context.CreateUser(), LevelHash, iconHash: IconHash);

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(5));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(5));

        GameAsset? updatedPlan = context.Database.GetAssetFromHash(PlanHash);
        Assert.That(updatedPlan, Is.Not.Null);
        Assert.That(updatedPlan!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedA = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedB = context.Database.GetAssetFromHash(IconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedLevel = context.Database.GetAssetFromHash(LevelHash);
        Assert.That(updatedLevel, Is.Not.Null);
        Assert.That(updatedLevel!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedLevelB = context.Database.GetAssetFromHash(LevelHashB);
        Assert.That(updatedLevelB, Is.Not.Null);
        Assert.That(updatedLevelB!.ShouldBeDeletedAt, Is.Not.Null); // Is marked (for now)

        // Ensure nothing depends on level hash B yet
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(LevelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(IconHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(LevelHashB), Is.Zero);

        Assert.That(context.Database.GetLevelsDependingOnAssetCount(LevelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(LevelHashB), Is.Zero);

        // This creates a revision for the level with the new root hash and icon hash
        context.Database.UpdateLevel(new GameLevelRequest
        {
            RootResource = LevelHashB,
            IconHash = IconHash, // Same as when initially uploaded
        }, level);
        context.RefreshDatabase();

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(5));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(5));

        // Direct dependencies are counted (here it's the root level and icon)
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(LevelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(IconHash), Is.EqualTo(2)); // Now 2 revisions depend on it
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(LevelHashB), Is.EqualTo(1)); // Now they're all tracked
        
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(LevelHashB), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(LevelHash), Is.Zero);

        // Ensure no assets were marked
        updatedPlan = context.Database.GetAssetFromHash(PlanHash);
        Assert.That(updatedPlan, Is.Not.Null);
        Assert.That(updatedPlan!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedA = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedB = context.Database.GetAssetFromHash(IconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedLevel = context.Database.GetAssetFromHash(LevelHash);
        Assert.That(updatedLevel, Is.Not.Null);
        Assert.That(updatedLevel!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedLevelB = context.Database.GetAssetFromHash(LevelHashB);
        Assert.That(updatedLevelB, Is.Not.Null);
        Assert.That(updatedLevelB!.ShouldBeDeletedAt, Is.Null); // No longer marked, the job hasn't deleted it yet
        Assert.That(dataStore.ExistsInStore(LevelHashB), Is.True);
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