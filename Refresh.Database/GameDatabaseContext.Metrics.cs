using Refresh.Common;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Metrics;
using Refresh.Database.Models.Users;

namespace Refresh.Database;

public partial class GameDatabaseContext // Metrics
{
    private IQueryable<UserGameMetric> UserGameMetricsIncluded => this.UserGameMetrics
        .Include(m => m.User);

    public UserGameMetric GetGameMetricForUser(GameUser user, TokenGame game, TokenPlatform platform)
    {
        UserGameMetric? metric = this.UserGameMetricsIncluded
            .FirstOrDefault(m => m.UserId == user.UserId && m.Game == game && m.Platform == platform);
        
        // If it doesn't exist yet, create it. Timestamps will be properly set by their dedicated methods when needed.
        if (metric == null)
        {
            this._logger.LogDebug(RefreshContext.UserMetrics, $"Creating new game metric for {user} for {game}/{platform}.");
            metric = new()
            {
                UserId = user.UserId,
                User = user,
                Game = game,
                Platform = platform,
                LastLoginAt = DateTimeOffset.MinValue,
                LastRoomUpdateAt = DateTimeOffset.MinValue,
                TotalPlayTimeMinutes = 0,
            };
            this.UserGameMetrics.Add(metric);
            
            this.TrackUserAsUnchanged(user);
            this.SaveChanges();
        }

        return metric;
    }

    /// <summary>
    /// Gets the user's playtime across all games and platforms.
    /// </summary>
    public long GetTotalPlayTimeByUser(GameUser user)
    {
        return this.UserGameMetrics
            .Where(m => m.UserId == user.UserId)
            .Sum(m => m.TotalPlayTimeMinutes);
    }
    
    public UserGameMetric UpdateLoginDateOnUserMetric(GameUser user, TokenGame game, TokenPlatform platform)
    {
        UserGameMetric metric = this.GetGameMetricForUser(user, game, platform);
        DateTimeOffset now = this._time.Now;
        
        this._logger.LogDebug(RefreshContext.UserMetrics, $"Updating {user}'s last login date for {game}/{platform}: from {metric.LastLoginAt} to {now}.");
        this.UserGameMetrics.Update(metric);
        metric.LastLoginAt = now;
        
        this.SaveChanges();
        return metric;
    }
    
    public UserGameMetric UpdatePlayTimeOnUserMetric(GameUser user, TokenGame game, TokenPlatform platform)
    {
        UserGameMetric metric = this.GetGameMetricForUser(user, game, platform);
        DateTimeOffset now = this._time.Now;
        this._logger.LogDebug(RefreshContext.UserMetrics, $"Checking whether to update {user}'s playtime for game {game}/platform {platform}: last login at {metric.LastLoginAt}, last room update at {metric.LastRoomUpdateAt}.");

        long additionalMinutes = (now.ToUnixTimeSeconds() - metric.LastRoomUpdateAt.ToUnixTimeSeconds()) / 60;

        // Don't count the time between login and first /match, only count the time between /match requests,
        // which we would consider to be actual playtime. Also, explicitly don't increment time if this metric
        // hasn't been initialized yet. In that case LastLoginAt may also be at MinValue, but it might be better to just
        // check for it explicitly anyway.
        // Also, match and enterLevel requests happen every 5 minutes usually, so don't count room updates if they took way too long.
        // TODO maybe we do want to save in seconds afterall for accuracy? Would have to discard updates manually if they happen too frequently then.
        if (metric.LastRoomUpdateAt > metric.LastLoginAt && metric.LastRoomUpdateAt > DateTimeOffset.MinValue && additionalMinutes < 10)
        {
            this._logger.LogWarning(RefreshContext.UserMetrics, $"Updating {user}'s playtime for game {game}/platform {platform}: {metric.TotalPlayTimeMinutes} min + {additionalMinutes} min");

            this.WriteEnsuringStatistics(user, () =>
            {
                this.UserGameMetrics.Update(metric);
                metric.LastRoomUpdateAt = now;
                metric.TotalPlayTimeMinutes += additionalMinutes;

                user.Statistics!.TotalPlayTimeMinutes += additionalMinutes;
            });
        }
        else
        {
            this.UserGameMetrics.Update(metric);
            // Always update LastRoomUpdateAt, since we will use it to determine whether we should update this metric the next time (see above).
            metric.LastRoomUpdateAt = now;
            this.SaveChanges();
        }

        return metric;
    }
}