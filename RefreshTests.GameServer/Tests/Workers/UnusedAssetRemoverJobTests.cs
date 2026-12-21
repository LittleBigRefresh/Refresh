using Bunkum.Core.Storage;
using Refresh.Core.Configuration;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Workers;
using Refresh.Interfaces.Workers.Repeating;
using Refresh.Workers.State;

namespace RefreshTests.GameServer.Tests.Workers;

public class UnusedAssetRemoverJobTests : GameServerTest
{
    private const string IconHash = "9488801db61c5313db3bb15db7d66fd26df7e789"; // hash of "TEX "
    private const string IconHashB = "ce58c583988c5a9f60c00f8145b97a04f4734bb8"; // hash of "TEX B"
    private const string IconHashC = "b84db283f8bfb5647ebb3c3f7a91db40901fe5a0"; // hash of "TEX C"
    private const string PlanHash = "7ea4df0f7f357b33acfcda687ba8fa49a558d345"; // hash of "PLNb"

    private void RunJob(TestContext context)
    {
        UnusedAssetRemoverJob job = new(context.Server.Value.GameServerConfig.UnusedAssetBehaviour);
        job.ExecuteJob(context.GetWorkContext());
        context.Database.Refresh();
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
        this.RunJob(context);

        // Ensure the asset still exists, but was marked for deletion
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedAsset, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt!, Is.EqualTo(context.Time.Now + TimeSpan.FromDays(1)));

        // Fast forward and run the job again
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24;

        context.Database.Refresh();
        this.RunJob(context);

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

        // Upload an asset and don't use it
        dataStore.WriteToStore(path, "TEX "u8);
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore().Length, Is.EqualTo(1));

        // Run the job
        context.Database.Refresh();
        this.RunJob(context);

        // Ensure the asset still exists, but was marked for deletion
        GameAsset? updatedAsset = context.Database.GetAssetFromHash(IconHash);
        Assert.That(updatedAsset, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt, Is.Not.Null);
        Assert.That(updatedAsset!.ShouldBeDeletedAt!, Is.EqualTo(context.Time.Now + TimeSpan.FromDays(1)));

        // Fast forward and run the job again
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24;
        this.RunJob(context);

        // Ensure the asset file still exists
        Assert.That(dataStore.ExistsInStore(path), Is.True);
        Assert.That(dataStore.GetKeysFromStore().Length, Is.EqualTo(1));
    }

    [Test]
    public void PaginatesThroughAssetsCorrectly()
    {
        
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