using System.Security.Cryptography;
using System.Text;
using Bunkum.Core.Storage;
using Refresh.Core.Configuration;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Levels.Challenges;
using Refresh.Database.Models.Photos;
using Refresh.Database.Models.Playlists;
using Refresh.Database.Models.Reports;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Workers;
using Refresh.Interfaces.Game.Endpoints.DataTypes.Request;
using Refresh.Interfaces.Game.Types.Challenges.LbpHub;
using Refresh.Interfaces.Game.Types.Playlists;
using Refresh.Interfaces.Game.Types.UserData;
using Refresh.Interfaces.Workers.Repeating;
using Refresh.Workers;
using Refresh.Workers.State;

namespace RefreshTests.GameServer.Tests.Workers;

public class UnusedAssetRemoverJobTests : GameServerTest
{
    private const string IconHash = "9488801db61c5313db3bb15db7d66fd26df7e789"; // hash of "TEX "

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

    private string AddFakeAsset(TestContext context, GameAssetType type, string content, bool isPSP = false)
    {
        ReadOnlySpan<byte> assetData = new(Encoding.ASCII.GetBytes(content));
        string assetHash = BitConverter.ToString(SHA1.HashData(assetData)).Replace("-", "").ToLower();

        string path = isPSP ? "psp/" + assetHash : assetHash;
        context.GetDataStore().WriteToStore(path, assetData);

        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = assetHash,
            AssetType = GameAssetType.Texture,
            SizeInBytes = assetData.Length,
            UploadDate = context.Time.Now,
            IsPSP = isPSP,
        });

        return assetHash;
    }

    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public void RemovesAssetIfUnused(bool isPSP)
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        // Upload an asset and don't use it
        string iconHash = AddFakeAsset(context, GameAssetType.Texture, "TEX ", isPSP);
        string path = isPSP ? "psp/" + iconHash : iconHash;
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));

        context.IncrementTime(1000 * 60 * 10); // Ensure the asset isn't too young to be scheduled

        // Run the job
        context.Database.Refresh();
        this.RunJob(context, manager);

        // Ensure the asset still exists, but was marked for deletion
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(iconHash);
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

        updatedAsset = context.Database.GetAssetFromHash(iconHash);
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

        // Upload an asset and don't use it (also don't create a GameAsset for it, since it's not an asset)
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
            // Mix in PSP and non PSP assets, shouldn't matter
            bool isPSP = i % 2 == 0;
            string assetHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX  {i}", isPSP);
            string path = isPSP ? "psp/" + assetHash : assetHash;

            if (i == 0) 
            {
                assetPathToRemove = path;
            }
            if (keepOneAsset && i == 1) 
            {
                assetHashToUse = assetHash;
                assetPathToUse = path;
            }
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

        string iconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX ", false);
        
        // This way only the second asset will be uploaded less than 10 minutes ago,
        // first asset will be old enough to be checked (and marked for deletion).
        context.IncrementTime(1000 * 60 * 10);

        string iconHashB = AddFakeAsset(context, GameAssetType.Texture, $"TEX B", false);

        SimplePaginationState state = this.RunJob(context, manager, false);
        Assert.That(state.Processed, Is.EqualTo(2)); // Offset was incremented to 2, since nothing was deleted yet
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(2));

        GameAsset? updatedA = context.Database.GetAssetFromHash(iconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.UploadDate.AddMinutes(10), Is.EqualTo(context.Time.Now));
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Not.Null); // Was marked, since it's at least 10 minutes old

        GameAsset? updatedB = context.Database.GetAssetFromHash(iconHashB);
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

        string planHash = AddFakeAsset(context, GameAssetType.Texture, $"PLNb", false);
        string iconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX ", false);
        string iconHashB = AddFakeAsset(context, GameAssetType.Texture, $"TEX B", false);
        string iconHashC = AddFakeAsset(context, GameAssetType.Texture, $"TEX C", false);

        context.Database.AddOrOverwriteAssetDependencyRelations(planHash, [iconHash, iconHashC]);
        context.Database.AddOrOverwriteAssetDependencyRelations(iconHashC, [iconHash, iconHashB]);
        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(4));

        // Ensure Plan was scheduled, since it's the root asset, but all others weren't, since they're dependencies
        GameAsset? updatedPlan = context.Database.GetAssetFromHash(planHash);
        Assert.That(updatedPlan, Is.Not.Null);
        Assert.That(updatedPlan!.ShouldBeDeletedAt, Is.Not.Null); // Is marked

        GameAsset? updatedA = context.Database.GetAssetFromHash(iconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedB = context.Database.GetAssetFromHash(iconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        GameAsset? updatedC = context.Database.GetAssetFromHash(iconHashC);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        // Fast forward and then run job again so plan gets deleted.
        // Second cycle right after is intended to ensure that iconHashC gets scheduled, since nothing depends on it anymore,
        // but iconHash and iconHashC don't get scheduled, since iconHashC also depends on them, not just the plan.
        context.IncrementTime(1000 * 60 * 60 * 24);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(3));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(3));
        Assert.That(context.Database.GetAssetFromHash(planHash), Is.Null);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(3));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(3));

        updatedA = context.Database.GetAssetFromHash(iconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedB = context.Database.GetAssetFromHash(iconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Null); // Not marked

        updatedC = context.Database.GetAssetFromHash(iconHashC);
        Assert.That(updatedC, Is.Not.Null);
        Assert.That(updatedC!.ShouldBeDeletedAt, Is.Not.Null); // Is marked

        // Fast forward and then run job again so icon C gets deleted.
        // Second cycle right after should flag the remaining icons.
        context.IncrementTime(1000 * 60 * 60 * 24);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(2));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(2));
        Assert.That(context.Database.GetAssetFromHash(iconHashC), Is.Null);

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(2));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(2));

        updatedA = context.Database.GetAssetFromHash(iconHash);
        Assert.That(updatedA, Is.Not.Null);
        Assert.That(updatedA!.ShouldBeDeletedAt, Is.Not.Null); // Is marked

        updatedB = context.Database.GetAssetFromHash(iconHashB);
        Assert.That(updatedB, Is.Not.Null);
        Assert.That(updatedB!.ShouldBeDeletedAt, Is.Not.Null); // Is marked
    }

    [Test]
    public void IgnoresAssetIfUsedByLevel()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        string levelHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb", false);
        string planHash = AddFakeAsset(context, GameAssetType.Texture, $"PLNb", false);
        string iconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX ", false);
        string iconHashB = AddFakeAsset(context, GameAssetType.Texture, $"TEX B", false);

        context.Database.AddOrOverwriteAssetDependencyRelations(planHash, [iconHashB]);
        context.Database.AddOrOverwriteAssetDependencyRelations(levelHash, [planHash]);
        context.CreateLevelWithRootResource(context.CreateUser(), levelHash, iconHash: iconHash);

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(4));

        // Direct dependencies are counted (here it's the root level and icon)
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(levelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(iconHash), Is.EqualTo(1));

        // Transient dependencies aren't counted
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(planHash), Is.Zero);
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(iconHashB), Is.Zero);

        // Ensure no assets were marked
        List<string> unscheduledHashes = [planHash, iconHash, iconHashB, levelHash];
        foreach (string hash in unscheduledHashes)
        {
            GameAsset? updatedAsset = context.Database.GetAssetFromHash(hash);
            Assert.That(updatedAsset, Is.Not.Null);
            Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked
        }
    }

    [Test]
    public void IgnoresAssetIfUsedByLevelRevision()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 10);

        string levelHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb", false);
        string levelHashB = AddFakeAsset(context, GameAssetType.Texture, $"LVLbB", false);
        string planHash = AddFakeAsset(context, GameAssetType.Texture, $"PLNb", false);
        string iconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX ", false);
        string iconHashB = AddFakeAsset(context, GameAssetType.Texture, $"TEX B", false);

        context.Database.AddOrOverwriteAssetDependencyRelations(levelHash, [planHash]);
        context.Database.AddOrOverwriteAssetDependencyRelations(levelHashB, [iconHashB]);

        // Create level and ensure nothing was removed yet. levelHashB will be scheduled here,
        // ensure it gets unscheduled after the level is updated. This also creates a revision for the old root hash and icon.
        GameLevel level = context.CreateLevelWithRootResource(context.CreateUser(), levelHash, iconHash: iconHash);

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(5));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(5));

        List<string> unscheduledHashes = [planHash, iconHash, iconHashB, levelHash];
        foreach (string hash in unscheduledHashes)
        {
            GameAsset? updatedAsset = context.Database.GetAssetFromHash(hash);
            Assert.That(updatedAsset, Is.Not.Null);
            Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked
        }

        // Ensure level hash B is marked for now (but will be unmarked later, since then it'll be used again)
        List<string> scheduledHashes = [levelHashB];
        foreach (string hash in scheduledHashes)
        {
            GameAsset? updatedAsset = context.Database.GetAssetFromHash(hash);
            Assert.That(updatedAsset, Is.Not.Null);
            Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Not.Null); // Is marked
        }

        // Ensure nothing depends on level hash B yet
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(levelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(iconHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(levelHashB), Is.Zero);

        Assert.That(context.Database.GetLevelsDependingOnAssetCount(levelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(levelHashB), Is.Zero);

        // This creates a revision for the level with the new root hash and icon hash
        context.Database.UpdateLevel(new GameLevelRequest
        {
            RootResource = levelHashB,
            IconHash = iconHash, // Same as when initially uploaded
        }, level);
        context.RefreshDatabase();

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(5));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(5));

        // Direct dependencies are counted (here it's the root level and icon)
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(levelHash), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(iconHash), Is.EqualTo(2)); // Now 2 revisions depend on it
        Assert.That(context.Database.GetLevelRevisionsDependingOnAssetCount(levelHashB), Is.EqualTo(1)); // Now they're all tracked
        
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(levelHashB), Is.EqualTo(1));
        Assert.That(context.Database.GetLevelsDependingOnAssetCount(levelHash), Is.Zero);

        // Ensure levelHashB is now also no longer marked
        unscheduledHashes = [planHash, iconHash, iconHashB, levelHash, levelHashB];
        foreach (string hash in unscheduledHashes)
        {
            GameAsset? updatedAsset = context.Database.GetAssetFromHash(hash);
            Assert.That(updatedAsset, Is.Not.Null);
            Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked
        }
    }

    [Test]
    public void IgnoresAssetIfUsedByUser()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 20);

        string yayHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX yay", false);
        string mehHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX meh", false);
        string booHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX boo", false);

        string mainIconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX main", false);
        string vitaIconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX viter", false);
        string betaIconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX beter", false);

        string lbp2PlanetHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb 2", false);
        string lbp3PlanetHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb 3", false);
        string vitaPlanetHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb viter", false);
        string betaPlanetHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb beter", false);

        GameUser user = context.CreateUser();
        context.Database.UpdateUserData(user, new SerializedUpdateData
        {
            YayFaceHash = yayHash,
            MehFaceHash = mehHash,
            BooFaceHash = booHash,

            IconHash = mainIconHash,
            PlanetsHash = lbp2PlanetHash,
        }, TokenGame.LittleBigPlanet2);

        context.Database.UpdateUserData(user, new SerializedUpdateData
        {
            PlanetsHash = lbp3PlanetHash,
        }, TokenGame.LittleBigPlanet3);

        context.Database.UpdateUserData(user, new SerializedUpdateData
        {
            IconHash = vitaIconHash,
            PlanetsHash = vitaPlanetHash,
        }, TokenGame.LittleBigPlanetVita);

        context.Database.UpdateUserData(user, new SerializedUpdateData
        {
            IconHash = betaIconHash,
            PlanetsHash = betaPlanetHash,
        }, TokenGame.BetaBuild);

        // Ensure all these assets are used and won't be marked for deletion
        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(10));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(10));

        List<string> unscheduledHashes = [yayHash, mehHash, booHash, mainIconHash, vitaIconHash, betaIconHash, lbp2PlanetHash, lbp3PlanetHash, vitaPlanetHash, betaPlanetHash];
        foreach (string hash in unscheduledHashes)
        {
            GameAsset? updatedAsset = context.Database.GetAssetFromHash(hash);
            Assert.That(updatedAsset, Is.Not.Null);
            Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked
            Assert.That(context.Database.GetUsersDependingOnAssetCount(hash), Is.EqualTo(1));
        }
    }

    [Test]
    public void IgnoresAssetIfUsedByPlaylist()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 20);

        string iconHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX ", false);

        GamePlaylist playlist = context.CreatePlaylist(context.CreateUser());
        context.Database.UpdatePlaylist(playlist, new SerializedLbp1Playlist
        {
            Icon = iconHash
        });

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(1));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));

        // Ensure the icon wasn't marked
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(iconHash);
        Assert.That(updatedAsset, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked
        Assert.That(context.Database.GetPlaylistsDependingOnAssetCount(iconHash), Is.EqualTo(1));
    }

    [Test]
    public void IgnoresAssetIfUsedByPhoto()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 20);

        string smallHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX small", false);
        string mediumHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX medium", false);
        string largeHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX large", false);
        string planHash = AddFakeAsset(context, GameAssetType.Texture, $"PLNb photo", false);

        GamePhoto photo = context.Database.UploadPhoto(new SerializedPhoto
        {
            SmallHash = smallHash,
            MediumHash = mediumHash,
            LargeHash = largeHash,
            PlanHash = planHash,
        }, [], context.CreateUser(), null);

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(4));

        // Ensure the images and the plan weren't scheduled
        List<string> unscheduledHashes = [smallHash, mediumHash, largeHash, planHash];
        foreach (string hash in unscheduledHashes)
        {
            GameAsset? updatedAsset = context.Database.GetAssetFromHash(hash);
            Assert.That(updatedAsset, Is.Not.Null);
            Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked
            Assert.That(context.Database.GetPhotosDependingOnAssetCount(hash), Is.EqualTo(1));
        }
    }

    [Test]
    public void IgnoresAssetIfUsedByGriefReport()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 20);

        string initialLevelHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb the original        level", false);
        string initialPlanHash = AddFakeAsset(context, GameAssetType.Texture, $"PLNb original dependency", false);

        string currentLevelHash = AddFakeAsset(context, GameAssetType.Texture, $"LVLb look at my mess", false);
        string currentPlanHash = AddFakeAsset(context, GameAssetType.Texture, $"PLNb changed dependency", false);

        string photoHash = AddFakeAsset(context, GameAssetType.Texture, $"TEX photo", false);
        string songStateHash = AddFakeAsset(context, GameAssetType.Texture, $"MATT useless", false);

        GameGriefReport report = new()
        {
            InitialStateHash = initialLevelHash,
            GriefStateHash = currentLevelHash,
            PhotoAssetHash = photoHash,
            Reporter = context.CreateUser()
        };
        context.Database.CreateReport(report);

        context.Database.AddOrOverwriteAssetDependencyRelations(initialLevelHash, [initialPlanHash]);
        context.Database.AddOrOverwriteAssetDependencyRelations(currentLevelHash, [currentPlanHash]);

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(4));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(4));

        // Ensure the levels, their dependencies, and the screenshot weren't scheduled, but the song state was,
        // since we don't track it.
        List<string> unscheduledHashes = [initialLevelHash, currentLevelHash, initialPlanHash, currentPlanHash, photoHash];
        List<string> directDependentHashes = [initialLevelHash, currentLevelHash, photoHash];
        foreach (string hash in unscheduledHashes)
        {
            GameAsset? updatedAsset = context.Database.GetAssetFromHash(hash);
            Assert.That(updatedAsset, Is.Not.Null);
            Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked

            if (directDependentHashes.Contains(hash))
            {
                Assert.That(context.Database.GetGriefReportsDependingOnAssetCount(hash), Is.EqualTo(1));
                Assert.That(context.Database.GetAssetsDependingOnAssetCount(hash), Is.Zero);
            }
            else
            {
                Assert.That(context.Database.GetGriefReportsDependingOnAssetCount(hash), Is.Zero);
                Assert.That(context.Database.GetAssetsDependingOnAssetCount(hash), Is.EqualTo(1));
            }
        }

        GameAsset? updatedSongState = context.Database.GetAssetFromHash(songStateHash);
        Assert.That(updatedSongState, Is.Not.Null);
        Assert.That(updatedSongState!.ShouldBeDeletedAt, Is.Not.Null); // Is marked
        Assert.That(context.Database.GetGriefReportsDependingOnAssetCount(songStateHash), Is.Zero);
    }

    [Test]
    public void IgnoresAssetIfUsedByChallengeScore()
    {
        using TestContext context = this.GetServer();
        IDataStore dataStore = context.GetDataStore();
        WorkerManager manager = this.InitWorkerManager(context, 1, 1, 20);

        GameChallenge challenge = context.Database.CreateChallenge(new SerializedChallenge
        {
            Name = "epic name",
            StartCheckpointUid = 1,
            FinishCheckpointUid = 2,
            Criteria = [new() {Type = 2}],
            ExpiresAt = context.Time.Now.AddDays(1234).ToUnixTimeMilliseconds(),
        }, context.CreateLevel(context.CreateUser()), context.CreateUser());

        string ghostHash = AddFakeAsset(context, GameAssetType.ChallengeGhost, $"<ghost>legit</ghost>", false);

        GameChallengeScore score = context.Database.CreateChallengeScore(new SerializedChallengeAttempt
        {
            Score = 1225,
            GhostHash = ghostHash
        }, challenge, context.CreateUser(), 24);

        context.IncrementTime(1000 * 60 * 10); // Ensure the assets aren't too young to be scheduled

        SimplePaginationState state = this.RunJob(context, manager);
        Assert.That(state.Processed, Is.EqualTo(1));
        Assert.That(dataStore.GetKeysFromStore(), Has.Length.EqualTo(1));

        // Ensure the icon wasn't marked
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(ghostHash);
        Assert.That(updatedAsset, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Null); // Not marked
        Assert.That(context.Database.GetChallengeScoresDependingOnAssetCount(ghostHash), Is.EqualTo(1));
    }
}