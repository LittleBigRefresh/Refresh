using Bunkum.Core.Responses;
using Refresh.Core.Configuration;
using Refresh.Core.Types.Data;
using Refresh.Database.Models.Users;

namespace Refresh.Core.Types.Matching.MatchMethods;

public class UpdatePlayersInRoomMethod : IMatchMethod
{
    public IEnumerable<string> MethodNames => new[] { "UpdatePlayersInRoom" };

    public Response Execute(DataContext dataContext, SerializedRoomData body, GameServerConfig gameServerConfig)
    {
        if (body.Players == null) return BadRequest;

        NatType natType = body.NatType == null ? NatType.Open : body.NatType[0];
        GameRoom room = dataContext.Match.GetOrCreateRoomByPlayer(dataContext.User!, dataContext.Platform, dataContext.Game, natType, body.PassedNoJoinPoint);

        // The room host constantly reports all players still in the room, this is also triggered when someone leaves.
        // That means that if a player is not in the list anymore they simply left the room.
        bool splitFromOthers = room.PlayerIds.Any(p => p.Id != null && p.Id != dataContext.User!.UserId && !body.Players.Contains(p.Username));
        if (splitFromOthers)
        {
            room = dataContext.Match.SplitUserIntoNewRoom(dataContext.User!, dataContext.Platform, dataContext.Game, natType, body.PassedNoJoinPoint);
        }
        // Players without an account (e.g. the game "Offline_Player" placeholder) can't leave by themselves, just drop them.
        else if (room.PlayerIds.RemoveAll(p => p.Id == null && !body.Players.Contains(p.Username)) > 0)
        {
            dataContext.Match.RoomAccessor.UpdateRoom(room);
        }

        foreach (string playerUsername in body.Players)
        {
            GameUser? player = dataContext.Database.GetUserByUsername(playerUsername);

            if (player != null)
                dataContext.Match.AddPlayerToRoom(player, room, dataContext.Platform, dataContext.Game);
            else
                dataContext.Match.AddPlayerToRoom(playerUsername, room);
        }

        dataContext.Database.UpdatePlayTimeOnUserMetric(dataContext.User!, dataContext.Game!, dataContext.Platform!);
        return OK;
    }
}