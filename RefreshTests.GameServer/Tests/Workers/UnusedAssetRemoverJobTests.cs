using Bunkum.Core.Storage;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Workers;
using Refresh.Interfaces.Workers.Repeating;
using Refresh.Workers.State;

namespace RefreshTests.GameServer.Tests.Workers;

public class UnusedAssetRemoverJobTests : GameServerTest
{
    private void RunMigrationJob(TestContext context)
    {
        UnusedAssetRemoverJob job = new();
        job.ExecuteJob(context.GetWorkContext());
        context.Database.Refresh();
    }

    [Test]
    public void RemovesNormalAssetIfUnused()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();

        /*
        // Upload both the plan and the non-missing tex
        IDataStore dataStore = context.GetDataStore();
        dataStore.WriteToStore(IconHash, "TEX "u8);
        dataStore.WriteToStore(PlanHash, "PLNb"u8);

        // Manually set to the potentially invalid hashes
        context.Database.UpdateUserFaceIcons(user, yayHash, mehHash, booHash);
        context.Database.Refresh();

        // Migrate
        this.RunMigrationJob(context);

        // Assert that the invalid icons were reset
        GameUser? updatedUser = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(updatedUser, Is.Not.Null);
        Assert.That(updatedUser!.YayFaceHash, Is.EqualTo(isYayValid ? yayHash : "0"));
        Assert.That(updatedUser!.MehFaceHash, Is.EqualTo(isMehValid ? mehHash : "0"));
        Assert.That(updatedUser!.BooFaceHash, Is.EqualTo(isBooValid ? booHash : "0"));
        */
    }

    [Test]
    public void RemovesPspAssetIfUnused()
    {
        
    }

    [Test]
    public void IgnoresAssetIfNotHashed()
    {
        
    }

    [Test]
    public void IgnoresAssetIfInUnknownDirectory()
    {
        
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
}