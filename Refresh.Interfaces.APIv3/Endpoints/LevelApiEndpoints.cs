using AttribDoc.Attributes;
using Bunkum.Core;
using Bunkum.Core.Endpoints;
using Bunkum.Core.Storage;
using Bunkum.Protocols.Http;
using Refresh.Common.Constants;
using Refresh.Common.Verification;
using Refresh.Core.Authentication.Permission;
using Refresh.Core.Configuration;
using Refresh.Core.RateLimits.EndpointRateLimiting;
using Refresh.Core.Services;
using Refresh.Core.Types.Data;
using Refresh.Core.Types.Assets.Validation;
using Refresh.Core.Helpers;
using Refresh.Core.Importing;
using Refresh.Database;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Pins;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes.Errors;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Levels;
using Refresh.Interfaces.APIv3.Extensions;

namespace Refresh.Interfaces.APIv3.Endpoints;

public class LevelApiEndpoints : EndpointGroup
{
    [ApiV3Endpoint("levels/id/{id}"), Authentication(false)]
    [DocSummary("Gets an individual level by a numerical ID")]
    [DocError(typeof(ApiNotFoundError), "The level cannot be found")]
    [EndpointRateLimit(EndpointBucketId.ApiGetSingleLevel)]
    public ApiResponse<ApiGameLevelResponse> GetLevelById(RequestContext context, GameDatabaseContext database,
        IDataStore dataStore,
        [DocSummary("The ID of the level")] int id, DataContext dataContext)
    {
        GameLevel? level = database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;
        
        return ApiGameLevelResponse.FromOld(level, dataContext);
    }
    
    [ApiV3Endpoint("levels/hash/{hash}"), Authentication(false)]
    [DocSummary("Gets an individual level by the level's RootResource hash")]
    [DocError(typeof(ApiNotFoundError), "The level cannot be found")]
    [EndpointRateLimit(EndpointBucketId.ApiGetSingleLevel)]
    public ApiResponse<ApiGameLevelResponse> GetLevelByRootResource(RequestContext context, GameDatabaseContext database,
        IDataStore dataStore,
        [DocSummary("The RootResource hash of the level")] string hash, DataContext dataContext)
    {
        GameLevel? level = database.GetLevelByRootResource(hash);
        if (level == null) return ApiNotFoundError.LevelMissingError;
        
        return ApiGameLevelResponse.FromOld(level, dataContext);
    }
    
    [ApiV3Endpoint("levels/id/{id}", HttpMethods.Patch)]
    [DocSummary("Edits a level by the level's numerical ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [DocError(typeof(ApiAuthenticationError), ApiAuthenticationError.NoPermissionsForObjectWhen)]
    [EndpointRateLimit(EndpointBucketId.ApiEditLevel)]
    public ApiResponse<ApiGameLevelResponse> EditLevelById(RequestContext context, GameUser user,
        [DocSummary("The ID of the level")] int id, ApiEditLevelRequest body, DataContext dataContext, RolePermissionsConfig config,
        AssetImporter importer, AipiService? aipi)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GameLevel? level = dataContext.Database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;
        
        if (level.Publisher?.UserId != dataContext.User!.UserId) 
            return ApiAuthenticationError.NoPermissionsForObject;

        // Only validate icon if it should be updated, and it has actually changed
        if (body.IconHash != null && body.IconHash != level.IconHash)
        {
            ValidatedAssetResult iconResult = ResourceValidationHelper.ValidateReference(new(body.IconHash, dataContext, importer, aipi)
            {
                MustBeTexture = true,
                AssetContextTypeStr = "icon",
                GameToUseIn = level.GameVersion, // Only allow icons which are valid in this level's game
            }, context.Logger);
            body.IconHash = iconResult.NewAssetRef;
            
            if (iconResult.Status != OK)
            {
                return new ApiError(iconResult.ErrorMessage ?? "There was an issue with your new level icon", iconResult.Status);
            }
        }
        
        // Trim title and description
        if (body.Title != null && body.Title.Length > UgcLimits.TitleLimit) 
            body.Title = body.Title[..UgcLimits.TitleLimit];

        if (body.Description != null && body.Description.Length > UgcLimits.DescriptionLimit)
            body.Description = body.Description[..UgcLimits.DescriptionLimit];
        
        level = dataContext.Database.UpdateLevel(body, level, dataContext.User);

        return ApiGameLevelResponse.FromOld(level, dataContext);
    }

    [ApiV3Endpoint("levels/id/{id}", HttpMethods.Delete)]
    [DocSummary("Deletes a level by the level's numerical ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [DocError(typeof(ApiAuthenticationError), ApiAuthenticationError.NoPermissionsForObjectWhen)]
    [EndpointRateLimit(EndpointBucketId.DeleteLevel)]
    public ApiOkResponse DeleteLevelById(RequestContext context, GameDatabaseContext database, GameUser user, DataContext dataContext,
        [DocSummary("The ID of the level")] int id)
    {
        GameLevel? level = database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        if (level.Publisher?.UserId != user.UserId) 
            return ApiAuthenticationError.NoPermissionsForObject;

        database.DeleteLevel(level);

        return new ApiOkResponse();
    }

    [ApiV3Endpoint("levels/id/{id}/setAsOverride", HttpMethods.Post)]
    [DocSummary("Marks the level to show in the next slot list gotten from the game")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.ApiOverrideLevel)]
    public ApiOkResponse SetLevelAsOverrideById(RequestContext context, 
        GameDatabaseContext database, 
        GameUser user, 
        PlayNowService overrideService,
        [DocSummary("The ID of the level")] int id)
    {
        GameLevel? level = database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        // TODO: return whether or not the presence server was used
        overrideService.PlayNowLevel(user, level);
        
        return new ApiOkResponse();
    }
    
    [ApiV3Endpoint("levels/hash/{hash}/setAsOverride", HttpMethods.Post)]
    [DocSummary("Marks the level hash to show in the next slot list gotten from the game")]
    [DocError(typeof(ApiValidationError), ApiValidationError.HashInvalidErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.ApiOverrideLevel)]
    public ApiOkResponse SetLevelAsOverrideByHash(RequestContext context, GameDatabaseContext database, GameUser user,
        PlayNowService service, PresenceService presenceService, [DocSummary("The hash of level root resource")] string hash)
    {
        if (!CommonPatterns.Sha1Regex().IsMatch(hash)) 
            return ApiValidationError.HashInvalidError;

        // TODO: return whether presence/hash play now was used
        service.PlayNowHash(user, hash);
        
        return new ApiOkResponse();
    }


    [ApiV3Endpoint("levels/id/{id}/relations"), MinimumRole(GameUserRole.Restricted)]
    [DocSummary("Gets your relations to a level by it's ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.ApiGetOwnRelationsToLevel)]
    public ApiResponse<ApiGameLevelOwnRelationsResponse> GetLevelRelationsOfUser(RequestContext context, DataContext dataContext, GameUser user,
        [DocSummary("The ID of the level")] int id)
    {
        GameLevel? level = dataContext.Database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        return ApiGameLevelOwnRelationsResponse.FromOld(level, dataContext);
    }

    [ApiV3Endpoint("levels/id/{id}/heart", HttpMethods.Post)]
    [DocSummary("Adds a specific level by its ID to your hearted levels")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.HeartLevel)]
    public ApiOkResponse HeartLevel(RequestContext context, GameDatabaseContext database, GameUser user,
        [DocSummary("The ID of the level")] int id, DataContext dataContext, RolePermissionsConfig config) 
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GameLevel? level = database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        database.FavouriteLevel(level, user);
        return new ApiOkResponse();
    }

    [ApiV3Endpoint("levels/id/{id}/unheart", HttpMethods.Post)]
    [DocSummary("Removes a specific level by its ID from your hearted levels")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.HeartLevel)]
    public ApiOkResponse UnheartLevel(RequestContext context, GameDatabaseContext database, GameUser user,
        [DocSummary("The ID of the level")] int id, DataContext dataContext, RolePermissionsConfig config) 
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;
        
        GameLevel? level = database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        database.UnfavouriteLevel(level, user);
        return new ApiOkResponse();
    }

    [ApiV3Endpoint("levels/id/{id}/queue", HttpMethods.Post)]
    [DocSummary("Adds a specific level by its ID to your queue")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.QueueLevel)]
    public ApiOkResponse QueueLevel(RequestContext context, GameDatabaseContext database, GameUser user,
        [DocSummary("The ID of the level")] int id, DataContext dataContext) 
    {
        GameLevel? level = database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        bool success = database.QueueLevel(level, user);

        // Only give pin if the level was queued without having already been queued.
        // Won't protect against spam, but this way the pin objective is more accurately implemented.
        if (success)
            database.IncrementUserPinProgress((long)ServerPins.QueueLevelOnWebsite, 1, user, false, TokenPlatform.Website);

        return new ApiOkResponse();
    }

    [ApiV3Endpoint("levels/id/{id}/dequeue", HttpMethods.Post)]
    [DocSummary("Removes a specific level by its ID from your queue")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.QueueLevel)]
    public ApiOkResponse DequeueLevel(RequestContext context, GameDatabaseContext database, GameUser user,
        [DocSummary("The ID of the level")] int id, DataContext dataContext) 
    {
        GameLevel? level = database.GetLevelById(id);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        database.DequeueLevel(level, user);
        return new ApiOkResponse();
    }

    [ApiV3Endpoint("levels/queued/clear", HttpMethods.Post)]
    [DocSummary("Clears your level queue")]
    [EndpointRateLimit(EndpointBucketId.QueueLevel)]
    public ApiOkResponse ClearQueuedLevels(RequestContext context, GameDatabaseContext database,
        GameUser user, DataContext dataContext) 
    {
        database.ClearQueue(user);
        return new ApiOkResponse();
    }
}