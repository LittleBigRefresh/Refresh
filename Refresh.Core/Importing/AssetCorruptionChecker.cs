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

public class AssetCorruptionChecker : Importer
{
    private readonly IDateTimeProvider _timeProvider;
    
    public AssetCorruptionChecker(Logger? logger = null, IDateTimeProvider? timeProvider = null) : base(logger)
    {
        timeProvider ??= new SystemDateTimeProvider();
        this._timeProvider = timeProvider;
    }

    public void DeleteCorruptAssetsFromStore(GameDatabaseProvider databaseProvider, IDataStore dataStore)
    {
        ConcurrentBag<string> pathsToProcess = new(dataStore.GetKeysFromStore());
        int deleted = 0;

        this.Info($"Part 1: Gathering and deleting all corrupt assets in store.");

        int taskCount = Environment.ProcessorCount * 2;
        Task[] tasks = new Task[taskCount];
        
        ConcurrentBag<string> deletedNormalAssetHashes = new();
        ConcurrentBag<string> deletedPspAssetHashes = new();
        ConcurrentBag<string> deletedPngAssetHashes = new();

        ConcurrentDictionary<string, string[]> dependentsCache = new();

        // hashes of assets which were already traversed and handled in part 2
        ConcurrentBag<string> traversedHashes = new();

        // entity ID -> entity
        // to not duplicate
        ConcurrentDictionary<int, GameLevel> affectedLevels = new();
        ConcurrentDictionary<ObjectId, GameUser> affectedUsers = new();
        ConcurrentDictionary<int, GamePlaylist> affectedPlaylists = new();
        ConcurrentDictionary<int, GamePhoto> affectedPhotos = new();
        ConcurrentDictionary<ObjectId, GameChallengeScore> affectedScores = new();
        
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
        tasks = new Task[taskCount]; // reset for next part
        
        // Part 2: Traverse non-PSP asset dependents and try to gather all affected entities that way.
        // Don't need to do this for assets from /png.
        this.Info($"Part 2: Looking for affected DB entities for non-PSP assets.");
        
        for (int i = 0; i < taskCount; i++)
        {
            tasks[i] = Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                while (deletedNormalAssetHashes.TryTake(out string? hash))
                {
                    // Part 2.1: Discover levels, photos etc by traversing dependents and checking for all of them
                    List<string> queuedHashes = [hash];
                    List<string> alreadyTraversedHashes = [];

                    while (queuedDependents.Count > 0)
                    {
                        // Dequeue next hash
                        int currentHash = queuedIds[0];
                        queuedHashes.RemoveAt(0);

                        // Have we already traversed it? If so, skip.
                        if (alreadyTraversedHashes.Contains(currentHash))
                        {
                            continue;
                        }

                        // Mark this hash as traversed
                        traversedHashes.Add(currentHash);

                        // Get its dependents
                        dependentsCache.TryGetValue(currentHash, out string[]? dependents);

                        if (dependents == null)
                        {
                            // If not already cached, get from DB and add to cache
                            dependents = database.GetAssetDependents(currentHash).ToArray();
                            dependentsCache[currentHash] = dependents;
                        }

                        // Look for entities which might be using this asset.
                        // Hopefully we don't have to cache these too.
                        foreach (GameLevel level in database.GetLevelsByAssetHash(currentHash).ToArray())
                        {
                            affectedLevels[level.LevelId] = level;
                        }

                        foreach (GameUser user in database.GetUsersByAssetHash(currentHash).ToArray())
                        {
                            affectedUsers[user.UserId] = user;
                        }

                        foreach (GamePlaylist playlist in database.GetPlaylistsByAssetHash(currentHash).ToArray())
                        {
                            affectedPlaylists[playlist.PlaylistId] = playlist;
                        }

                        foreach (GamePhoto photo in database.GetPhotosByAssetHash(currentHash).ToArray())
                        {
                            affectedPhotos[photo.PhotoId] = photo;
                        }

                        foreach (GameChallengeScore score in database.GetChallengeScoresByAssetHash(currentHash).ToArray())
                        {
                            affectedScores[score.ScoreId] = score;
                        }
                    }
                }

                return Task.CompletedTask;
            }, TaskCreationOptions.LongRunning);
        }
        Task.WaitAll(tasks);
        tasks = new Task[taskCount]; // reset for next part

        // Part 3: Do the same but for PSP assets now
        // We're not tracking dependencies for PSP, so no need to traverse dependents here
        for (int i = 0; i < taskCount; i++)
        {
            tasks[i] = Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                while (deletedNormalAssetHashes.TryTake(out string? hash))
                {
                    // Look for entities which might be using this asset.
                    // Hopefully we don't have to cache these too.
                    // No need to look up playlists, challenge scores, and users, because normally
                    // it's impossible to set any of their properties to PSP assets (hopefully).
                    foreach (GameLevel level in database.GetLevelsByAssetHash(hash).ToArray())
                    {
                        affectedLevels[level.LevelId] = level;
                    }

                    // Only look up by image hash, and ignore plan hash, because the plan isn't used in-game at all.
                    // Since it's also not used on the website yet, and it's generally not critical, we don't need to notify the user.
                    foreach (GamePhoto photo in database.GetPhotosByImageHash(hash).ToArray())
                    {
                        affectedPhotos[photo.PhotoId] = photo;
                    }
                }

                return Task.CompletedTask;
            }, TaskCreationOptions.LongRunning);
        }
        Task.WaitAll(tasks);
        tasks = new Task[taskCount]; // reset for next part

        // Part 4: Go through all entities we just discovered, apply edits to them (like resetting the image hashs),
        // and notify their publishers.
        // We have to reset all icons and images here, else the game will spam us; however, missing root levels will only fail to load the level
        // (and missing level dependencies will do various things depending on how they're used; either the level will fail to load, or the asset just won't load
        // if it's a sticker or plan, but outside of icons used in XML markup (which are not included in the level's dependency table anyway), nothing should cause spam).
        // Don't know what missing ghost hashes will do, so just reset them.
        Task.WaitAll([
            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                foreach (GameLevel level in affectedLevels.Values)
                {
                    ConcurrentBag<string> deletedHashes = level.GameVersion == TokenGame.LittleBigPlanetPSP 
                        ? deletedPspAssetHashes
                        : deletedNormalAssetHashes;

                    if (deletedHashes.TryPeek(level.RootResource, out string? _))
                    {
                        if (level.Publisher != null)
                        {
                            database.AddErrorNotification("Level asset corrupt" $"Hi, it appears the main asset of your level '{level.Title}' is corrupt. "
                                + "This means nobody except for you can play the level. Please re-publish the level to fix this issue. We're sorry for the inconvenience.",
                                level.Publisher);
                        }
                        
                    }
                    else if (deletedHashes.TryPeek(level.IconHash, out string? _))
                    {
                        if (level.Publisher != null)
                        {
                            database.AddErrorNotification("Level icon reset" $"Hi, it appears the icon of your level '{level.Title}' is corrupt, so we have reset it. "
                                + "If you want to use the icon, please update your level to use it again. We're sorry for the inconvenience.",
                                level.Publisher);
                        }

                        database.ResetLevelIcon(level, false);
                    }
                    else if (level.Publisher != null)
                    {
                        database.AddErrorNotification("Level dependencies corrupt" $"Hi, it appears at least one asset used in your level '{level.Title}' is corrupt "
                            + "This means the level might or might not load properly for others. Please re-publish the level to fix any issues caused by this. We're sorry for the inconvenience.",
                            level.Publisher);
                    }

                    database.SaveChanges();
                    database.Refresh();
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                foreach (GameUser user in affectedUsers.Values)
                {
                    // Reset any face icon found in our deleted asset list.
                    // No need to notify user probably.
                    database.UpdateUserFaceIcons(user,
                        deletedHashes.TryPeek(user.YayFaceIcon, out string? _) ? "0" : user.YayFaceIcon,
                        deletedHashes.TryPeek(user.MehFaceIcon, out string? _) ? "0" : user.MehFaceIcon,
                        deletedHashes.TryPeek(user.BooFaceIcon, out string? _) ? "0" : user.BooFaceIcon, false);
                    
                    bool resetMainIcon = deletedHashes.TryPeek(user.IconHash, out string? _);
                    bool resetVitaIcon = deletedHashes.TryPeek(user.VitaIconHash, out string? _);
                    bool resetBetaIcon = deletedHashes.TryPeek(user.BetaIconHash, out string? _);

                    if (resetMainIcon)
                    {
                        database.AddErrorNotification("Main avatar reset" $"Hi, it appears your LBP mainline/website profile icon is corrupt, so we have reset it. "
                            + "If you want to use the icon, please update your profile to use it again. We're sorry for the inconvenience.",
                            user);
                    }
                    if (resetVitaIcon)
                    {
                        database.AddErrorNotification("Vita avatar reset" $"Hi, it appears your LBP Vita profile icon is corrupt, so we have reset it. "
                            + "If you want to use the icon, please update your profile to use it again. We're sorry for the inconvenience.",
                            user);
                    }
                    if (resetBetaIcon)
                    {
                        database.AddErrorNotification("Beta avatar reset" $"Hi, it appears your LBP Beta Build profile icon is corrupt, so we have reset it. "
                            + "If you want to use the icon, please update your profile to use it again. We're sorry for the inconvenience.",
                            user);
                    }

                    database.UpdateUserProfileIcons(user,
                        resetMainIcon ? "0" : user.IconHash,
                        resetVitaIcon ? "0" : user.VitaIconHash,
                        resetBetaIcon ? "0" : user.BetaIconHash, false);
                    
                    // Now check the user's planets (we really should move them to their own table already)
                    if (deletedHashes.TryPeek(user.Lbp2PlanetsHash, out string? _))
                    {
                        database.AddErrorNotification("Planet asset corrupt" $"Hi, it appears the main asset of your LBP2 planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            level.Publisher);
                    }
                    else if (deletedHashes.TryPeek(user.Lbp3PlanetsHash, out string? _))
                    {
                        database.AddErrorNotification("Planet asset corrupt" $"Hi, it appears the main asset of your LBP3 planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            level.Publisher);
                    }
                    else if (deletedHashes.TryPeek(user.VitaPlanetsHash, out string? _))
                    {
                        database.AddErrorNotification("Planet asset corrupt" $"Hi, it appears the main asset of your LBP3 planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            level.Publisher);
                    }
                    else if (deletedHashes.TryPeek(user.BetaPlanetsHash, out string? _))
                    {
                        database.AddErrorNotification("Planet asset corrupt" $"Hi, it appears the main asset of your LBP Vita planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            level.Publisher);
                    }
                    // Now it can only be planet decoration dependencies (since they use level assets as root)
                    else
                    {
                        database.AddErrorNotification("Planet dependencies corrupt" $"Hi, it appears that the planet decorations you're using for one of more games is using corrupt assets. "
                            + "This means others might or might not be able to see them. Please re-publish your decorations to fix any potential issues caused by this. We're sorry for the inconvenience.",
                            level.Publisher);
                    }

                    database.SaveChanges();
                    database.Refresh();
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                foreach (GamePlaylist playlist in affectedPlaylists.Values)
                {
                    // Playlists only have an icon, so don't bother looking it up.
                    database.ResetPlaylistIcon(playlist);

                    database.AddErrorNotification("Playlist icon reset" $"Hi, it appears the icon of your playlist '{playlist.Name}' is corrupt, so we have reset it. "
                        + "If you want to use the icon, please update the playlist to use it again. We're sorry for the inconvenience.",
                        user);
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                Dictionary<ObjectId, int> deletedPhotoCountPerUser = [];

                foreach (GamePhoto photo in affectedPlaylists.Values)
                {
                    // For some reason, we're still not storing game and platform of photos,
                    // so we'll have to check both.
                    ConcurrentBag<string> deletedHashes = level.GameVersion == TokenGame.LittleBigPlanetPSP 
                        ? deletedPspAssetHashes
                        : deletedNormalAssetHashes;

                    // At this point, we only have photos with corrupt images, plans are ignored.
                    // If all 3 images are corrupt, delete the photo and notify the user; deleting won't make us lose any info,
                    // since the images were already deleted.
                    bool isLargeImageCorrupt = deletedNormalAssetHashes.TryTake(photo.LargeAssetHash)
                                            || deletedPspAssetHashes.TryTake(photo.LargeAssetHash);

                    bool isMediumImageCorrupt = deletedNormalAssetHashes.TryTake(photo.MediumAssetHash)
                                            || deletedPspAssetHashes.TryTake(photo.MediumAssetHash);

                    bool isSmallImageCorrupt = deletedNormalAssetHashes.TryTake(photo.SmallAssetHash)
                                            || deletedPspAssetHashes.TryTake(photo.SmallAssetHash);

                    if (isLargeImageCorrupt && isMediumImageCorrupt && isSmallImageCorrupt)
                    {
                        // Can't save this photo anymore since every image is corrupt!
                        database.RemovePhoto(photo);
                        photoPublishers.Add(photo.PublisherId, photo.Publisher);
                        deletedPhotoCountPerUser.Add(photo.PublisherId, deletedPhotoCountPerUser.GetValueOrDefault(photo.PublisherId) ?? 0);
                        continue;
                    }

                    // This is potentially lossy, but whatever, won't be too much of an issue.
                    if (!isLargeImageCorrupt)
                    {
                        database.UpdatePhotoImages(photo, photo.LargeAssetHash, photo.LargeAssetHash, photo.LargeAssetHash, false);
                    }
                    else if (!isMediumImageCorrupt)
                    {
                        database.UpdatePhotoImages(photo, photo.MediumAssetHash, photo.MediumAssetHash, photo.MediumAssetHash, false);
                    }
                    else (!isSmallImageCorrupt)
                    {
                        database.UpdatePhotoImages(photo, photo.SmallAssetHash, photo.SmallAssetHash, photo.SmallAssetHash, false);
                    }

                    database.SaveChanges();
                    database.Refresh();
                }

                foreach (KeyValuePair<ObjectId, int> pair in deletedPhotoCountPerUser)
                {
                    database.AddErrorNotification("Photos removed" $"Hi, we have removed {pair.Value} of your photos because their images were corrupt. "
                        + "Please review your published photo list on your profile, and re-publish any missing ones. We're sorry for the inconvenience.",
                        pair.Key);
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                Dictionary<ObjectId, int> deletedScoresPerUser = [];

                // Just delete them and notify their publishers
                foreach (GameChallengeScore score in affectedScores.Values)
                {
                    database.RemoveChallengeScore(score);

                    // This is potentially lossy, but whatever, won't be too much of an issue.
                    if (!isLargeImageCorrupt)
                    {
                        database.UpdatePhotoImages(photo, photo.LargeAssetHash, photo.LargeAssetHash, photo.LargeAssetHash, false);
                    }
                    else if (!isMediumImageCorrupt)
                    {
                        database.UpdatePhotoImages(photo, photo.MediumAssetHash, photo.MediumAssetHash, photo.MediumAssetHash, false);
                    }
                    else (!isSmallImageCorrupt)
                    {
                        database.UpdatePhotoImages(photo, photo.SmallAssetHash, photo.SmallAssetHash, photo.SmallAssetHash, false);
                    }
                }

                foreach (KeyValuePair<ObjectId, int> pair in deletedPhotoCountPerUser)
                {
                    database.AddErrorNotification("Challenge scores removed" $"Hi, we have removed {pair.Value} of your challenge scores because their ghost data was corrupt. "
                        + "We're sorry for the inconvenience.",
                        pair.Key);
                }
            })
        ]);
    }

    
}