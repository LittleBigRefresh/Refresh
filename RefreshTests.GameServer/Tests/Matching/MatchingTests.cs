using System.Diagnostics;
using System.Net;
using System.Text;
using Bunkum.Core.Responses;
using Newtonsoft.Json;
using Refresh.Core.Configuration;
using Refresh.Core.Services;
using Refresh.Core.Types.Data;
using Refresh.Core.Types.Matching;
using Refresh.Core.Types.Matching.Responses;
using Refresh.Database;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Users;

namespace RefreshTests.GameServer.Tests.Matching;

public class MatchingTests : GameServerTest
{
    private DataContext GetDataContext(GameDatabaseContext database, Token token, MatchService match)
    {
        return new DataContext
        {
            Database = database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            GuidChecker = null!,
            Token = token,
        };
    }

    [Test]
    public void CreatesRooms()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();

        SerializedRoomData roomData = new()
        {
            NatType = new List<NatType>
            {
                NatType.Open,
            },
        };

        GameUser user1 = context.CreateUser();
        GameUser user2 = context.CreateUser();

        Token token1 = context.CreateToken(user1);
        Token token2 = context.CreateToken(user2);

        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            GuidChecker = null!,
            Token = token1,
        }, config);
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!,
            Match = match,
            Token = token2,
            GuidChecker = null!,
        }, config);
        
        Assert.Multiple(() =>
        {
            GameRoom? room1;
            GameRoom? room2;
            
            Assert.That(room1 = match.RoomAccessor.GetRoomByUser(user1), Is.Not.Null);
            Assert.That(room2 = match.RoomAccessor.GetRoomByUser(user2), Is.Not.Null);
            
            Assert.That(match.RoomAccessor.GetRoomByUser(user1, token1.TokenPlatform, token1.TokenGame), Is.Not.Null);
            Assert.That(match.RoomAccessor.GetRoomByUser(user2, token2.TokenPlatform, token2.TokenGame), Is.Not.Null);
            
            Debug.Assert(room1 != null);
            Debug.Assert(room2 != null);
            
            Assert.That(room1.PlayerIds.Select(i => i.Id), Does.Not.Contain(user2.UserId));
            Assert.That(room2.PlayerIds.Select(i => i.Id), Does.Not.Contain(user1.UserId));
        });
    }
    
    [Test]
    public void DoesntMatchIfNoRooms()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();
        
        SerializedRoomData roomData = new()
        {
            NatType = new List<NatType>
            {
                NatType.Open,
            },
        };
        
        // Setup room
        GameUser user1 = context.CreateUser();
        Token token1 = context.CreateToken(user1);
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            GuidChecker = null!,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token1,
        }, config);
        
        // Tell user1 to try to find a room
        Response response = match.ExecuteMethod("FindBestRoom", new SerializedRoomData
        {
            NatType = new List<NatType>
            {
                NatType.Open,
            },
        }, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            GuidChecker = null!,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token1,
        }, config);

        // Deserialize the result
        List<SerializedStatusCodeMatchResponse> responseObjects =
            JsonConvert.DeserializeObject<List<SerializedStatusCodeMatchResponse>>(Encoding.UTF8.GetString(response.Data))!;

        //Make sure the only result is a 404 object
        Assert.That(responseObjects, Has.Count.EqualTo(1));
        Assert.That(response.StatusCode, Is.EqualTo(NotFound));
        Assert.That(responseObjects[0].StatusCode, Is.EqualTo(NotFound));
    }

    [Test]
    public void StrictNatCantJoinStrict()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();
        
        SerializedRoomData roomData = new()
        {
            Mood = (byte)RoomMood.AllowingAll, // Tells their rooms that they can be matched with each other
            NatType = new List<NatType>
            {
                NatType.Strict,
            },
        };
        
        // Setup rooms
        GameUser user1 = context.CreateUser();
        GameUser user2 = context.CreateUser();
        
        Token token1 = context.CreateToken(user1);
        Token token2 = context.CreateToken(user2);
        
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            GuidChecker = null!,
            Token = token1,
        }, config);
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!,
            Match = match,
            Token = token2,
            GuidChecker = null!,
        }, config);
        
        // Tell user2 to try to find a room
        Response response = match.ExecuteMethod("FindBestRoom", new SerializedRoomData { NatType = [NatType.Strict], }, new DataContext {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!,
            Match = match,
            GuidChecker = null!,
            Token = token2,
        }, config);
        
        //Deserialize the result
        List<SerializedStatusCodeMatchResponse> responseObjects =
            JsonConvert.DeserializeObject<List<SerializedStatusCodeMatchResponse>>(Encoding.UTF8.GetString(response.Data))!;

        //Make sure the only result is a 404 object
        Assert.That(responseObjects, Has.Count.EqualTo(1));
        Assert.That(response.StatusCode, Is.EqualTo(NotFound));
        Assert.That(responseObjects[0].StatusCode, Is.EqualTo(NotFound));
    }
    
    [Test]
    public void StrictNatCanJoinOpen()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();
        
        SerializedRoomData roomData = new()
        {
            Mood = (byte)RoomMood.AllowingAll, // Tells their rooms that they can be matched with each other
            NatType = new List<NatType>
            {
                NatType.Open,
            },
        };
        
        SerializedRoomData roomData2 = new()
        {
            Mood = (byte)RoomMood.AllowingAll, // Tells their rooms that they can be matched with each other
            NatType = new List<NatType>
            {
                NatType.Strict,
            },
        };
        
        // Setup rooms
        GameUser user1 = context.CreateUser();
        GameUser user2 = context.CreateUser();
        
        Token token1 = context.CreateToken(user1);
        Token token2 = context.CreateToken(user2);
        
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token1,
            GuidChecker = null!,
        }, config);
        match.ExecuteMethod("CreateRoom", roomData2, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!,
            Match = match,
            Token = token2, 
            GuidChecker = null!,
        }, config);
        
        // Tell user2 to try to find a room
        Response response = match.ExecuteMethod("FindBestRoom", new SerializedRoomData
        {
            NatType = new List<NatType> {
                NatType.Strict,
            },
        }, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token2,
            GuidChecker = null!,
        }, config);
        Assert.That(response.StatusCode, Is.EqualTo(OK));
    }

    [Test]
    public void MatchesPlayersTogether()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();
        
        SerializedRoomData roomData = new()
        {
            Mood = (byte)RoomMood.AllowingAll, // Tells their rooms that they can be matched with each other
            NatType = new List<NatType>
            {
                NatType.Open,
            },
        };
        
        // Setup rooms
        GameUser user1 = context.CreateUser();
        GameUser user2 = context.CreateUser();
        
        Token token1 = context.CreateToken(user1);
        Token token2 = context.CreateToken(user2);
        
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token1,
            GuidChecker = null!,
        }, config);
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!,
            Match = match,
            Token = token2,
            GuidChecker = null!,
        }, config);
        
        // Tell user2 to try to find a room
        Response response = match.ExecuteMethod("FindBestRoom", new SerializedRoomData
        {
            NatType = new List<NatType> {
                NatType.Open,
            },
        }, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token2,
            GuidChecker = null!,
        }, config);
        Assert.That(response.StatusCode, Is.EqualTo(OK));
    }

    [Test]
    public void HostCanSetPlayersInRoom()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();
        
        SerializedRoomData roomData = new()
        {
            Mood = (byte)RoomMood.AllowingAll, // Tells their rooms that they can be matched with each other
            NatType = new List<NatType>
            {
                NatType.Open,
            },
        };
        
        // Setup rooms
        GameUser user1 = context.CreateUser();
        GameUser user2 = context.CreateUser();
        
        Token token1 = context.CreateToken(user1);
        Token token2 = context.CreateToken(user2);
        
        context.Database.Refresh();
        
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token1,
            GuidChecker = null!,
        }, config);
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!,
            Match = match,
            Token = token2,
            GuidChecker = null!,
        }, config);
        
        // Get user1 and user2 in the same room
        roomData.Players = new List<string>
        {
            user1.Username,
            user2.Username,
        };

        match.ExecuteMethod("UpdatePlayersInRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token1,
            GuidChecker = null!,
        }, config);
        GameRoom? room = match.RoomAccessor.GetRoomByUser(user1);
        Assert.Multiple(() =>
        {
            Assert.That(room, Is.Not.Null);
            Assert.That(room!.PlayerIds, Has.Count.EqualTo(2));
            Assert.That(room.PlayerIds.FirstOrDefault(r => r.Id == user1.UserId), Is.Not.Null);
            Assert.That(room.PlayerIds.FirstOrDefault(r => r.Id == user2.UserId), Is.Not.Null);
        });
    }
    
    [Test]
    public void PlayersCanLeaveAndSplitIntoNewRoom()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();
        
        SerializedRoomData roomData = new()
        {
            Mood = (byte)RoomMood.AllowingAll, // Tells their rooms that they can be matched with each other
            NatType = new List<NatType>
            {
                NatType.Open,
            },
        };
        
        // Setup rooms
        GameUser user1 = context.CreateUser();
        GameUser user2 = context.CreateUser();
        
        Token token1 = context.CreateToken(user1);
        Token token2 = context.CreateToken(user2);
        
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!, //this isn't accessed by matching
            Match = match,
            Token = token1,
            GuidChecker = null!,
        }, config);
        match.ExecuteMethod("CreateRoom", roomData, new DataContext
        {
            Database = context.Database,
            Logger = Logger,
            DataStore = null!,
            Match = match,
            Token = token2,
            GuidChecker = null!,
        }, config);
        
        // Get user1 and user2 in the same room
        roomData.Players = new List<string>
        {
            user1.Username,
            user2.Username,
        };

        {
            match.ExecuteMethod("UpdatePlayersInRoom", roomData, new DataContext
            {
                Database = context.Database,
                Logger = Logger,
                DataStore = null!, //this isn't accessed by matching
                Match = match,
                Token = token1,
                GuidChecker = null!,
            }, config);
            GameRoom? user1Room = match.RoomAccessor.GetRoomByUser(user1);
            Assert.That(user1Room, Is.Not.Null);
            Assert.That(user1Room!.PlayerIds.FirstOrDefault(r => r.Id == user2.UserId), Is.Not.Null);
        }

        {
            match.ExecuteMethod("CreateRoom", roomData, new DataContext
            {
                Database = context.Database,
                Logger = Logger,
                DataStore = null!, //this isn't accessed by matching
                Match = match,
                Token = token2,
                GuidChecker = null!,
            }, config);
            GameRoom? user1Room = match.RoomAccessor.GetRoomByUser(user1);
            GameRoom? user2Room = match.RoomAccessor.GetRoomByUser(user2);
            Assert.That(user1Room, Is.Not.Null);
            Assert.That(user2Room, Is.Not.Null);
            Assert.That(user1Room!.PlayerIds.FirstOrDefault(r => r.Id == user2.UserId), Is.Null);
            Assert.That(user2Room!.PlayerIds.First().Id, Is.EqualTo(user2.UserId));
        }

    }
    
    [Test]
    public void DoesntMatchIfLookingForLevelWhenPod()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();
        
        SerializedRoomData roomData = new()
        {
            Mood = (byte)RoomMood.AllowingAll, // Tells their rooms that they can be matched with each other
            NatType = new List<NatType>
            {
                NatType.Open,
            },
            _Slot =
            [
                (int)RoomSlotType.Pod,
                0,
            ],
        };
        
        // Setup rooms
        GameUser user1 = context.CreateUser();
        GameUser user2 = context.CreateUser();
        
        Token token1 = context.CreateToken(user1);
        Token token2 = context.CreateToken(user2);

        match.ExecuteMethod("CreateRoom", roomData, this.GetDataContext(context.Database, token1, match), config);
        match.ExecuteMethod("CreateRoom", roomData, this.GetDataContext(context.Database, token2, match), config);
        
        // Tell user2 to try to find a room
        Response response = match.ExecuteMethod("FindBestRoom", new SerializedRoomData
        {
            NatType = new List<NatType> {
                NatType.Open,
            },
            _Slot =
            [
                (int)RoomSlotType.Online,
                1337,
            ],
        }, this.GetDataContext(context.Database, token2, match), config);
        Assert.That(response.StatusCode, Is.EqualTo(NotFound));
    }

    [Test]
    public void PlayerReportingSmallerRoomIsSplitFromOthers()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();

        GameUser host = context.CreateUser();
        GameUser guest = context.CreateUser();
        DataContext hostContext = this.GetDataContext(context.Database, context.CreateToken(host), match);
        DataContext guestContext = this.GetDataContext(context.Database, context.CreateToken(guest), match);

        match.ExecuteMethod("CreateRoom", new SerializedRoomData(), hostContext, config);
        match.ExecuteMethod("CreateRoom", new SerializedRoomData(), guestContext, config);
        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = [host.Username, guest.Username] }, hostContext, config);
        Assert.That(match.RoomAccessor.GetRoomByUser(host), Is.SameAs(match.RoomAccessor.GetRoomByUser(guest)));

        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = [guest.Username] }, guestContext, config);

        Assert.Multiple(() =>
        {
            Assert.That(match.RoomAccessor.GetRoomByUser(host)!.PlayerIds.Select(p => p.Username), Is.EqualTo(new[] { host.Username }));
            Assert.That(match.RoomAccessor.GetRoomByUser(guest)!.PlayerIds.Select(p => p.Username), Is.EqualTo(new[] { guest.Username }));
        });
    }

    [TestCase(TokenGame.LittleBigPlanetVita, TokenPlatform.Vita, OK)]
    [TestCase(TokenGame.LittleBigPlanet2, TokenPlatform.PS3, Unauthorized)]
    public void GuestUpdateDoesntChangeRoom(TokenGame game, TokenPlatform platform, HttpStatusCode expectedStatus)
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();

        GameUser host = context.CreateUser();
        GameUser guest = context.CreateUser();
        DataContext hostContext = this.GetDataContext(context.Database, context.CreateToken(host, TokenType.Game, game, platform), match);
        DataContext guestContext = this.GetDataContext(context.Database, context.CreateToken(guest, TokenType.Game, game, platform), match);

        match.ExecuteMethod("CreateRoom", new SerializedRoomData { _Slot = [(int)RoomSlotType.Online, 17], RoomState = RoomState.Loading }, hostContext, config);
        match.ExecuteMethod("CreateRoom", new SerializedRoomData(), guestContext, config);
        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = [host.Username, guest.Username] }, hostContext, config);

        Response response = match.ExecuteMethod("UpdateMyPlayerData", new SerializedRoomData
        {
            _Slot = [(int)RoomSlotType.Pod, 0],
            RoomState = RoomState.Idle,
        }, guestContext, config);

        GameRoom room = match.RoomAccessor.GetRoomByUser(guest)!;
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(expectedStatus));
            Assert.That(room.HostId.Id, Is.EqualTo(host.UserId));
            Assert.That(room.LevelType, Is.EqualTo(RoomSlotType.Online));
            Assert.That(room.LevelId, Is.EqualTo(17));
            Assert.That(room.RoomState, Is.EqualTo(RoomState.Loading));
        });
    }

    [Test]
    public void OfflinePlayerDoesntLeaveGhostRoomBehind()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();

        GameUser user = context.CreateUser();
        DataContext userContext = this.GetDataContext(context.Database, context.CreateToken(user), match);

        // Same sequence a Vita sends when going offline and then back online
        match.ExecuteMethod("CreateRoom", new SerializedRoomData(), userContext, config);
        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = ["Offline_Player"] }, userContext, config);
        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = ["Offline_Player"] }, userContext, config);
        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = [user.Username] }, userContext, config);

        List<GameRoom> rooms = match.RoomAccessor.GetAllRooms().ToList();
        Assert.That(rooms, Has.Count.EqualTo(1));
        Assert.That(rooms[0].PlayerIds.Select(p => p.Username), Is.EqualTo(new[] { user.Username }));
    }

    [Test]
    public void OfflinePlayerDoesntKeepRoomAliveWhenUserIsMoved()
    {
        using TestContext context = this.GetServer(false);
        GameServerConfig config = new();
        MatchService match = new(Logger);
        match.Initialize();

        GameUser host = context.CreateUser();
        GameUser guest = context.CreateUser();
        DataContext hostContext = this.GetDataContext(context.Database, context.CreateToken(host), match);
        DataContext guestContext = this.GetDataContext(context.Database, context.CreateToken(guest), match);

        match.ExecuteMethod("CreateRoom", new SerializedRoomData(), hostContext, config);
        match.ExecuteMethod("CreateRoom", new SerializedRoomData(), guestContext, config);
        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = ["Offline_Player"] }, guestContext, config);
        match.ExecuteMethod("UpdatePlayersInRoom", new SerializedRoomData { Players = [host.Username, guest.Username] }, hostContext, config);

        List<GameRoom> rooms = match.RoomAccessor.GetAllRooms().ToList();
        Assert.That(rooms, Has.Count.EqualTo(1));
        Assert.That(rooms[0].PlayerIds, Has.Count.EqualTo(2));
    }
}