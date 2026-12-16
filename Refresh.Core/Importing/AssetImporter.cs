using System.Collections.Concurrent;
using System.Security.Cryptography;
using MongoDB.Bson;
using Bunkum.Core.Storage;
using JetBrains.Annotations;
using NotEnoughLogs;
using Refresh.Common.Helpers;
using Refresh.Common.Time;
using Refresh.Common.Verification;
using Refresh.Database;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Levels.Challenges;
using Refresh.Database.Models.Photos;
using Refresh.Database.Models.Playlists;
using Refresh.Database.Models.Users;

namespace Refresh.Core.Importing;

public class AssetImporter : Importer
{
    private readonly IDateTimeProvider _timeProvider;
    
    public AssetImporter(Logger? logger = null, IDateTimeProvider? timeProvider = null) : base(logger)
    {
        timeProvider ??= new SystemDateTimeProvider();
        this._timeProvider = timeProvider;
    }

    public void ImportFromDataStore(GameDatabaseProvider databaseProvider, IDataStore dataStore)
    {
        int updatedAssets = 0;
        int newAssets = 0;
        int processed = 0;
        this.Stopwatch.Start();
        
        string[] assetHashes = dataStore.GetKeysFromStore();

        ConcurrentBag<string> hashesToProcess = new(assetHashes);

        int taskCount = Environment.ProcessorCount * 2;
        
        Task[] tasks = new Task[taskCount];
        
        for (int i = 0; i < taskCount; i++)
        {
            tasks[i] = Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                List<GameAsset> assetsToAdd = new(assetHashes.Length / taskCount);
                List<GameAsset> assetsToUpdate = new(assetHashes.Length / taskCount);

                while (hashesToProcess.TryTake(out string? path))
                {
                    bool isPsp = path.StartsWith("psp/");
                    //If the hash has a `/` and it doesnt start with `psp/`, then its an invalid asset
                    if (path.Contains('/') && !isPsp) continue;

                    string hash = isPsp ? path[4..] : path;
            
                    byte[] data = dataStore.GetDataFromStore(path);
            
                    GameAsset? newAsset = this.ReadAndVerifyAsset(hash, data, isPsp ? TokenPlatform.PSP : null, database);
                    if (newAsset == null) continue;

                    GameAsset? oldAsset = database.GetAssetFromHash(hash);

                    if (oldAsset != null)
                    {
                        newAsset.OriginalUploader = oldAsset.OriginalUploader;
                        newAsset.UploadDate = oldAsset.UploadDate;
                        assetsToUpdate.Add(newAsset);
                        Interlocked.Increment(ref updatedAssets);
                    }
                    else
                    {
                        assetsToAdd.Add(newAsset);
                        Interlocked.Increment(ref newAssets);
                    }
                    
                    this.Info($"[{Interlocked.Increment(ref processed)}/{assetHashes.Length}] Processed {newAsset.AssetType} asset {hash} ({AssetSafetyLevelExtensions.FromAssetType(newAsset.AssetType, newAsset.AssetFormat)})");
                }

                database.ChangeTracker.Clear(); // Updating assets will throw otherwise
                database.AddAssetsToDatabase(assetsToAdd);
                database.UpdateAssetsInDatabase(assetsToUpdate);

                database.Dispose();
                return Task.CompletedTask;
            }, TaskCreationOptions.LongRunning);
        }

        Task.WaitAll(tasks);
        
        int hashCount = newAssets + updatedAssets;
        
        this.Info($"Successfully imported {hashCount}/{assetHashes.Length} assets ({newAssets} new, {updatedAssets} updated) into database");
        if (hashCount < assetHashes.Length)
        {
            this.Warn($"{assetHashes.Length - hashCount} assets were not imported");
        }
    }

    public void DeleteCorruptAssetsFromStore(GameDatabaseProvider databaseProvider, IDataStore dataStore)
    {
        ConcurrentBag<string> pathsToProcess = new(dataStore.GetKeysFromStore());
        int deleted = 0;

        // Part 1: gather and delete all corrupt assets, and append their hashes for part 2.
        int taskCount = Environment.ProcessorCount * 2;
        Task[] tasks = new Task[taskCount];
        
        ConcurrentBag<string> deletedNormalAssetHashes = new();
        ConcurrentBag<string> deletedPspAssetHashes = new();
        ConcurrentBag<string> deletedPngAssetHashes = new();

        ConcurrentDictionary<string, string[]> dependentsCache = new();

        // hash referenced by entity -> entity ID
        ConcurrentDictionary<string, int> levelIdCache = new();
        ConcurrentDictionary<string, ObjectId> userIdCache = new();
        ConcurrentDictionary<string, int> playlistIdCache = new();
        ConcurrentDictionary<string, int> photoIdCache = new();
        ConcurrentDictionary<string, ObjectId> scoreIdCache = new();

        // entity ID -> entity, so we don't cache too many duplicate entities above
        ConcurrentDictionary<int, GameLevel> levelCache = new();
        ConcurrentDictionary<ObjectId, GameUser> userCache = new();
        ConcurrentDictionary<int, GamePlaylist> playlistCache = new();
        ConcurrentDictionary<int, GamePhoto> photoCache = new();
        ConcurrentDictionary<ObjectId, GameChallengeScore> scoreCache = new();
        
        for (int i = 0; i < taskCount; i++)
        {
            tasks[i] = Task.Factory.StartNew(() =>
            {
                while (pathsToProcess.TryTake(out string? path))
                {
                    bool isPsp = path.StartsWith("psp/");
                    bool isPng = path.StartsWith("png/");

                    // Skip asset if it has a /, but it's not in /psp or /png
                    if (path.Contains('/') && !isPsp && !isPng)
                    {
                        this.Info($"File '{path}' doesn't seem to be from data store root, /psp, or /png sub-directories, skipping.");
                        continue;
                    }

                    // if the filename isn't actually a hash, skip it, since we're going to use that hash to check the asset.
                    string hash = isPsp ? path[4..] : path;
                    if (!CommonPatterns.Sha1Regex().IsMatch(hash))
                    {
                        this.Info($"Filename '{hash}' from path '{path}' doesn't seem to have a hash as its name, skipping.");
                        continue;
                    }
            
                    byte[] data = dataStore.GetDataFromStore(path);
                    string realHash = HexHelper.BytesToHexString(SHA1.HashData(data));

                    if (realHash == hash)
                    {
                        this.Info($"Filename '{path}' has supposed hash '{path}', but real hash is '{realHash}'! We will delete it.");
                        continue;
                    }

                    this.Info($"Filename '{path}' has supposed hash '{path}', but real hash is '{realHash}'! WE WILL DELETE IT!");
                    dataStore.RemoveFromStore(path);

                    if (isPsp)
                    {
                        deletedPspAssetHashes.Add(hash);
                        this.Info($"Deletion of corrupt PSP asset '{path}' complete! (total deletions: {Interlocked.Increment(ref deleted)})");
                    }
                    else if (isPng)
                    {
                        deletedPngAssetHashes.Add(hash);
                        this.Info($"Deletion of corrupt PNG asset '{path}' complete! (total deletions: {Interlocked.Increment(ref deleted)})");
                    }
                    else
                    {
                        deletedNormalAssetHashes.Add(hash);
                        this.Info($"Deletion of corrupt normal asset '{path}' complete! (total deletions: {Interlocked.Increment(ref deleted)})");
                    }
                }

                return Task.CompletedTask;
            }, TaskCreationOptions.LongRunning);
        }

        Task.WaitAll(tasks);

        // Part 2: Gather all levels, photos, users, and playlists this would affect, so we could notify their publishers
        // that we're about to delete their corrupt assets.
        // Do this by traversing all dependents, and checking whether any of those are used by our DB entities.
        // If the asset in question is a level root hash, tell the user their level won't work.
        // If the asset is a level dependency, tell the user their level might or might not work.
        // If the asset is directly used as an icon or by a photo, reset it, otherwise the game will spam the server.
        // If the asset is used by a challenge score, just reset it and tell the user.
        // If the asset is used by a grief report, then don't do anything, nobody needs to know...?
        
        // TODO
    }
    
    [Pure]
    public GameAsset? ReadAndVerifyAsset(string hash, byte[] data, TokenPlatform? platform, GameDatabaseContext database)
    {
        string checkedHash = HexHelper.BytesToHexString(SHA1.HashData(data));

        if (checkedHash != hash)
        {
            this.Warn($"{hash} is actually hashed as {checkedHash} - this asset is likely corrupt.");
            return null;
        }

        (GameAssetType assetType, GameAssetFormat assetFormat) = this.DetermineAssetType(data, platform);
        
        GameAsset asset = new()
        {
            UploadDate = this._timeProvider.Now,
            OriginalUploader = null,
            AssetHash = hash,
            AssetType = assetType,
            AssetFormat = assetFormat,
            IsPSP = platform == TokenPlatform.PSP,
            SizeInBytes = data.Length,
        };
        
        if (asset.AssetFormat.HasDependencyTree())
        {
            try
            {
                List<string> dependencies = this.ParseAssetDependencies(data);
                database.AddOrOverwriteAssetDependencyRelations(hash, dependencies);
            }
            catch (Exception e)
            {
                this.Warn($"Could not parse dependency tree for {hash}: {e}");
            }
        }

        return asset;
    }

    // See toolkit's source code for this: https://github.com/ennuo/toolkit/blob/15342e1afca2d5ac1de49e207922099e7aacef86/lib/cwlib/src/main/java/cwlib/types/SerializedResource.java#L113
    private List<string> ParseAssetDependencies(byte[] data)
    {
        MemoryStream ms = new(data);
        BEBinaryReader reader = new(ms);
        
        // Skip magic
        ms.Seek(4, SeekOrigin.Begin);
        
        // Read the head revision of the asset 
        uint head = reader.ReadUInt32();
        
        // Dependency lists were only added in revision 0x109, so if we are less than that, then just skip trying to parse out the dependency tree
        if (head < 0x109) 
            return [];

        uint dependencyTableOffset = reader.ReadUInt32();

        ms.Seek(dependencyTableOffset, SeekOrigin.Begin);
        uint dependencyCount = reader.ReadUInt32();

        this.Debug($"Dependency table offset: {dependencyTableOffset}, count: {dependencyCount}");
        
        List<string> dependencies = new((int)dependencyCount);

        Span<byte> hashBuffer = stackalloc byte[20];
        for (int i = 0; i < dependencyCount; i++)
        {
            byte flags = reader.ReadByte();
            if ((flags & 0x1) != 0) // UGC/SHA1
            {
                ms.ReadExactly(hashBuffer);
                dependencies.Add(HexHelper.BytesToHexString(hashBuffer));
            }
            else if ((flags & 0x2) != 0) reader.ReadUInt32(); // Skip GUID
                
            reader.ReadUInt32();
        }

        return dependencies;
    }
}