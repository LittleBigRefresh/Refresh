using System.Security.Cryptography;
using Refresh.Core.Configuration;
using Refresh.Core.Importing;
using Refresh.Core.Services;
using Refresh.Core.Types.Data;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.Game.Types.Lists;
using RefreshTests.GameServer.Extensions;

namespace RefreshTests.GameServer.Tests.Assets;

public class CorruptAssetRemovalTests : GameServerTest
{
    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public void AssetWithoutHashAsNameGetsSkipped(bool isPSP)
    {
        using TestContext context = this.GetServer();
        ReadOnlySpan<byte> data = "LVLb"u8;
        string hash = BitConverter.ToString(SHA1.HashData(data)).Replace("-", "").ToLower();
        string path = isPSP ? "psp/notHashed" : "notHashed";
        context.Database.AddAssetToDatabase(new()
        {
            AssetHash = hash,
            IsPSP = isPSP,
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
    [TestCase(false)]
    [TestCase(true)]
    public void NotCorruptAssetGetsSkipped(bool isPSP)
    {
        using TestContext context = this.GetServer();
        ReadOnlySpan<byte> data = "LVLb"u8;
        string hash = BitConverter.ToString(SHA1.HashData(data)).Replace("-", "").ToLower();
        string path = isPSP ? "psp/" + hash : hash;
        context.Database.AddAssetToDatabase(new()
        {
            AssetHash = hash,
            IsPSP = isPSP,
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
        string actualHash = BitConverter.ToString(SHA1.HashData(corruptData)).Replace("-", "").ToLower();

        string path = "png/" + expectedHash;

        context.GetDataStore().WriteToStore(path, corruptData);
        AssetCorruptionChecker checker = new(context.Server.Value.Logger);

        checker.DeleteCorruptAssetsFromStore(context.DatabaseProvider, context.GetDataStore());
        context.Database.Refresh();

        // Ensure the asset still exists in store
        Assert.That(context.GetDataStore().ExistsInStore(path), Is.True);
    }
    
    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public void CorruptAssetGetsRemoved(bool isPSP)
    {
        using TestContext context = this.GetServer();
        ReadOnlySpan<byte> realData = "LVLb"u8;
        ReadOnlySpan<byte> corruptData = "LV"u8;

        string expectedHash = BitConverter.ToString(SHA1.HashData(realData)).Replace("-", "").ToLower();
        string actualHash = BitConverter.ToString(SHA1.HashData(corruptData)).Replace("-", "").ToLower();

        string path = isPSP ? "psp/" + expectedHash : expectedHash;
        context.Database.AddAssetToDatabase(new()
        {
            AssetHash = expectedHash,
            IsPSP = isPSP,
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
}