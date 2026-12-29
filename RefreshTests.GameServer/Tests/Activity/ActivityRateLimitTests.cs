using Refresh.Database.Models.Users;
using Refresh.Database.Models.Levels;
using Refresh.Interfaces.Game.Endpoints.DataTypes.Request;
using Refresh.Database.Models.Authentication;
using System.Security.Cryptography;
using Refresh.Core.Extensions;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Activity;

namespace RefreshTests.GameServer.Tests.Activity;

public class ActivityRateLimitTests : GameServerTest
{
    [Test]
    public void CannotSpamHeartEventsForSameLevel()
    {
        using TestContext context = this.GetServer(false);
        GameUser moron = context.CreateUser();
        GameUser random = context.CreateUser();
        GameLevel spammedLevel = context.CreateLevel(moron);
        GameLevel otherLevel = context.CreateLevel(moron);

        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);

        // Ensure only one event was actually created
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.Zero);

        // This doesn't affect posting to another level
        context.Database.CreateLevelFavouriteEvent(moron, otherLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(2));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));

        // Different event for same level by same user doesn't affect rate-limit
        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(3));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(2));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));

        // This also doesn't affect other users posting to the first level
        context.Database.CreateLevelFavouriteEvent(random, spammedLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(random, EventDataType.Level), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(3));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));

        // Fast forward and ensure the spammer can post again
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24; // 1 day

        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(4));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(4));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));
    }

    [Test]
    public void CannotSpamPlayEventsForSameLevel()
    {
        using TestContext context = this.GetServer(false);
        GameUser moron = context.CreateUser();
        GameUser random = context.CreateUser();
        GameLevel spammedLevel = context.CreateLevel(moron);
        GameLevel otherLevel = context.CreateLevel(moron);

        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        context.Database.CreateLevelPlayEvent(moron, spammedLevel);

        // Ensure only one event was actually created
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.Zero);

        // This doesn't affect posting to another level
        context.Database.CreateLevelPlayEvent(moron, otherLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(2));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));

        // Different event for same level by same user doesn't affect rate-limit
        context.Database.CreateLevelFavouriteEvent(moron, spammedLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(3));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(2));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));

        // This also doesn't affect other users posting to the first level
        context.Database.CreateLevelPlayEvent(random, spammedLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(random, EventDataType.Level), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(3));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));

        // Fast forward and ensure the spammer can post again
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24; // 1 day

        context.Database.CreateLevelPlayEvent(moron, spammedLevel);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.Level), Is.EqualTo(4));
        Assert.That(context.Database.GetTotalEventsForLevel(spammedLevel), Is.EqualTo(4));
        Assert.That(context.Database.GetTotalEventsForLevel(otherLevel), Is.EqualTo(1));
    }

    [Test]
    public void CannotSpamHeartEventsForSameUser()
    {
        using TestContext context = this.GetServer(false);
        GameUser moron = context.CreateUser();
        GameUser random = context.CreateUser();
        GameUser spammedUser = context.CreateUser();
        GameUser otherUser = context.CreateUser();

        context.Database.CreateUserFavouriteEvent(moron, spammedUser);
        context.Database.CreateUserFavouriteEvent(moron, spammedUser);
        context.Database.CreateUserFavouriteEvent(moron, spammedUser);
        context.Database.CreateUserFavouriteEvent(moron, spammedUser);
        context.Database.CreateUserFavouriteEvent(moron, spammedUser);
        context.Database.CreateUserFavouriteEvent(moron, spammedUser);
        context.Database.CreateUserFavouriteEvent(moron, spammedUser);

        // Ensure only one event was actually created
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.User), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForUser(spammedUser), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForUser(otherUser), Is.Zero);

        // This doesn't affect posting to another user
        context.Database.CreateUserFavouriteEvent(moron, otherUser);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.User), Is.EqualTo(2));
        Assert.That(context.Database.GetTotalEventsForUser(spammedUser), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForUser(otherUser), Is.EqualTo(1));

        // Different event for same user by same user doesn't affect rate-limit
        context.Database.CreateUserUnfavouriteEvent(moron, spammedUser);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.User), Is.EqualTo(3));
        Assert.That(context.Database.GetTotalEventsForUser(spammedUser), Is.EqualTo(2));
        Assert.That(context.Database.GetTotalEventsForUser(otherUser), Is.EqualTo(1));

        // This also doesn't affect other users posting to the first user
        context.Database.CreateUserFavouriteEvent(random, spammedUser);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(random, EventDataType.User), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForUser(spammedUser), Is.EqualTo(3));
        Assert.That(context.Database.GetTotalEventsForUser(otherUser), Is.EqualTo(1));

        // Fast forward and ensure the spammer can post again
        context.Time.TimestampMilliseconds += 1000 * 60 * 60 * 24; // 1 day

        context.Database.CreateUserFavouriteEvent(moron, spammedUser);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.User), Is.EqualTo(4));
        Assert.That(context.Database.GetTotalEventsForUser(spammedUser), Is.EqualTo(4));
        Assert.That(context.Database.GetTotalEventsForUser(otherUser), Is.EqualTo(1));
    }

    [Test]
    public void CannotSpamFirstLoginEvents()
    {
        using TestContext context = this.GetServer(false);
        GameUser moron = context.CreateUser();
        GameUser otherUser = context.CreateUser();

        context.Database.CreateUserFirstLoginEvent(moron);
        context.Database.CreateUserFirstLoginEvent(moron);
        context.Database.CreateUserFirstLoginEvent(moron);
        context.Database.CreateUserFirstLoginEvent(moron);
        context.Database.CreateUserFirstLoginEvent(moron);
        context.Database.CreateUserFirstLoginEvent(moron);

        // Ensure only one event was actually created
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.User), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForUser(moron), Is.EqualTo(1));

        // Ensure that fasting forward doesn't get rid of the limit
        context.Time.TimestampMilliseconds = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds(); // idk

        context.Database.CreateUserFirstLoginEvent(moron);

        // Still only one actual event
        Assert.That(context.Database.GetTotalEventsByUserForDataType(moron, EventDataType.User), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForUser(moron), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsByUserForDataType(otherUser, EventDataType.User), Is.Zero);
        Assert.That(context.Database.GetTotalEventsForUser(otherUser), Is.Zero);

        // Ensure other users may create events for themselves
        context.Database.CreateUserFirstLoginEvent(otherUser);
        Assert.That(context.Database.GetTotalEventsByUserForDataType(otherUser, EventDataType.User), Is.EqualTo(1));
        Assert.That(context.Database.GetTotalEventsForUser(otherUser), Is.EqualTo(1));
    }
}