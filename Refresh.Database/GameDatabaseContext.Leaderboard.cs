using JetBrains.Annotations;
using MongoDB.Bson;
using Refresh.Database.Query;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Activity;
using Refresh.Database.Models.Levels.Scores;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Levels;
using Refresh.Common.Helpers;

namespace Refresh.Database;

public partial class GameDatabaseContext // Leaderboard
{
    private IQueryable<GameScore> GameScoresIncluded => this.GameScores
        .Include(s => s.Publisher)
        .Include(s => s.Publisher.Statistics)
        .Include(s => s.Level)
        .Include(s => s.Level.Statistics)
        .Include(s => s.Level.Publisher)
        .Include(s => s.Level.Publisher!.Statistics)
        .Include(s => s.Players.OrderBy(s => s.PlayerNumber))
        .ThenInclude(p => p.User)
        .ThenInclude(u => u.Statistics);

    private IQueryable<GameScorePlayer> GameScorePlayersIncluded => this.GameScorePlayers
        .Include(s => s.User)
        .Include(s => s.User!.Statistics)
        .Include(s => s.Score)
        .Include(s => s.Score!.Publisher)
        .Include(s => s.Score!.Publisher!.Statistics)
        .Include(s => s.Score!.Level)
        .Include(s => s.Score!.Level.Statistics)
        .Include(s => s.Score!.Level.Publisher)
        .Include(s => s.Score!.Level.Publisher!.Statistics);
    
    public GameScore SubmitScore(ISerializedScore score, Token token, GameLevel level)
        => this.SubmitScore(score, token.User, level, token.TokenGame, token.TokenPlatform);

    public GameScore SubmitScore(ISerializedScore score, GameUser user, GameLevel level, TokenGame game, TokenPlatform platform)
    {
        // Throw incase the method directly gets called like this in a test
        if (score.PlayerUsernames.Count <= 0)
        {
            throw new ArgumentException("Player list is empty!", nameof(score.PlayerUsernames));
        }
        if (!score.PlayerUsernames.Contains(user.Username))
        {
            throw new ArgumentException("Player list doesn't contain uploader's username!", nameof(score.PlayerUsernames));
        }

        // Get all current #1 holders, so we can know later who to send overtake notifications to.
        // Only need the publishers, and not all players, because all clients in a lobby will upload their score
        // themselves when completing a level, not just the host, so they will all be publishers.
        List<GameUser> usersToNotify = this.GameScores
            .Include(s => s.Publisher)
            // Ensure we only get scores from this exact leaderboard (leaderboards are currently identified by level ID + score type),
            // and only get the current #1s (can easily use our rank caches for this).
            .Where(s => s.LevelId == level.LevelId && s.ScoreType == score.ScoreType && s.Rank == 1)
            // This makes sure that we don't send notifications if the current #1s have a score of 0 (or below if PSP),
            // and that we only send the notif if our new score is actually greater than that of the current #1s
            // (otherwise we'd end up with no scores, and therefore no users at all here).
            .Where(s => s.Score > 0 && s.Score < score.Score)
            // Don't notify users who have also participated in this score (which includes the publisher themselves)
            .Where(s => !score.PlayerUsernames.Contains(s.Publisher.Username))
            .Select(s => s.Publisher)
            .ToList();

        GameScore newScore = new()
        {
            Score = score.Score,
            ScoreType = score.ScoreType,
            Level = level,
            Publisher = user,
            ScoreSubmitted = this._time.Now,
            Game = game,
            Platform = platform,
        };

        GameScore? currentFirstPlace = this.GameScores
            .Where(s => s.LevelId == level.LevelId && s.ScoreType == score.ScoreType)
            .OrderByDescending(s => s.Score)
            .FirstOrDefault();

        // If the current first score is not 0, is lower than the new score and by a different first player,
        // show the overtake notification. This way the #1 player will not spam the #2 player by repeatedly improving their own score.
        bool showOvertakeNotification = currentFirstPlace != null
            && currentFirstPlace.Score > 0
            && currentFirstPlace.Score < score.Score 
            && currentFirstPlace.PublisherId != user.UserId;

        this.WriteEnsuringStatistics(level, () =>
        {
            this.GameScores.Add(newScore);
            level.Statistics!.CompletionCount++;
        });

        #region Insert Score Players
        int playerNumber = 1;

        foreach (string username in score.PlayerUsernames.Distinct())
        {
            // No need to look up player's user if it's the publisher.
            // Publisher will not always be the first player in the list, so we should not just assign #1 to them.
            // TODO also keep usernames which we don't have GameUsers of, similarly to how we do it for photos and grief reports.
            GameUser? playerUser = username == user.Username
                ? user
                : this.GetUserByUsername(username, true);
            
            // For preservation purposes, we increment the player number anyway. Such a gap would
            // indicate that there is a missing user, and we would also preserve the original player numbers,
            // incase we want to show them in APIv4 later.
            if (playerUser != null)
            {
                this.AddScorePlayer(newScore, playerNumber, playerUser, false);
            }

            playerNumber++;
        }

        this.SaveChanges();
        #endregion

        this.RecalculateScoreStatistics(level.LevelId, score.ScoreType);
        this.CreateLevelScoreEvent(user, newScore);

        // Now we can take care of sending the notif. Could probably also do it right after the initial insertion, but whatever.
        // NOTE: If you want to change the notif text, make sure to adjust the respective Assert in 
        // ScoreLeaderboardTests.OnlySendOvertakeNotifsToRelevantPlayers() aswell!
        foreach (GameUser overtakenUser in usersToNotify)
        {
            this.AddNotification("Score overtaken", 
                $"Your #1 score on {level.Title} has been overtaken by {StringHelper.FormatListingOfStrings(score.PlayerUsernames)} in {score.ScoreType}-player-mode!", 
                overtakenUser, "medal");
        }

        return newScore;
    }

    public GameScorePlayer AddScorePlayer(GameScore score, int playerNumber, GameUser user, bool save = true)
    {
        GameScorePlayer player = new()
        {
            ScoreId = score.ScoreId,
            PlayerNumber = playerNumber,
            User = user,
        };

        this.GameScorePlayers.Add(player);
        if (save) this.SaveChanges();
        return player;
    }

    /// <param name="scoreType">0 = don't filter by type</param>
    public DatabaseScoreList GetTopScoresForLevel(GameLevel level, int count, int skip, byte scoreType, bool showDuplicates = false, DateTimeOffset? minAge = null, GameUser? user = null)
    {
        IEnumerable<GameScore> scores = this.GameScoresIncluded
            .Where(s => s.LevelId == level.LevelId)
            .OrderByDescending(s => s.Score);
        
        if (scoreType != 0)
            scores = scores.Where(s => s.ScoreType == scoreType);

        if (!showDuplicates)
            scores = scores.Where(s => s.Rank != 0);
        
        if (minAge != null)
            scores = scores.Where(s => s.ScoreSubmitted >= minAge);

        return new(scores.ToArray().Select(s => new ScoreWithRank(s, s.Rank)), skip, count, user);
    }
    
    // TODO all these score-specific extra params should probably be passed in by a dedicated struct, like with level params.
    public DatabaseList<ScoreWithRank> GetTopScoresByUser(GameUser user, int count, int skip, byte scoreType, uint minRank = 0, uint maxRank = 0, bool showDuplicates = false)
    {
        IEnumerable<GameScore> scores = this.GameScoresIncluded
            .Where(s => s.PublisherId == user.UserId)
            .OrderByDescending(s => s.Score);
        
        if (scoreType != 0)
            scores = scores.Where(s => s.ScoreType == scoreType);

        if (!showDuplicates)
            scores = scores.Where(s => s.Rank != 0);
        
        if (minRank > 0)
            scores = scores.Where(s => s.Rank >= minRank);
        
        if (maxRank > 0)
            scores = scores.Where(s => s.Rank <= maxRank);

        return new(scores.ToArray().Select(s => new ScoreWithRank(s, s.Rank)), skip, count);
    }

    public DatabaseScoreList GetRankedScoresAroundScore(GameScore score, int count, GameUser? user = null)
    {
        if (count % 2 != 1) throw new ArgumentException("The number of scores must be odd.", nameof(count));
        
        // this is probably REALLY fucking slow, and i probably shouldn't be trusted with LINQ anymore

        List<GameScore> scores = this.GameScoresIncluded
            .Where(s => s.ScoreType == score.ScoreType && s.LevelId == score.LevelId)
            .OrderByDescending(s => s.Score)
            .Where(s => s.Rank != 0)
            .ToList();

        return new
        (
            scores.Select(s => new ScoreWithRank(s, s.Rank)),
            Math.Min(scores.Count, scores.IndexOf(score) - count / 2), // center user's score around other scores
            count, user
        );
    }
    
    /// <param name="scoreType">0 = don't filter by type</param>
    public DatabaseScoreList GetLevelTopScoresByFriends(GameUser user, GameLevel level, int skip, int count, byte scoreType, DateTimeOffset? minAge = null)
    {
        IEnumerable<ObjectId> mutuals = this.GetUsersMutuals(user)
            .Select(u => u.UserId)
            .Append(user.UserId);

        IEnumerable<GameScore> scores = this.GameScoresIncluded
            .Where(s => s.LevelId == level.LevelId)
            .OrderByDescending(s => s.Score)
            .Where(s => s.Rank != 0)
            .Where(s => mutuals.Contains(s.PublisherId));
        
        if (scoreType != 0)
            scores = scores.Where(s => s.ScoreType == scoreType);
        
        if (minAge != null)
            scores = scores.Where(s => s.ScoreSubmitted >= minAge);

        return new(scores.ToArray().Select(s => new ScoreWithRank(s, s.Rank)), skip, count, user);
    }

    [Pure]
    [ContractAnnotation("null => null; notnull => canbenull")]
    public GameScore? GetScoreByUuid(string? uuid)
    {
        if (uuid == null) return null;
        if(!ObjectId.TryParse(uuid, out ObjectId objectId)) return null;

        return GetScoreByObjectId(objectId);
    }
    
    [Pure]
    [ContractAnnotation("null => null; notnull => canbenull")]
    public GameScore? GetScoreByObjectId(ObjectId? id)
    {
        if (id == null) return null;
        return this.GameScoresIncluded
            .FirstOrDefault(u => u.ScoreId == id);
    }
    
    public void DeleteScore(GameScore score)
    {
        IQueryable<Event> scoreEvents = this.Events
            .Where(e => e.StoredDataType == EventDataType.Score && e.StoredObjectId == score.ScoreId);
        
        this.Events.RemoveRange(scoreEvents);
        this.GameScores.Remove(score);
        this.SaveChanges();

        // Only recalculate ranks if the score was a high-score.
        // Also, separate write transaction because otherwise recalculation would still include the unwanted scores.
        if (score.Rank != 0)
            this.RecalculateScoreStatistics(score.LevelId, score.ScoreType, true);
    }
    
    public void DeleteScoresSetByUser(GameUser user)
    {
        // Find out which leaderboards we will have to recalculate the ranks of.
        // Only need high-scores for this, as the other, overtaken scores should not affect ranking at all,
        // and additionally, this way we will always have not more than 1 score per level/score type,
        // avoiding recalculation of the same leaderboards multiple times.
        IEnumerable<GameScore> scores = this.GameScores
            .Where(s => s.PublisherId == user.UserId && s.Rank != 0)
            .ToArray();

        this.GameScores.RemoveRange(s => s.PublisherId == user.UserId);
        this.Events.RemoveRange(s => s.StoredDataType == EventDataType.Score && s.UserId == user.UserId);
        this.SaveChanges();

        foreach (GameScore score in scores)
        {
            this.RecalculateScoreStatistics(score.LevelId, score.ScoreType, false);
        }
        this.SaveChanges();
    }
    
    public int GetTotalPlayersFromScoreCount(GameScore score)
    {
        return this.GameScorePlayers.Count(s => s.ScoreId == score.ScoreId);
    }
}