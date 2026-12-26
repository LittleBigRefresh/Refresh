using System.Collections.Frozen;
using System.Reflection;
using Bunkum.Core;
using Bunkum.Core.Responses;
using Bunkum.Core.Services;
using Bunkum.Listener.Protocol;
using NotEnoughLogs;
using Refresh.Core.Configuration;
using Refresh.Core.Types.Data;
using Refresh.Core.Types.Matching;
using Refresh.Core.Types.Matching.MatchMethods;
using Refresh.Core.Types.Matching.Responses;
using Refresh.Core.Types.Matching.RoomAccessors;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Users;

namespace Refresh.Core.Services;

public partial class MatchService : EndpointService
{
    private FrozenSet<IMatchMethod> _matchMethods = null!; // initialized in Initialize()

    public MatchService(Logger logger, GameServerConfig? config = null) : base(logger)
    {
        this._config = config ?? new GameServerConfig();
    }

    public IRoomAccessor RoomAccessor { get; private set; } = null!; //initialized in Initialize()

    private readonly GameServerConfig _config;

    public GameRoom GetOrCreateRoomByPlayer(
        GameUser player,
        TokenPlatform platform,
        TokenGame game,
        NatType natType,
        bool? passedNoJoinPoint = null)
    {
        GameRoom? room = this.RoomAccessor.GetRoomByUser(player, platform, game);

        // ReSharper disable once ConvertIfStatementToNullCoalescingExpression
        if (room == null)
            room = this.CreateRoomByPlayer(player, platform, game, natType, passedNoJoinPoint);

        return room;
    }

    public GameRoom CreateRoomByPlayer(
        GameUser player,
        TokenPlatform platform,
        TokenGame game,
        NatType natType,
        bool? passedNoJoinPoint = null)
    {
        GameRoom room = new(player, platform, game, natType, passedNoJoinPoint);
        this.RoomAccessor.AddRoom(room);
        return room;
    }

    public GameRoom SplitUserIntoNewRoom(
        GameUser player,
        TokenPlatform platform,
        TokenGame game,
        NatType natType,
        bool? passedNoJoinPoint = null)
    {
        GameRoom? room = this.RoomAccessor.GetRoomByUser(player, platform, game);
        if (room == null)
        {
            return this.CreateRoomByPlayer(player, platform, game, natType, passedNoJoinPoint);
        }

        // Remove player from old room
        this.RemovePlayerFromRoom(player, room);

        return this.CreateRoomByPlayer(player, platform, game, natType, passedNoJoinPoint);
    }

    private void RemovePlayerFromRoom(GameUser player, GameRoom room)
    {
        int removed = room.PlayerIds.RemoveAll(i => i.Id == player.UserId);
        if (removed == 0) return;

        // Players without an account can't keep a room alive by themselves. Empty rooms are cleaned up by the room accessor.
        if (room.PlayerIds.All(i => i.Id == null))
            room.PlayerIds.Clear();

        this.RoomAccessor.UpdateRoom(room);
    }

    public int GetPlayerCountForLevel(RoomSlotType type, int id)
    {
        return this.RoomAccessor.GetRoomsInLevel(type, id).Sum(r => r.PlayerIds.Count);
    }

    public void AddPlayerToRoom(GameUser player, GameRoom targetRoom, TokenPlatform platform, TokenGame game)
    {
        GameRoom? playersRoom = this.RoomAccessor.GetRoomByUser(player, platform, game);
        if (playersRoom == null) return; // TODO: error?
        if (targetRoom == playersRoom) return;

        foreach (GameRoom room in this.RoomAccessor.GetAllRooms())
        {
            this.RemovePlayerFromRoom(player, room);
        }
        targetRoom.PlayerIds.Add(new GameRoomPlayer(player.Username, player.UserId));
        this.RoomAccessor.UpdateRoom(targetRoom);
    }

    public void AddPlayerToRoom(string username, GameRoom targetRoom)
    {
        foreach (GameRoom room in this.RoomAccessor.GetAllRooms())
        {
            int removed = room.PlayerIds.RemoveAll(i => i.Username == username);
            if (removed > 0) this.RoomAccessor.UpdateRoom(room);
        }
        targetRoom.PlayerIds.Add(new GameRoomPlayer(username, null));
        this.RoomAccessor.UpdateRoom(targetRoom);
    }

    public override void Initialize()
    {
        // TODO: discover match methods via source generation
        List<Type> matchMethodTypes = Assembly.GetExecutingAssembly()
            .GetTypes()
            .Where(t => t.IsAssignableTo(typeof(IMatchMethod)) && t != typeof(IMatchMethod))
            .ToList();

        List<IMatchMethod> matchMethods = new(matchMethodTypes.Count);

        foreach (Type type in matchMethodTypes)
        {
            string name = type.Name.Substring(0, type.Name.IndexOf("Method", StringComparison.Ordinal));
            this.Logger.LogTrace(BunkumCategory.Service, "Found {0} '{1}'", nameof(IMatchMethod), name);

            matchMethods.Add((IMatchMethod)Activator.CreateInstance(type)!);
        }

        this._matchMethods = matchMethods.ToFrozenSet();
        this.Logger.LogDebug(BunkumCategory.Service, "Discovered {0} match method types", this._matchMethods.Count);

        if (this._config.PermitShowingOnlineUsers)
            this.RoomAccessor = new InMemoryRoomAccessor(this.Logger);
        else
            this.RoomAccessor = new NullRoomAccessor();
    }

    private IMatchMethod? TryGetMatchMethod(string method)
        => this._matchMethods.FirstOrDefault(m => m.MethodNames.Contains(method));

    public Response ExecuteMethod(string methodStr, SerializedRoomData roomData, DataContext dataContext, GameServerConfig gameServerConfig)
    {
        IMatchMethod? method = this.TryGetMatchMethod(methodStr);
        if (method == null) return BadRequest;

        Response response = method.Execute(dataContext, roomData, gameServerConfig);

        // If there's a response data specified, then there's nothing more we need to do
        if (response.Data.Length != 0)
            return response;

        // If there's no response body, then we need to make our own using the status code
        SerializedStatusCodeMatchResponse status = new(response.StatusCode);

        List<object> responseData = [status];

        response = new Response(responseData, ContentType.Json, response.StatusCode);

        return response;
    }
}