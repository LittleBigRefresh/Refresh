using Refresh.Core.Types.Data;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Interfaces.APIv3.Extensions;

namespace Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Levels;

[JsonObject(NamingStrategyType = typeof(CamelCaseNamingStrategy))]
public class ApiGameLevelResponse : IApiResponse, IDataConvertableFrom<ApiGameLevelResponse, GameLevel>
{
    public required int LevelId { get; set; }
    public required string Title { get; set; }
    public required string IconHash { get; set; }

    public static ApiGameLevelResponse? FromOld(GameLevel? level, DataContext dataContext)
    {
        if (level == null) return null;

        return new ApiGameLevelResponse
        {
            LevelId = level.LevelId,
            Title = level.Title,
            IconHash = level.GetIconHash(dataContext),
        };
    }

    public static IEnumerable<ApiGameLevelResponse> FromOldList(IEnumerable<GameLevel> oldList, DataContext dataContext)
        => oldList.Select(old => FromOld(old, dataContext)).ToList()!;
}