using Refresh.Database.Models.Activity;
using Refresh.Database.Models.Users;
using Refresh.Database.Models.Levels.Scores;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Photos;
using Refresh.Database.Models.Relations;
namespace Refresh.Database;

public partial class GameDatabaseContext // ActivityWrite
{
    /// <summary>
    /// Creates a new LevelUpload event from a <see cref='GameLevel'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelUploadEvent(GameUser userFrom, GameLevel level)
    {
        Event e = new()
        {
            EventType = EventType.LevelUpload,
            StoredDataType = EventDataType.Level,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = level.LevelId,
        };

        this.Write(() => this.Events.Add(e));
        return e;
    }

    /// <summary>
    /// Creates a new LevelFavourite event from a <see cref='GameLevel'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelFavouriteEvent(GameUser userFrom, GameLevel level)
    {
        Event e = new()
        {
            EventType = EventType.LevelFavourite,
            StoredDataType = EventDataType.Level,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = level.LevelId,
        };

        // Don't allow users to spam heart events for the same level
        // TODO make time span configurable
        return this.CreateEventOrGetRecent(e, this._time.Now.AddHours(-24));
    }

    /// <summary>
    /// Creates a new LevelUnfavourite event from a <see cref='GameLevel'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelUnfavouriteEvent(GameUser userFrom, GameLevel level)
    {
        Event e = new()
        {
            EventType = EventType.LevelUnfavourite,
            StoredDataType = EventDataType.Level,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = level.LevelId,
        };

        // Don't allow users to spam unheart events for the same level
        // TODO make time span configurable
        return this.CreateEventOrGetRecent(e, this._time.Now.AddHours(-24));
    }

    /// <summary>
    /// Creates a new UserFavourite event from a <see cref='GameUser'/>, and adds it to the event list.
    /// </summary>
    public Event CreateUserFavouriteEvent(GameUser userFrom, GameUser user)
    {
        Event e = new()
        {
            EventType = EventType.UserFavourite,
            StoredDataType = EventDataType.User,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredObjectId = user.UserId,
        };

        // Don't allow users to spam heart events for the same user
        // TODO make time span configurable
        return this.CreateEventOrGetRecent(e, this._time.Now.AddHours(-24));
    }

    /// <summary>
    /// Creates a new UserUnfavourite event from a <see cref='GameUser'/>, and adds it to the event list.
    /// </summary>
    public Event CreateUserUnfavouriteEvent(GameUser userFrom, GameUser user)
    {
        Event e = new()
        {
            EventType = EventType.UserUnfavourite,
            StoredDataType = EventDataType.User,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredObjectId = user.UserId,
        };

        // Don't allow users to spam unheart events for the same user
        // TODO make time span configurable
        return this.CreateEventOrGetRecent(e, this._time.Now.AddHours(-24));
    }

    /// <summary>
    /// Creates a new LevelPlay event from a <see cref='GameLevel'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelPlayEvent(GameUser userFrom, GameLevel level)
    {
        Event e = new()
        {
            EventType = EventType.LevelPlay,
            StoredDataType = EventDataType.Level,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = level.LevelId,
        };

        // Don't allow users to spam play events for the same level
        // TODO make time span configurable
        return this.CreateEventOrGetRecent(e, this._time.Now.AddHours(-24));
    }

    /// <summary>
    /// Creates a new LevelTag event from a <see cref='GameLevel'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelTagEvent(GameUser userFrom, GameLevel level)
    {
        Event e = new()
        {
            EventType = EventType.LevelTag,
            StoredDataType = EventDataType.Level,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = level.LevelId,
        };

        // Don't allow users to spam tag events for the same level
        // TODO make time span configurable
        return this.CreateEventOrGetRecent(e, this._time.Now.AddHours(-24));
    }

    /// <summary>
    /// Creates a new LevelTeamPick event from a <see cref='GameLevel'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelTeamPickEvent(GameUser userFrom, GameLevel level)
    {
        Event e = new()
        {
            EventType = EventType.LevelTeamPick,
            StoredDataType = EventDataType.Level,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = level.LevelId,
        };

        return this.CreateEventOrGetRecent(e);
    }

    /// <summary>
    /// Creates a new LevelRate event from a <see cref='RateLevelRelation'/>, and adds it to the event list.
    /// </summary>
    public Event CreateRateLevelEvent(GameUser userFrom, RateLevelRelation relation)
    {
        Event e = new()
        {
            EventType = EventType.LevelRate,
            StoredDataType = EventDataType.RateLevelRelation,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredObjectId = relation.RateLevelRelationId,
        };

        // Don't allow users to spam rate events for the same level
        // TODO make time span configurable
        return this.CreateEventOrGetRecent(e, this._time.Now.AddHours(-24));
    }

    /// <summary>
    /// Creates a new LevelReview event from a <see cref='GameLevel'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelReviewEvent(GameUser userFrom, GameLevel level)
    {
        Event e = new()
        {
            EventType = EventType.LevelReview,
            StoredDataType = EventDataType.Level,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = level.LevelId,
        };

        return this.CreateEventOrGetRecent(e);
    }

    /// <summary>
    /// Creates a new LevelScore event from a <see cref='GameScore'/>, and adds it to the event list.
    /// </summary>
    public Event CreateLevelScoreEvent(GameUser userFrom, GameScore score)
    {
        Event e = new()
        {
            EventType = EventType.LevelScore,
            StoredDataType = EventDataType.Score,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredObjectId = score.ScoreId,
        };

        return this.CreateEventOrGetRecent(e);
    }

    public Event CreatePhotoUploadEvent(GameUser userFrom, GamePhoto photo)
    {
        Event e = new()
        {
            EventType = EventType.PhotoUpload,
            StoredDataType = EventDataType.Photo,
            Timestamp = this._time.Now,
            User = userFrom,
            UserId = userFrom.UserId,
            StoredSequentialId = photo.PhotoId,
        };

        return this.CreateEventOrGetRecent(e);
    }

    /// <summary>
    /// Creates a new UserFirstLogin event from a <see cref='GameUser'/>, and adds it to the event list.
    /// </summary>
    public Event CreateUserFirstLoginEvent(GameUser user)
    {
        Event newEvent = new()
        {
            EventType = EventType.UserFirstLogin,
            StoredDataType = EventDataType.User,
            Timestamp = this._time.Now,
            User = user,
            UserId = user.UserId,
            StoredObjectId = user.UserId,
        };

        // Don't allow users to create more than one first login event ever. This is incase the primary condition fails for some reason.
        Event? previousEvent = this.Events.FirstOrDefault(e => e.UserId == newEvent.UserId && e.EventType == EventType.UserFirstLogin);
        if (previousEvent != null) return previousEvent;

        return this.CreateEventOrGetRecent(newEvent);
    }

    /// <param name="previousSimilarEventMaxDate">
    /// If not null, if an event of the same event type by the same user for the same object has been created in the timespan between the time
    /// specified by this param and now, the new event will not be created, and the already existing event will be returned instead.
    /// </param>
    private Event CreateEventOrGetRecent(Event newEvent, DateTimeOffset? previousSimilarEventMaxDate = null)
    {
        if (previousSimilarEventMaxDate != null)
        {
            Event? previousEvent = this.Events.FirstOrDefault(e => e.UserId == newEvent.UserId && e.EventType == newEvent.EventType
                && ((newEvent.StoredObjectId != null && e.StoredObjectId == newEvent.StoredObjectId)
                || (newEvent.StoredSequentialId != null && e.StoredSequentialId == newEvent.StoredSequentialId)) 
                && e.Timestamp > previousSimilarEventMaxDate);
            
            if (previousEvent != null) return previousEvent;
        }

        this.TrackUserAsUnchanged(newEvent.User);

        this.Write(() => this.Events.Add(newEvent));
        return newEvent;
    }
}