using System.Security.Cryptography;
using System.Text;
using Refresh.Core.Importing;
using Refresh.Database;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Notifications;
using Refresh.Database.Models.Photos;
using Refresh.Database.Models.Playlists;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;
using Refresh.Interfaces.Game.Types.UserData;

namespace RefreshTests.GameServer.Tests.Assets;

[NonParallelizable]
[TestFixture(true)]
[TestFixture(false)]
public class CorruptAssetRemovalTests : GameServerTest
{
    private readonly bool _isPSP;

    public CorruptAssetRemovalTests(bool isPSP)
    {
        this._isPSP = isPSP;
    }

    private string AddFakeAsset(TestContext context, GameAssetType type, string content, bool isPSP = false, bool corrupt = true)
    {
        ReadOnlySpan<byte> expectedData = new(Encoding.ASCII.GetBytes(content));
        ReadOnlySpan<byte> actualData = new(Encoding.ASCII.GetBytes(corrupt ? content[..1] : content));
        string expectedHash = BitConverter.ToString(SHA1.HashData(expectedData)).Replace("-", "").ToLower();

        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;
        context.GetDataStore().WriteToStore(path, actualData);

        context.Database.AddAssetToDatabase(new GameAsset
        {
            AssetHash = expectedHash,
            AssetType = type,
            SizeInBytes = expectedData.Length,
            UploadDate = context.Time.Now,
            IsPSP = this._isPSP,
        });

        return expectedHash;
    }

    [Test]
    public void AssetWithoutHashAsNameGetsSkipped()
    {
        using TestContext context = this.GetServer();
        ReadOnlySpan<byte> data = "LVLb"u8;
        string hash = BitConverter.ToString(SHA1.HashData(data)).Replace("-", "").ToLower();
        string path = this._isPSP ? "psp/notHashed" : "notHashed";
        context.Database.AddAssetToDatabase(new()
        {
            AssetHash = hash,
            IsPSP = this._isPSP,
            AssetType = GameAssetType.Level,
            AssetFormat = GameAssetFormat.Binary,
            SizeInBytes = 4
        });

        context.GetDataStore().WriteToStore(path, data);
        AssetCorruptionChecker checker = new(context.Server.Value.Logger);

        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset still exists in both store and database
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.True);
        Assert.That(context.Database.GetAssetFromHash(hash), Is.Not.Null);
    }

    [Test]
    public void NotCorruptAssetGetsSkipped()
    {
        using TestContext context = this.GetServer();
        ReadOnlySpan<byte> data = "LVLb"u8;
        string hash = BitConverter.ToString(SHA1.HashData(data)).Replace("-", "").ToLower();
        string path = this._isPSP ? "psp/" + hash : hash;
        context.Database.AddAssetToDatabase(new()
        {
            AssetHash = hash,
            IsPSP = this._isPSP,
            AssetType = GameAssetType.Level,
            AssetFormat = GameAssetFormat.Binary,
            SizeInBytes = 4
        });

        context.GetDataStore().WriteToStore(path, data);
        AssetCorruptionChecker checker = new(context.Server.Value.Logger);

        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset still exists in both store and database
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.True);
        Assert.That(context.Database.GetAssetFromHash(hash), Is.Not.Null);
    }
    
    [Test]
    public void CorruptAssetOutsideTargetDirectoriesGetsSkipped()
    {
        using TestContext context = this.GetServer();
        ReadOnlySpan<byte> realData = "LVLb"u8;
        ReadOnlySpan<byte> corruptData = "LV"u8;

        string expectedHash = BitConverter.ToString(SHA1.HashData(realData)).Replace("-", "").ToLower();

        string path = "png/" + expectedHash;

        context.GetDataStore().WriteToStore(path, corruptData);
        AssetCorruptionChecker checker = new(context.Server.Value.Logger);

        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset still exists in store
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.True);
    }
    
    [Test]
    public void CorruptAssetGetsRemoved()
    {
        using TestContext context = this.GetServer();
        ReadOnlySpan<byte> realData = "LVLb"u8;
        ReadOnlySpan<byte> corruptData = "LV"u8;

        string expectedHash = BitConverter.ToString(SHA1.HashData(realData)).Replace("-", "").ToLower();

        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;
        context.Database.AddAssetToDatabase(new()
        {
            AssetHash = expectedHash,
            IsPSP = this._isPSP,
            AssetType = GameAssetType.Level,
            AssetFormat = GameAssetFormat.Binary,
            SizeInBytes = 4
        });

        context.GetDataStore().WriteToStore(path, corruptData);
        AssetCorruptionChecker checker = new(context.Server.Value.Logger);

        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset no longer exists exists in both store and database
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.False);
        Assert.That(context.Database.GetAssetFromHash(expectedHash), Is.Null);
    }
    
    [Test]
    public void LevelPublisherWithCorruptRootGetsNotified()
    {
        using TestContext context = this.GetServer();
        string expectedHash = this.AddFakeAsset(context, GameAssetType.Level, "LVLb", this._isPSP);
        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;

        GameUser publisher = context.CreateUser();
        GameLevel level = context.CreateLevelWithRootResource(publisher, expectedHash, this._isPSP ? TokenGame.LittleBigPlanetPSP : TokenGame.LittleBigPlanet1);

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset no longer exists exists in both store and database
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.False);
        Assert.That(context.Database.GetAssetFromHash(expectedHash), Is.Null);

        // Ensure the level's root is not reset, and the publisher received a notification
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated!.RootResource, Is.EqualTo(expectedHash));

        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(publisher, 10, 0);
        Assert.That(notifications.Items.Count(), Is.EqualTo(1));
        Assert.That(notifications.Items.First().Title, Is.EqualTo("Level asset corrupt"));
    }
    
    [Test]
    public void LevelPublisherWithCorruptDependencyGetsNotified()
    {
        using TestContext context = this.GetServer();
        string levelHash = this.AddFakeAsset(context, GameAssetType.Level, "LVLb", this._isPSP, false);
        string expectedHash = this.AddFakeAsset(context, GameAssetType.Plan, "PLNb", this._isPSP);
        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;

        context.Database.AddOrOverwriteAssetDependencyRelations(levelHash, [expectedHash]);

        GameUser publisher = context.CreateUser();
        GameLevel level = context.CreateLevelWithRootResource(publisher, levelHash, this._isPSP ? TokenGame.LittleBigPlanetPSP : TokenGame.LittleBigPlanet1);
        AssetCorruptionChecker checker = new(context.Server.Value.Logger);

        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset no longer exists exists in both store and database
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.False);
        Assert.That(context.Database.GetAssetFromHash(expectedHash), Is.Null);

        // Ensure the level's root is not reset, and the publisher received a notification,
        // but only if the level wasn't published in LBP PSP
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated!.RootResource, Is.EqualTo(expectedHash));

        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(publisher, 10, 0);
        if (this._isPSP)
        {
            Assert.That(notifications.Items.Count(), Is.Zero);
        }
        else
        {
            Assert.That(notifications.Items.Count(), Is.EqualTo(1));
            Assert.That(notifications.Items.First().Title, Is.EqualTo("Level dependencies corrupt"));
        }
    }
    
    [Test]
    public void CorruptLevelIconGetsReset()
    {
        using TestContext context = this.GetServer();
        string expectedHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX ", this._isPSP);
        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;

        GameUser publisher = context.CreateUser();
        GameLevel level = context.CreateLevelWithRootResource(publisher, "0", iconHash: expectedHash);

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset no longer exists exists in both store and database
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.False);
        Assert.That(context.Database.GetAssetFromHash(expectedHash), Is.Null);

        // Ensure the level's icon is reset, and the publisher received a notification
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated!.IconHash, Is.EqualTo("0"));

        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(publisher, 10, 0);
        Assert.That(notifications.Items.Count(), Is.EqualTo(1));
        Assert.That(notifications.Items.First().Title, Is.EqualTo("Level icon reset"));
    }
    
    [Test]
    public void CorruptProfileIconsGetReset()
    {
        using TestContext context = this.GetServer();

        string expectedYayHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX yay", this._isPSP);
        string path = this._isPSP ? "psp/" + expectedYayHash : expectedYayHash;

        string expectedMehHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX meh", this._isPSP);
        string mehPath = this._isPSP ? "psp/" + expectedMehHash : expectedMehHash;

        string expectedBooHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX boo", this._isPSP);
        string booPath = this._isPSP ? "psp/" + expectedBooHash : expectedBooHash;

        string expectedMainIconHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX main", this._isPSP);
        string mainIconPath = this._isPSP ? "psp/" + expectedMainIconHash : expectedMainIconHash;

        string expectedVitaIconHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX viter", this._isPSP);
        string vitaIconPath = this._isPSP ? "psp/" + expectedVitaIconHash : expectedVitaIconHash;

        string expectedBetaIconHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX beter", this._isPSP);
        string betaIconPath = this._isPSP ? "psp/" + expectedBetaIconHash : expectedBetaIconHash;

        GameUser user = context.CreateUser();
        context.Database.UpdateUserFaceIcons(user, expectedYayHash, expectedMehHash, expectedBooHash);
        context.Database.UpdateUserData(user, new ApiUpdateUserRequest
        {
            IconHash = expectedMainIconHash,
            VitaIconHash = expectedVitaIconHash,
            BetaIconHash = expectedBetaIconHash,
        });

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure they were all deleted
        List<string> deletedHashes = [expectedYayHash, expectedMehHash, expectedBooHash, expectedMainIconHash, expectedVitaIconHash, expectedBetaIconHash];
        foreach (string deletedHash in deletedHashes)
        {
            Assert.That(context.GetDataStore().ExistsInStore(deletedHash), Is.False);
            Assert.That(context.GetDataStore().ExistsInStore("psp/" + deletedHash), Is.False);
            Assert.That(context.Database.GetAssetFromHash(deletedHash), Is.Null);
        }

        // Ensure all icons were reset, but the user only got notifications for their profile pictures,
        // and this wasn't done if the assets were from LBP PSP.
        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(user, 10, 0);
        GameUser? updated = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(updated, Is.Not.Null);

        if (this._isPSP)
        {
            Assert.That(updated!.YayFaceHash, Is.Not.EqualTo("0"));
            Assert.That(updated!.MehFaceHash, Is.Not.EqualTo("0"));
            Assert.That(updated!.BooFaceHash, Is.Not.EqualTo("0"));
            Assert.That(updated!.IconHash, Is.Not.EqualTo("0"));
            Assert.That(updated!.VitaIconHash, Is.Not.EqualTo("0"));
            Assert.That(updated!.BetaIconHash, Is.Not.EqualTo("0"));

            Assert.That(notifications.Items.Count(), Is.Zero);
        }
        else
        {
            Assert.That(updated!.YayFaceHash, Is.EqualTo("0"));
            Assert.That(updated!.MehFaceHash, Is.EqualTo("0"));
            Assert.That(updated!.BooFaceHash, Is.EqualTo("0"));
            Assert.That(updated!.IconHash, Is.EqualTo("0"));
            Assert.That(updated!.VitaIconHash, Is.EqualTo("0"));
            Assert.That(updated!.BetaIconHash, Is.EqualTo("0"));

            Assert.That(notifications.Items.Count(), Is.EqualTo(3));
            Assert.That(notifications.Items.Count(n => n.Title == "Main avatar reset"), Is.EqualTo(1));
            Assert.That(notifications.Items.Count(n => n.Title == "Vita avatar reset"), Is.EqualTo(1));
            Assert.That(notifications.Items.Count(n => n.Title == "Beta avatar reset"), Is.EqualTo(1));
        }
    }
    
    [Test]
    [TestCase(TokenGame.LittleBigPlanet2)]
    [TestCase(TokenGame.LittleBigPlanet3)]
    [TestCase(TokenGame.LittleBigPlanetVita)]
    [TestCase(TokenGame.BetaBuild)]
    public void UserGetsNotifiedIfPlanetRootIsCorrupt(TokenGame game)
    {
        using TestContext context = this.GetServer();

        string expectedHash = this.AddFakeAsset(context, GameAssetType.Texture, "LVLb balenets 2 real", this._isPSP);
        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;

        GameUser user = context.CreateUser();
        context.Database.UpdateUserData(user, new SerializedUpdateData
        {
            PlanetsHash = expectedHash,
        }, game);

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        Assert.That(context.GetDataStore().ExistsInStore(path), Is.False);
        Assert.That(context.Database.GetAssetFromHash(expectedHash), Is.Null);

        // Ensure the planet wasn't reset, but the user was notified. Also ensure this doesn't happen for LBP PSP assets.
        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(user, 10, 0);
        GameUser? updated = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(updated, Is.Not.Null);

        if (this._isPSP)
        {
            Assert.That(notifications.Items.Count(), Is.Zero);
        }
        else
        {
            Assert.That(notifications.Items.Count(), Is.EqualTo(1));
            Assert.That(notifications.Items.First().Text, Is.EqualTo("Planet asset corrupt"));
        }

        string updatedPlanetsHash = game switch
        {
            TokenGame.LittleBigPlanet2 => updated!.Lbp2PlanetsHash,
            TokenGame.LittleBigPlanet3 => updated!.Lbp3PlanetsHash,
            TokenGame.LittleBigPlanetVita => updated!.VitaPlanetsHash,
            TokenGame.BetaBuild => updated!.BetaPlanetsHash,
            _ => "what",
        };

        Assert.That(updatedPlanetsHash, Is.EqualTo(this._isPSP ? expectedHash : "0"));
    }
    
    [Test]
    [TestCase(TokenGame.LittleBigPlanet2)]
    [TestCase(TokenGame.LittleBigPlanet3)]
    [TestCase(TokenGame.LittleBigPlanetVita)]
    [TestCase(TokenGame.BetaBuild)]
    public void UserGetsNotifiedIfPlanetDependencyIsCorrupt(TokenGame game)
    {
        using TestContext context = this.GetServer();

        string levelHash = this.AddFakeAsset(context, GameAssetType.Texture, "LVLb balenets 3 unreal", this._isPSP, false);
        string expectedHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX epic image lol", this._isPSP);
        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;

        context.Database.AddOrOverwriteAssetDependencyRelations(levelHash, [expectedHash]);

        GameUser user = context.CreateUser();
        context.Database.UpdateUserData(user, new SerializedUpdateData
        {
            PlanetsHash = levelHash,
        }, game);

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure they were all deleted
        List<string> deletedHashes = [levelHash, expectedHash];
        foreach (string deletedHash in deletedHashes)
        {
            Assert.That(context.GetDataStore().ExistsInStore(deletedHash), Is.False);
            Assert.That(context.GetDataStore().ExistsInStore("psp/" + deletedHash), Is.False);
            Assert.That(context.Database.GetAssetFromHash(deletedHash), Is.Null);
        }

        // Ensure the planet wasn't reset, but the user was notified. Also ensure this doesn't happen for LBP PSP assets.
        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(user, 10, 0);
        GameUser? updated = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(updated, Is.Not.Null);

        if (this._isPSP)
        {
            Assert.That(notifications.Items.Count(), Is.Zero);
        }
        else
        {
            Assert.That(notifications.Items.Count(), Is.EqualTo(1));
            Assert.That(notifications.Items.First().Text, Is.EqualTo("Planet dependencies corrupt"));
        }

        string updatedPlanetsHash = game switch
        {
            TokenGame.LittleBigPlanet2 => updated!.Lbp2PlanetsHash,
            TokenGame.LittleBigPlanet3 => updated!.Lbp3PlanetsHash,
            TokenGame.LittleBigPlanetVita => updated!.VitaPlanetsHash,
            TokenGame.BetaBuild => updated!.BetaPlanetsHash,
            _ => "what",
        };

        Assert.That(updatedPlanetsHash, Is.EqualTo(this._isPSP ? expectedHash : "0"));
    }
    
    [Test]
    public void CorruptPlaylistIconGetsReset()
    {
        using TestContext context = this.GetServer();
        string expectedHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX ", this._isPSP);
        string path = this._isPSP ? "psp/" + expectedHash : expectedHash;

        GameUser publisher = context.CreateUser();
        GamePlaylist playlist = context.CreatePlaylist(publisher, iconHash: expectedHash);

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset no longer exists exists in both store and database
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.False);
        Assert.That(context.Database.GetAssetFromHash(expectedHash), Is.Null);

        // Ensure the playlist's icon is reset, and the publisher received a notification.
        // Also ensure this doesn't happen if it's a PSP asset.
        GamePlaylist? updated = context.Database.GetPlaylistById(playlist.PlaylistId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated!.IconHash, Is.EqualTo(this._isPSP ? expectedHash : "0"));

        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(publisher, 10, 0);
        Assert.That(notifications.Items.Count(), Is.EqualTo(1));
        Assert.That(notifications.Items.First().Title, Is.EqualTo("Playlist icon reset"));
    }
    
    [Test]
    [TestCase(true, false, false, false)]
    [TestCase(false, true, false, false)]
    [TestCase(false, false, true, false)]
    [TestCase(false, false, false, true)]
    public void PhotoIsKeptIfNotAllImagesAreCorrupt(bool corruptSmall, bool corruptMedium, bool corruptLarge, bool corruptPlan)
    {
        using TestContext context = this.GetServer();

        string expectedSmallHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX small", this._isPSP, corruptSmall);
        string smallPath = this._isPSP ? "psp/" + expectedSmallHash : expectedSmallHash;

        string expectedMediumHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX medium", this._isPSP, corruptMedium);
        string mediumPath = this._isPSP ? "psp/" + expectedMediumHash : expectedMediumHash;

        string expectedLargeHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX large", this._isPSP, corruptLarge);
        string largePath = this._isPSP ? "psp/" + expectedLargeHash : expectedLargeHash;

        string expectedPlanHash = this.AddFakeAsset(context, GameAssetType.Texture, "PLNb photo", this._isPSP, corruptPlan);
        string planPath = this._isPSP ? "psp/" + expectedPlanHash : expectedPlanHash;

        GameUser publisher = context.CreateUser();
        GamePhoto photo = context.Database.UploadPhoto(new SerializedPhoto
        {
            SmallHash = expectedSmallHash,
            MediumHash = expectedMediumHash,
            LargeHash = expectedLargeHash,
            PlanHash = expectedPlanHash,
        }, [], publisher, null);

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        GamePhoto? updated = context.Database.GetPhotoById(photo.PhotoId);
        Assert.That(updated, Is.Not.Null);

        // Ensure all corrupt ones were deleted
        List<string> deletedHashes = [];
        if (corruptLarge) deletedHashes.Add(expectedLargeHash);
        if (corruptMedium) deletedHashes.Add(expectedMediumHash);
        if (corruptSmall) deletedHashes.Add(expectedSmallHash);
        if (corruptPlan) deletedHashes.Add(expectedPlanHash);

        foreach (string deletedHash in deletedHashes)
        {
            Assert.That(context.GetDataStore().ExistsInStore(deletedHash), Is.False);
            Assert.That(context.GetDataStore().ExistsInStore("psp/" + deletedHash), Is.False);
            Assert.That(context.Database.GetAssetFromHash(deletedHash), Is.Null);
        }

        // Ensure the photo images were replaced depending on which ones were corrupt, and the user wasn't notified.
        if (!corruptLarge)
        {
            Assert.That(updated!.LargeAssetHash, Is.EqualTo(expectedLargeHash));
            Assert.That(updated!.MediumAssetHash, Is.EqualTo(expectedLargeHash));
            Assert.That(updated!.SmallAssetHash, Is.EqualTo(expectedLargeHash));

            // Ensure this asset wasn't deleted
            Assert.That(context.Database.GetAssetFromHash(expectedLargeHash), Is.Not.Null);
            Assert.That(context.GetDataStore().ExistsInStore(largePath), Is.True);
        }
        else if (!corruptMedium)
        {
            Assert.That(updated!.LargeAssetHash, Is.EqualTo(expectedMediumHash));
            Assert.That(updated!.MediumAssetHash, Is.EqualTo(expectedMediumHash));
            Assert.That(updated!.SmallAssetHash, Is.EqualTo(expectedMediumHash));

            // Ensure this asset wasn't deleted
            Assert.That(context.Database.GetAssetFromHash(expectedLargeHash), Is.Not.Null);
            Assert.That(context.GetDataStore().ExistsInStore(largePath), Is.True);
        }
        else if (!corruptSmall)
        {
            Assert.That(updated!.LargeAssetHash, Is.EqualTo(expectedSmallHash));
            Assert.That(updated!.MediumAssetHash, Is.EqualTo(expectedSmallHash));
            Assert.That(updated!.SmallAssetHash, Is.EqualTo(expectedSmallHash));

            // Ensure this asset wasn't deleted
            Assert.That(context.Database.GetAssetFromHash(expectedLargeHash), Is.Not.Null);
            Assert.That(context.GetDataStore().ExistsInStore(largePath), Is.True);
        }
        else
        {
            // Nothing was overwritten
            Assert.That(updated!.LargeAssetHash, Is.EqualTo(expectedLargeHash));
            Assert.That(updated!.MediumAssetHash, Is.EqualTo(expectedMediumHash));
            Assert.That(updated!.SmallAssetHash, Is.EqualTo(expectedSmallHash));
        }

        // Plan isn't touched regardless of whether it's corrupt, but it's deleted.
        // TODO maybe move to own unit test?
        Assert.That(updated!.PlanHash, Is.EqualTo(expectedPlanHash));

        if (corruptPlan)
        {
            Assert.That(context.Database.GetAssetFromHash(expectedPlanHash), Is.Null);
            Assert.That(context.GetDataStore().ExistsInStore(planPath), Is.False);
        }

        // User wasn't notified
        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(publisher, 10, 0);
        Assert.That(notifications.Items.Count(), Is.Zero);
    }
    
    [Test]
    public void PhotoIsDeletedIfAllImagesAreCorrupt()
    {
        using TestContext context = this.GetServer();

        string expectedSmallHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX small", this._isPSP);
        string smallPath = this._isPSP ? "psp/" + expectedSmallHash : expectedSmallHash;

        string expectedMediumHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX medium", this._isPSP);
        string mediumPath = this._isPSP ? "psp/" + expectedMediumHash : expectedMediumHash;

        string expectedLargeHash = this.AddFakeAsset(context, GameAssetType.Texture, "TEX large", this._isPSP);
        string largePath = this._isPSP ? "psp/" + expectedLargeHash : expectedLargeHash;

        string expectedPlanHash = this.AddFakeAsset(context, GameAssetType.Texture, "PLNb photo", this._isPSP, false); // This won't save it
        string planPath = this._isPSP ? "psp/" + expectedPlanHash : expectedPlanHash;

        GameUser publisher = context.CreateUser();
        GamePhoto photo = context.Database.UploadPhoto(new SerializedPhoto
        {
            SmallHash = expectedSmallHash,
            MediumHash = expectedMediumHash,
            LargeHash = expectedLargeHash,
            PlanHash = expectedPlanHash,
        }, [], publisher, null);

        AssetCorruptionChecker checker = new(context.Server.Value.Logger);
        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure they were all deleted
        List<string> deletedHashes = [expectedLargeHash, expectedMediumHash, expectedSmallHash];
        foreach (string deletedHash in deletedHashes)
        {
            Assert.That(context.GetDataStore().ExistsInStore(deletedHash), Is.False);
            Assert.That(context.GetDataStore().ExistsInStore("psp/" + deletedHash), Is.False);
            Assert.That(context.Database.GetAssetFromHash(deletedHash), Is.Null);
        }

        // Ensure the photo was deleted, and the user wasn't notified.
        Assert.That(context.Database.GetPhotoById(photo.PhotoId), Is.Null);

        // User wasn't notified.
        DatabaseList<GameNotification> notifications = context.Database.GetNotificationsByUser(publisher, 10, 0);
        Assert.That(notifications.Items.Count(), Is.Zero);
    }
}