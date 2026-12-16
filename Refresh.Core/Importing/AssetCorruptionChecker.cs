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
    public AssetCorruptionChecker(Logger? logger = null) : base(logger)
    {

    }

    public void DeleteCorruptAssetsFromStore(GameDatabaseProvider databaseProvider, IDataStore dataStore)
    {
        ConcurrentBag<string> pathsToProcess = new(dataStore.GetKeysFromStore());
        int deleted = 0;

        int taskCount = Environment.ProcessorCount * 2;
        Task[] tasks = new Task[taskCount];
        
        ConcurrentBag<string> deletedNormalAssetHashes = new();
        ConcurrentBag<string> deletedPspAssetHashes = new();

        // TODO should we also cache asset hash -> levels, users, etc?
        ConcurrentDictionary<string, string[]> dependentsCache = new();

        ConcurrentDictionary<int, GameLevel> affectedLevels = new();
        ConcurrentDictionary<ObjectId, GameUser> affectedUsers = new();
        ConcurrentDictionary<int, GamePlaylist> affectedPlaylists = new();
        ConcurrentDictionary<int, GamePhoto> affectedPhotos = new();
        ConcurrentDictionary<ObjectId, GameChallengeScore> affectedScores = new();

        this.Info($"Part 1: Gathering and deleting all corrupt assets in store.");
        
        for (int i = 0; i < taskCount; i++)
        {
            tasks[i] = Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                while (pathsToProcess.TryTake(out string? path) && path != null)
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
                    string hash = (isPsp || isPng) ? path[4..] : path;
                    if (!CommonPatterns.Sha1Regex().IsMatch(hash))
                    {
                        this.Info($"Filename '{hash}' from path '{path}' doesn't seem to have a hash as its name, skipping.");
                        continue;
                    }
            
                    byte[] data = dataStore.GetDataFromStore(path);
                    string realHash = HexHelper.BytesToHexString(SHA1.HashData(data));

                    if (realHash == hash)
                    {
                        this.Info($"Filename '{hash}' has a matching hash with '{path}', it is not corrupt. Skipping.");
                        continue;
                    }

                    GameUser? uploader = isPng ? null : database.GetAssetFromHash(hash)?.OriginalUploader;

                    this.Info($"Filename '{path}' has supposed hash '{path}', but real hash is '{realHash}'! WE WILL DELETE IT!");
                    dataStore.RemoveFromStore(path);

                    // Only do stuff with this asset's matching GameAsset if the file is not from /png,
                    // because the filenames of /png files are the hashes of the image assets they were converted from.
                    // Looking up in DB would get us the original asset's GameAsset, but we don't know whether the original asset is corrupt or not.
                    // Additionally, since the original asset can only be in root or in /psp, it'll be scanned anyway.
                    if (!isPng)
                    {
                        this.Info($"Deleting file '{path}'s GameAsset entry (if there is one).");
                        database.RemoveAssetByHash(hash);

                        if (uploader != null)
                        {
                            // TODO optimize by moving recalculation to after the first part?
                            this.Info($"Recalculating filesize quota usage of '{path}' uploader {uploader}.");
                            database.RecalculateFilesizeQuotaForUser(uploader);
                        }
                    }

                    if (isPsp)
                    {
                        deletedPspAssetHashes.Add(hash);
                        this.Info($"Deletion of corrupt PSP asset '{path}' complete! (total deletions: {Interlocked.Increment(ref deleted)})");
                    }
                    else if (isPng)
                    {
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

        this.Info($"We've found and deleted {deleted} corrupt assets in total, moving on.");
        
        // Part 2: Traverse non-PSP asset dependents and try to gather all affected entities that way.
        // Don't need to do this for assets from /png.
        this.Info($"Part 2: Looking for DB entities depending on assets we've just deleted from datastore root.");
        
        for (int i = 0; i < taskCount; i++)
        {
            tasks[i] = Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                while (deletedNormalAssetHashes.TryTake(out string? hash) && hash != null)
                {
                    // Part 2.1: Discover levels, photos etc by traversing dependents and checking for all of them
                    List<string> queuedHashes = [hash];
                    List<string> alreadyTraversedHashes = [];

                    while (queuedHashes.Count > 0)
                    {
                        // Dequeue next hash
                        string currentHash = queuedHashes[0];
                        queuedHashes.RemoveAt(0);

                        // Have we already traversed it? If so, skip.
                        if (alreadyTraversedHashes.Contains(currentHash))
                        {
                            this.Debug($"Asset '{currentHash}' was already traversed, skipping.");
                            continue;
                        }

                        this.Debug($"Traversing asset '{currentHash}'...");

                        // Mark this hash as traversed
                        alreadyTraversedHashes.Add(currentHash);

                        // Get its dependents
                        dependentsCache.TryGetValue(currentHash, out string[]? dependents);

                        if (dependents == null)
                        {
                            // If not already cached, get from DB and add to cache
                            dependents = database.GetAssetDependents(currentHash).ToArray();
                            dependentsCache[currentHash] = dependents;

                            this.Info($"Fetched asset '{currentHash}'s {dependents.Length} dependents from DB.");
                        }
                        else
                        {
                            this.Debug($"Fetched asset '{currentHash}'s {dependents.Length} dependents from in-memory cache.");
                        }

                        // Look for entities which might be using this asset.
                        // Hopefully we don't have to cache these too.
                        foreach (GameLevel level in database.GetLevelsByAssetHash(currentHash).ToArray())
                        {
                            this.Info($"Level {level} directly depends on asset '{currentHash}', adding to list.");
                            affectedLevels[level.LevelId] = level;
                        }

                        foreach (GameUser user in database.GetUsersByAssetHash(currentHash).ToArray())
                        {
                            this.Info($"User {user} directly depends on asset '{currentHash}', adding to list.");
                            affectedUsers[user.UserId] = user;
                        }

                        foreach (GamePlaylist playlist in database.GetPlaylistsByAssetHash(currentHash).ToArray())
                        {
                            this.Info($"Playlist {playlist.PlaylistId} directly depends on asset '{currentHash}', adding to list.");
                            affectedPlaylists[playlist.PlaylistId] = playlist;
                        }

                        // Only look up by image hash, and ignore plan hash, because the plan isn't used in-game at all.
                        // Since it's also not used on the website yet, and it's generally not critical, we don't need to notify the user.
                        foreach (GamePhoto photo in database.GetPhotosByImageHash(currentHash).ToArray())
                        {
                            this.Info($"Photo {photo.PhotoId} directly depends on asset '{currentHash}', adding to list.");
                            affectedPhotos[photo.PhotoId] = photo;
                        }

                        foreach (GameChallengeScore score in database.GetChallengeScoresByAssetHash(currentHash).ToArray())
                        {
                            this.Info($"Challenge score {score.ScoreId} directly depends on asset '{currentHash}', adding to list.");
                            affectedScores[score.ScoreId] = score;
                        }

                        this.Info($"Finished handling asset '{currentHash}'.");
                    }
                }

                return Task.CompletedTask;
            }, TaskCreationOptions.LongRunning);
        }
        Task.WaitAll(tasks);
        tasks = new Task[taskCount]; // reset for next part

        this.Info($"Part 3: Looking for DB entities depending on assets we've just deleted from datastore /psp directory.");

        // Part 3: Do the same but for PSP assets now
        // We're not tracking dependencies for PSP, so no need to traverse dependents here
        for (int i = 0; i < taskCount; i++)
        {
            tasks[i] = Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                while (deletedNormalAssetHashes.TryTake(out string? hash) && hash != null)
                {
                    // No need to look up playlists, challenge scores, and users,
                    // it's impossible to set any of their properties to PSP assets.
                    foreach (GameLevel level in database.GetLevelsByAssetHash(hash).ToArray())
                    {
                        this.Info($"Level {level} directly depends on asset '{hash}', adding to list.");
                        affectedLevels[level.LevelId] = level;
                    }

                    foreach (GamePhoto photo in database.GetPhotosByImageHash(hash).ToArray())
                    {
                        this.Info($"Photo {photo.PhotoId} directly depends on asset '{hash}', adding to list.");
                        affectedPhotos[photo.PhotoId] = photo;
                    }
                }

                return Task.CompletedTask;
            }, TaskCreationOptions.LongRunning);
        }
        Task.WaitAll(tasks);
        tasks = new Task[taskCount]; // reset for next part

        this.Info($"Found {affectedLevels.Count} levels, {affectedUsers.Count} users, {affectedPlaylists} playlists, {affectedPhotos} photos,"
            + $" and {affectedScores} challenge scores which depend on corrupt assets.");

        this.Info($"Part 4: Handling DB entities which depend on our deleted assets.");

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
                    
                    if (deletedHashes.Contains(level.IconHash))
                    {
                        this.Info($"Level {level}'s icon asset was corrupt, resetting icon and notifying '{level.PublisherUserId}'.");

                        if (level.PublisherUserId != null)
                        {
                            database.AddErrorNotification("Level icon reset", $"Hi, it appears the icon of your level '{level.Title}' is corrupt, so we have reset it. "
                                + "If you want to use the icon, please update your level to use it again. We're sorry for the inconvenience.",
                                level.PublisherUserId.Value);
                        }

                        database.ResetLevelIcon(level);
                    }

                    if (deletedHashes.Contains(level.RootResource))
                    {
                        // TODO maybe we should include the publisher GameUsers after all, just for the log messages.
                        this.Info($"Level {level}'s root asset was corrupt, notifying '{level.PublisherUserId}'.");

                        if (level.PublisherUserId != null)
                        {
                            database.AddErrorNotification("Level asset corrupt", $"Hi, it appears the main asset of your level '{level.Title}' is corrupt. "
                                + "This means nobody except for you can play the level. Please re-publish the level to fix this issue. We're sorry for the inconvenience.",
                                level.PublisherUserId.Value);
                        }
                        
                    }
                    else if (!deletedHashes.Contains(level.IconHash) && level.PublisherUserId != null)
                    {
                        this.Info($"Level {level} had one or more corrupt dependencies, notifying '{level.PublisherUserId}'.");

                        database.AddErrorNotification("Level dependencies corrupt", $"Hi, it appears at least one asset used in your level '{level.Title}' is corrupt "
                            + "This means the level might or might not load properly for others. Please re-publish the level to fix any issues caused by this. We're sorry for the inconvenience.",
                            level.PublisherUserId.Value);
                    }
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                foreach (GameUser user in affectedUsers.Values)
                {
                    // Reset any face icon found in our deleted asset list.
                    // No need to notify user probably.
                    // TODO maybe log these too
                    database.UpdateUserFaceIcons(user,
                        deletedNormalAssetHashes.Contains(user.YayFaceHash) ? "0" : user.YayFaceHash,
                        deletedNormalAssetHashes.Contains(user.MehFaceHash) ? "0" : user.MehFaceHash,
                        deletedNormalAssetHashes.Contains(user.BooFaceHash) ? "0" : user.BooFaceHash);
                    
                    bool resetMainIcon = deletedNormalAssetHashes.Contains(user.IconHash);
                    bool resetVitaIcon = deletedNormalAssetHashes.Contains(user.VitaIconHash);
                    bool resetBetaIcon = deletedNormalAssetHashes.Contains(user.BetaIconHash);

                    if (resetMainIcon)
                    {
                        this.Info($"User {user}'s main profile icon was corrupt, resetting icon and notifying.");

                        database.AddErrorNotification("Main avatar reset", "Hi, it appears your LBP mainline/website profile icon is corrupt, so we have reset it. "
                            + "If you want to use the icon, please update your profile to use it again. We're sorry for the inconvenience.",
                            user);
                    }
                    if (resetVitaIcon)
                    {
                        this.Info($"User {user}'s vita profile icon was corrupt, resetting icon and notifying.");

                        database.AddErrorNotification("Vita avatar reset", "Hi, it appears your LBP Vita profile icon is corrupt, so we have reset it. "
                            + "If you want to use the icon, please update your profile to use it again. We're sorry for the inconvenience.",
                            user);
                    }
                    if (resetBetaIcon)
                    {
                        this.Info($"User {user}'s beta profile icon was corrupt, resetting icon and notifying.");
                        
                        database.AddErrorNotification("Beta avatar reset", "Hi, it appears your LBP Beta Build profile icon is corrupt, so we have reset it. "
                            + "If you want to use the icon, please update your profile to use it again. We're sorry for the inconvenience.",
                            user);
                    }

                    database.UpdateUserProfileIcons(user,
                        resetMainIcon ? "0" : user.IconHash,
                        resetVitaIcon ? "0" : user.VitaIconHash,
                        resetBetaIcon ? "0" : user.BetaIconHash);
                    
                    // Now check the user's planets (we really should move them to their own table already)
                    if (deletedNormalAssetHashes.Contains(user.Lbp2PlanetsHash))
                    {
                        this.Info($"User {user}'s LBP2 planet root asset was corrupt, notifying.");
                        
                        database.AddErrorNotification("Planet asset corrupt", "Hi, it appears the main asset of your LBP2 planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            user);
                    }
                    else if (deletedNormalAssetHashes.Contains(user.Lbp3PlanetsHash))
                    {
                        this.Info($"User {user}'s LBP3 planet root asset was corrupt, notifying.");
                        
                        database.AddErrorNotification("Planet asset corrupt", "Hi, it appears the main asset of your LBP3 planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            user);
                    }
                    else if (deletedNormalAssetHashes.Contains(user.VitaPlanetsHash))
                    {
                        this.Info($"User {user}'s Vita planet root asset was corrupt, notifying.");
                        
                        database.AddErrorNotification("Planet asset corrupt", "Hi, it appears the main asset of your LBP3 planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            user);
                    }
                    else if (deletedNormalAssetHashes.Contains(user.BetaPlanetsHash))
                    {
                        this.Info($"User {user}'s Beta planet root asset was corrupt, notifying.");
                        
                        database.AddErrorNotification("Planet asset corrupt", "Hi, it appears the main asset of your LBP Vita planet decorations is corrupt. "
                            + "This means nobody except for you will be able to see them. Please re-publish the decorations to fix this issue. We're sorry for the inconvenience.",
                            user);
                    }
                    // Now it can only be planet decoration dependencies (since they use level assets as root)
                    else
                    {
                        this.Info($"User {user} has a planet with corrupt dependencies, notifying.");
                        
                        database.AddErrorNotification("Planet dependencies corrupt", "Hi, it appears that the planet decorations you're using for one of more games is using corrupt assets. "
                            + "This means others might or might not be able to see them. Please re-publish your decorations to fix any potential issues caused by this. We're sorry for the inconvenience.",
                            user);
                    }
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                foreach (GamePlaylist playlist in affectedPlaylists.Values)
                {
                    this.Info($"Playlist {playlist.PlaylistId} has a corrupt icon hash, resetting icon and notifying '{playlist.PublisherId}'.");

                    // Playlists only have an icon, so don't bother looking it up.
                    database.ResetPlaylistIcon(playlist);

                    database.AddErrorNotification("Playlist icon reset", $"Hi, it appears the icon of your playlist '{playlist.Name}' is corrupt, so we have reset it. "
                        + "If you want to use the icon, please update the playlist to use it again. We're sorry for the inconvenience.",
                        playlist.PublisherId);
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                Dictionary<ObjectId, int> deletedPhotoCountPerUser = [];

                foreach (GamePhoto photo in affectedPhotos.Values)
                {
                    // For some reason, we're still not storing game and platform of photos,
                    // so we'll have to check both.
                    //
                    // At this point, we only have photos with corrupt images, plans are ignored.
                    // If all 3 images are corrupt, delete the photo and notify the user; deleting won't make us lose any info,
                    // since the images were already deleted.
                    bool isLargeImageCorrupt = deletedNormalAssetHashes.Contains(photo.LargeAssetHash)
                                            || deletedPspAssetHashes.Contains(photo.LargeAssetHash);

                    bool isMediumImageCorrupt = deletedNormalAssetHashes.Contains(photo.MediumAssetHash)
                                            || deletedPspAssetHashes.Contains(photo.MediumAssetHash);

                    bool isSmallImageCorrupt = deletedNormalAssetHashes.Contains(photo.SmallAssetHash)
                                            || deletedPspAssetHashes.Contains(photo.SmallAssetHash);

                    if (isLargeImageCorrupt && isMediumImageCorrupt && isSmallImageCorrupt)
                    {
                        this.Info($"All of photo {photo.PhotoId}'s image assets were corrupt, deleting photo and notifying '{photo.PublisherId}'.");

                        // Can't save this photo anymore since every image is corrupt!
                        database.RemovePhoto(photo);
                        deletedPhotoCountPerUser.Add(photo.PublisherId, deletedPhotoCountPerUser.GetValueOrDefault(photo.PublisherId));
                        continue;
                    }

                    // This is potentially lossy, but whatever, won't be too much of an issue.
                    if (!isLargeImageCorrupt)
                    {
                        this.Info($"Some of photo {photo.PhotoId}'s image assets were corrupt, overwriting with large image '{photo.LargeAssetHash}' and notifying '{photo.PublisherId}'.");
                        database.UpdatePhotoImages(photo, photo.LargeAssetHash, photo.LargeAssetHash, photo.LargeAssetHash);
                    }
                    else if (!isMediumImageCorrupt)
                    {
                        this.Info($"Some of photo {photo.PhotoId}'s image assets were corrupt, overwriting with medium image '{photo.LargeAssetHash}' and notifying '{photo.PublisherId}'.");
                        database.UpdatePhotoImages(photo, photo.MediumAssetHash, photo.MediumAssetHash, photo.MediumAssetHash);
                    }
                    else
                    {
                        this.Info($"Some of photo {photo.PhotoId}'s image assets were corrupt, overwriting with small image '{photo.LargeAssetHash}' and notifying '{photo.PublisherId}'.");
                        database.UpdatePhotoImages(photo, photo.SmallAssetHash, photo.SmallAssetHash, photo.SmallAssetHash);
                    }
                }

                foreach (KeyValuePair<ObjectId, int> pair in deletedPhotoCountPerUser)
                {
                    database.AddErrorNotification("Photos removed", $"Hi, we have removed {pair.Value} of your photos because their images were corrupt. "
                        + "Please review your published photo list on your profile, and re-publish any missing ones. We're sorry for the inconvenience.",
                        pair.Key);
                }
            }),

            Task.Factory.StartNew(() =>
            {
                using GameDatabaseContext database = databaseProvider.GetContext();

                Dictionary<ObjectId, int> deletedScoreCountPerUser = [];

                // Just delete them and notify their publishers
                foreach (GameChallengeScore score in affectedScores.Values)
                {
                    this.Info($"Challenge score {score.ScoreId}'s ghost asset was corrupt, deleting and notifying '{score.PublisherUserId}'.");
                    database.RemoveChallengeScore(score);
                    deletedScoreCountPerUser.Add(score.PublisherUserId, deletedScoreCountPerUser.GetValueOrDefault(score.PublisherUserId));
                }

                foreach (KeyValuePair<ObjectId, int> pair in deletedScoreCountPerUser)
                {
                    database.AddErrorNotification("Challenge scores removed", $"Hi, we have removed {pair.Value} of your challenge scores because their ghost data was corrupt. "
                        + "We're sorry for the inconvenience.",
                        pair.Key);
                }
            })
        ]);

        this.Info($"We are DONE!");
    }
}