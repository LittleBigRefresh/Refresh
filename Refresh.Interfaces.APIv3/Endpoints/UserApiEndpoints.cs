using AttribDoc.Attributes;
using Bunkum.Core;
using Bunkum.Core.Endpoints;
using Bunkum.Core.Storage;
using Bunkum.Protocols.Http;
using Refresh.Common.Constants;
using Refresh.Core.Authentication.Permission;
using Refresh.Core.Configuration;
using Refresh.Core.RateLimits.EndpointRateLimiting;
using Refresh.Core.Services;
using Refresh.Core.Importing;
using Refresh.Core.Types.Assets.Validation;
using Refresh.Core.Helpers;
using Refresh.Core.Types.Data;
using Refresh.Database;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Pins;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.APIv3.Documentation.Descriptions;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes.Errors;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Users;
using Refresh.Interfaces.APIv3.Extensions;

namespace Refresh.Interfaces.APIv3.Endpoints;

public class UserApiEndpoints : EndpointGroup
{
    [ApiV3Endpoint("users/uuid/{uuid}")]
    [ApiV3Endpoint("users/name/{username}")]
    [ApiV3Endpoint("users/username/{username}")]
    [Authentication(false)]
    [DocSummary("Tries to find a user by name or UUID")]
    [DocError(typeof(ApiNotFoundError), "The user cannot be found")]
    [EndpointRateLimit(EndpointBucketId.ApiGetSingleUser)]
    public ApiResponse<ApiGameUserResponse> GetUser(RequestContext context, GameDatabaseContext database,
        string? uuid, string? username, DataContext dataContext)
    {
        // Allow case-insensitive lookup for this endpoint specifically
        GameUser? user = database.GetUserByUuidOrUsername(uuid, username, false);
        if(user == null) return ApiNotFoundError.UserMissingError;
        
        return ApiGameUserResponse.FromOld(user, dataContext);
    }

    [ApiV3Endpoint("users/uuid/{uuid}/heart", HttpMethods.Post)]
    [ApiV3Endpoint("users/name/{username}/heart", HttpMethods.Post)]
    [ApiV3Endpoint("users/username/{username}/heart", HttpMethods.Post)]
    [DocSummary("Hearts a user by their name or UUID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.UserMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.HeartUser)]
    public ApiOkResponse HeartUser(RequestContext context, GameDatabaseContext database,
        string? uuid, string? username, GameUser user, RolePermissionsConfig config)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GameUser? targetUser = database.GetUserByUuidOrUsername(uuid, username);
        if(targetUser == null) return ApiNotFoundError.UserMissingError;
        
        bool success = database.FavouriteUser(targetUser, user);

        // Only give pin if the user was hearted without having already been hearted.
        // Won't protect against spam, but this way the pin objective is more accurately implemented.
        if (success)
            database.IncrementUserPinProgress((long)ServerPins.HeartPlayerOnWebsite, 1, user, false, TokenPlatform.Website);

        return new ApiOkResponse();
    }

    [ApiV3Endpoint("users/uuid/{uuid}/unheart", HttpMethods.Post)]
    [ApiV3Endpoint("users/name/{username}/unheart", HttpMethods.Post)]
    [ApiV3Endpoint("users/username/{username}/unheart", HttpMethods.Post)]
    [DocSummary("Unhearts a user by their name or UUID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.UserMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.HeartUser)]
    public ApiOkResponse UnheartUser(RequestContext context, GameDatabaseContext database,
        string? uuid, string? username, GameUser user, RolePermissionsConfig config)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GameUser? targetUser = database.GetUserByUuidOrUsername(uuid, username);
        if(targetUser == null) return ApiNotFoundError.UserMissingError;
        
        database.UnfavouriteUser(targetUser, user);
        return new ApiOkResponse();
    }
    
    [ApiV3Endpoint("users/me"), MinimumRole(GameUserRole.Restricted)]
    [DocSummary("Returns your own user, provided you are authenticated")]
    [DocError(typeof(ApiAuthenticationError), "You are not authenticated")]
    [EndpointRateLimit(EndpointBucketId.ApiGetOwnUser)]
    public ApiResponse<ApiExtendedGameUserResponse> GetMyUser(RequestContext context, GameUser? user,
        GameDatabaseContext database, IDataStore dataStore, DataContext dataContext)
    {
        if (user == null) return ApiAuthenticationError.NotAuthenticated;
        return ApiExtendedGameUserResponse.FromOld(user, dataContext);
    }
    
    [ApiV3Endpoint("users/me", HttpMethods.Patch)]
    [DocSummary("Updates your profile with the given data")]
    [EndpointRateLimit(EndpointBucketId.UpdateUser)]
    public ApiResponse<ApiExtendedGameUserResponse> UpdateUser(RequestContext context, GameDatabaseContext database,
        GameUser user, ApiUpdateUserRequest body, IDataStore dataStore, DataContext dataContext, IntegrationConfig integrationConfig,
        SmtpService smtpService, AssetImporter importer, AipiService? aipi)
    {
        // Only validate icons if they should be updated, and they've actually changed
        if (body.IconHash != null && body.IconHash != user.IconHash)
        {
            ValidatedAssetResult iconResult = ResourceValidationHelper.ValidateReference(new(body.IconHash, dataContext, importer, aipi)
            {
                MustBeTexture = true,
                AssetContextTypeStr = "main avatar",
                GameToUseIn = TokenGame.LittleBigPlanet1, // any mainline game is fine here theoretically
            }, context.Logger);
            body.IconHash = iconResult.NewAssetRef;
            
            if (iconResult.Status != OK)
            {
                return new ApiError(iconResult.ErrorMessage ?? "There was an issue with your new main avatar", iconResult.Status);
            }
        }

        if (body.VitaIconHash != null && body.VitaIconHash != user.VitaIconHash)
        {
            ValidatedAssetResult iconResult = ResourceValidationHelper.ValidateReference(new(body.VitaIconHash, dataContext, importer, aipi)
            {
                MustBeTexture = true,
                AssetContextTypeStr = "vita avatar",
                GameToUseIn = TokenGame.LittleBigPlanetVita,
            }, context.Logger);
            body.VitaIconHash = iconResult.NewAssetRef;
            
            if (iconResult.Status != OK)
            {
                return new ApiError(iconResult.ErrorMessage ?? "There was an issue with your new vita avatar", iconResult.Status);
            }
        }

        if (body.BetaIconHash != null && body.BetaIconHash != user.BetaIconHash)
        {
            ValidatedAssetResult iconResult = ResourceValidationHelper.ValidateReference(new(body.BetaIconHash, dataContext, importer, aipi)
            {
                MustBeTexture = true,
                AssetContextTypeStr = "beta build avatar",
                GameToUseIn = TokenGame.BetaBuild,
            }, context.Logger);
            body.BetaIconHash = iconResult.NewAssetRef;
            
            if (iconResult.Status != OK)
            {
                return new ApiError(iconResult.ErrorMessage ?? "There was an issue with your new beta build avatar", iconResult.Status);
            }
        }

        // TODO update email separately, before validating profile update
        // TODO move this to a separate endpoint in APIv4
        if (body.EmailAddress != null && !smtpService.CheckEmailDomainValidity(body.EmailAddress))
            return ApiValidationError.EmailDoesNotActuallyExistError;
        
        // Trim description
        if (body.Description != null && body.Description.Length > UgcLimits.DescriptionLimit)
            body.Description = body.Description[..UgcLimits.DescriptionLimit];

        database.UpdateUserData(user, body);
        return ApiExtendedGameUserResponse.FromOld(user, dataContext);
    }
}