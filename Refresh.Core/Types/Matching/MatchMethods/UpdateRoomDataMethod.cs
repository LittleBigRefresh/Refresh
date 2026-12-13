using Bunkum.Core;
using Bunkum.Core.Responses;
using Refresh.Core.Configuration;
using Refresh.Core.Types.Data;
using Refresh.Database.Models.Authentication;

namespace Refresh.Core.Types.Matching.MatchMethods;

public class UpdateRoomDataMethod : IMatchMethod
{
    public IEnumerable<string> MethodNames => new[] { "UpdateMyPlayerData" };

    public Response Execute(DataContext dataContext, SerializedRoomData body, GameServerConfig gameServerConfig)
    {
        GameRoom room = dataContext.Match.GetOrCreateRoomByPlayer(dataContext.User!, dataContext.Platform, dataContext.Game, body.NatType == null ? NatType.Open : body.NatType[0], body.PassedNoJoinPoint);

        // By design, only the host may change the room's data, but Vita guests also constantly send this update regularly
        // while in a room and after leaving too. Since it's expected behavior, just acknowledge it to prevent retries.
        if (room.HostId.Id != dataContext.User!.UserId)
            return dataContext.Game == TokenGame.LittleBigPlanetVita ? OK : Unauthorized;

        if (body.RoomState != null) room.RoomState = body.RoomState.Value;

        // Players cannot be in multiple levels at once
        if (body.Slots.Count > 1)
        {
            dataContext.Logger.LogWarning(BunkumCategory.Matching, "Received update room request with multiple slots, rejecting");
            return BadRequest;
        }

        foreach (List<int> slot in body.Slots)
        {
            if (slot.Count != 2)
            {
                dataContext.Logger.LogWarning(BunkumCategory.Matching, "Received request with invalid slot, rejecting.");
                return BadRequest;
            }

            room.LevelType = (RoomSlotType)slot[0];
            room.LevelId = slot[1];
        }

        byte? mood = body.HostMood ?? body.Mood;
        if (mood != null)
        {
            room.RoomMood = (RoomMood)mood;
        }

        if (body.PassedNoJoinPoint != null)
        {
            room.PassedNoJoinPoint = body.PassedNoJoinPoint.Value;
        }

        dataContext.Match.RoomAccessor.UpdateRoom(room);
        dataContext.Database.UpdatePlayTimeOnUserMetric(dataContext.User!, dataContext.Game!, dataContext.Platform!);

        return OK;
    }
}