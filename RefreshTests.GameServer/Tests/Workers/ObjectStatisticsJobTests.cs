using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Playlists;
using Refresh.Database.Models.Users;
using Refresh.Database;
using Refresh.Interfaces.Workers.Repeating;

namespace RefreshTests.GameServer.Tests.Workers;

public class ObjectStatisticsJobTests : GameServerTest
{
    private void RunJob(TestContext context)
    {
        ObjectStatisticsJob job = new();
        job.ExecuteJob(context.GetWorkContext());
        context.Database.Refresh();
    }

    [Test]
    public void OnlyRecalculatesDirtyOrOutdatedStatistics()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        GameLevel level = context.CreateLevel(user);
        GamePlaylist playlist = context.CreatePlaylist(user);

        // Heart all of them so their statistics get marked as dirty
        GameUser heartingUser = context.CreateUser();
        context.Database.FavouriteUser(user, heartingUser);
        context.Database.FavouriteLevel(level, heartingUser);
        context.Database.FavouritePlaylist(playlist, heartingUser);

        context.Database.Refresh();

        GameUser? updatedUser = context.Database.GetUserByObjectId(user.UserId);
        GameLevel? updatedLevel = context.Database.GetLevelById(level.LevelId);
        GamePlaylist? updatedPlaylist = context.Database.GetPlaylistById(playlist.PlaylistId);

        // Ensure their statistics were included
        Assert.That(updatedUser?.Statistics, Is.Not.Null);
        Assert.That(updatedLevel?.Statistics, Is.Not.Null);
        Assert.That(updatedPlaylist?.Statistics, Is.Not.Null);

        // Ensure they were marked as dirty
        Assert.That(updatedUser!.Statistics!.RecalculateAt, Is.Not.Null);
        Assert.That(updatedLevel!.Statistics!.RecalculateAt, Is.Not.Null);
        Assert.That(updatedPlaylist!.Statistics!.RecalculateAt, Is.Not.Null);

        // Ensure their heart counts were all incremented to 1, despite being dirty
        Assert.That(updatedUser!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedLevel!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedPlaylist!.Statistics!.FavouriteCount, Is.EqualTo(1));

        // Advance by 5 minutes, so the DB methods don't filter them out
        context.Time.TimestampMilliseconds += 5 * 60 * 1000;

        // Ensure the DB methods used by the recalculate job return them
        Assert.That(context.Database.GetUsersWithStatisticsNeedingUpdates().Any(u => u.UserId.ToString() == user.UserId.ToString()), Is.True);
        Assert.That(context.Database.GetLevelsWithStatisticsNeedingUpdates().Any(l => l.LevelId == level.LevelId), Is.True);
        Assert.That(context.Database.GetPlaylistsWithStatisticsNeedingUpdates().Any(p => p.PlaylistId == playlist.PlaylistId), Is.True);

        // Run job cycle
        this.RunJob(context);

        // Get them again
        updatedUser = context.Database.GetUserByObjectId(user.UserId);
        updatedLevel = context.Database.GetLevelById(level.LevelId);
        updatedPlaylist = context.Database.GetPlaylistById(playlist.PlaylistId);

        // Ensure their statistics were included again
        Assert.That(updatedUser?.Statistics, Is.Not.Null);
        Assert.That(updatedLevel?.Statistics, Is.Not.Null);
        Assert.That(updatedPlaylist?.Statistics, Is.Not.Null);

        // Ensure they're no longer marked as dirty
        Assert.That(updatedUser!.Statistics!.RecalculateAt, Is.Null);
        Assert.That(updatedLevel!.Statistics!.RecalculateAt, Is.Null);
        Assert.That(updatedPlaylist!.Statistics!.RecalculateAt, Is.Null);

        // Ensure their heart counts are still 1
        Assert.That(updatedUser!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedLevel!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedPlaylist!.Statistics!.FavouriteCount, Is.EqualTo(1));

        // Advance by 5 minutes again, so the DB methods don't filter them out
        context.Time.TimestampMilliseconds += 5 * 60 * 1000;

        // Ensure the DB methods used by the recalculate job no longer return them
        Assert.That(context.Database.GetUsersWithStatisticsNeedingUpdates().Any(), Is.False);
        Assert.That(context.Database.GetLevelsWithStatisticsNeedingUpdates().Any(), Is.False);
        Assert.That(context.Database.GetPlaylistsWithStatisticsNeedingUpdates().Any(), Is.False);
    
        // Now set their version to something lower without marking as dirty, to ensure they also get
        // recalculated if outdated
        updatedUser.Statistics.Version = 0;
        updatedLevel.Statistics.Version = 0;
        updatedPlaylist.Statistics.Version = 0;

        context.Database.GameUserStatistics.Update(updatedUser!.Statistics);
        context.Database.GameLevelStatistics.Update(updatedLevel!.Statistics);
        context.Database.GamePlaylistStatistics.Update(updatedPlaylist!.Statistics);

        context.Database.SaveChanges();
        context.Database.Refresh();

        // Get them again
        updatedUser = context.Database.GetUserByObjectId(user.UserId);
        updatedLevel = context.Database.GetLevelById(level.LevelId);
        updatedPlaylist = context.Database.GetPlaylistById(playlist.PlaylistId);

        // Ensure their statistics were included again
        Assert.That(updatedUser?.Statistics, Is.Not.Null);
        Assert.That(updatedLevel?.Statistics, Is.Not.Null);
        Assert.That(updatedPlaylist?.Statistics, Is.Not.Null);

        // Ensure they're still not marked as dirty
        Assert.That(updatedUser!.Statistics!.RecalculateAt, Is.Null);
        Assert.That(updatedLevel!.Statistics!.RecalculateAt, Is.Null);
        Assert.That(updatedPlaylist!.Statistics!.RecalculateAt, Is.Null);

        // Ensure their heart counts are still 1
        Assert.That(updatedUser!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedLevel!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedPlaylist!.Statistics!.FavouriteCount, Is.EqualTo(1));

        // Ensure the DB methods used by the recalculate job return them again.
        // No need to increment time, since it's not used in this case.
        Assert.That(context.Database.GetUsersWithStatisticsNeedingUpdates().Any(u => u.UserId.ToString() == user.UserId.ToString()), Is.True);
        Assert.That(context.Database.GetLevelsWithStatisticsNeedingUpdates().Any(l => l.LevelId == level.LevelId), Is.True);
        Assert.That(context.Database.GetPlaylistsWithStatisticsNeedingUpdates().Any(p => p.PlaylistId == playlist.PlaylistId), Is.True);

        // Run job cycle
        this.RunJob(context);

        // Get them again
        updatedUser = context.Database.GetUserByObjectId(user.UserId);
        updatedLevel = context.Database.GetLevelById(level.LevelId);
        updatedPlaylist = context.Database.GetPlaylistById(playlist.PlaylistId);

        // Ensure their statistics were included again
        Assert.That(updatedUser?.Statistics, Is.Not.Null);
        Assert.That(updatedLevel?.Statistics, Is.Not.Null);
        Assert.That(updatedPlaylist?.Statistics, Is.Not.Null);

        // Ensure they're still not marked as dirty
        Assert.That(updatedUser!.Statistics!.RecalculateAt, Is.Null);
        Assert.That(updatedLevel!.Statistics!.RecalculateAt, Is.Null);
        Assert.That(updatedPlaylist!.Statistics!.RecalculateAt, Is.Null);

        // Ensure their versions were updated
        Assert.That(updatedUser!.Statistics!.Version, Is.EqualTo(GameDatabaseContext.UserStatisticsVersion));
        Assert.That(updatedLevel!.Statistics!.Version, Is.EqualTo(GameDatabaseContext.LevelStatisticsVersion));
        Assert.That(updatedPlaylist!.Statistics!.Version, Is.EqualTo(GameDatabaseContext.PlaylistStatisticsVersion));

        // Ensure their heart counts are still 1
        Assert.That(updatedUser!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedLevel!.Statistics!.FavouriteCount, Is.EqualTo(1));
        Assert.That(updatedPlaylist!.Statistics!.FavouriteCount, Is.EqualTo(1));
    }
}