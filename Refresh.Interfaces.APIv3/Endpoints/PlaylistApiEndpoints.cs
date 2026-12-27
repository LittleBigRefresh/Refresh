using AttribDoc.Attributes;
using Bunkum.Core;
using Bunkum.Core.Endpoints;
using Bunkum.Protocols.Http;
using Refresh.Common.Constants;
using Refresh.Core.Types.Data;
using Refresh.Database.Models;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Playlists;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes.Errors;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Playlists;
using Refresh.Core.Configuration;
using Refresh.Core.RateLimits.EndpointRateLimiting;
using Refresh.Common.Exceptions;
using Refresh.Core.Types.Assets.Validation;
using Refresh.Core.Helpers;
using Refresh.Core.Importing;
using Refresh.Core.Services;

namespace Refresh.Interfaces.APIv3.Endpoints;

public class PlaylistApiEndpoints : EndpointGroup
{
    private ApiError? ValidatePlaylist(ApiPlaylistCreationRequest body, DataContext dataContext, AssetImporter importer, AipiService? aipi)
    {
        // Validate icon if given
        if (body.Icon != null)
        {
            ValidatedAssetResult iconResult = ResourceValidationHelper.ValidateReference(new(body.Icon, dataContext, importer, aipi)
            {
                MustBeTexture = true,
                AssetContextTypeStr = "icon",
                GameToUseIn = TokenGame.LittleBigPlanet1, // icons are only shown in LBP1 and over API
            }, dataContext.Logger);
            body.Icon = iconResult.NewAssetRef;
            
            if (iconResult.Status != OK)
            {
                return new ApiError(iconResult.ErrorMessage ?? "There was an issue with your playlist icon", iconResult.Status);
            }
        }

        // Trim name and description
        if (body.Name != null && body.Name.Length > UgcLimits.TitleLimit) 
            body.Name = body.Name[..UgcLimits.TitleLimit];

        if (body.Description != null && body.Description.Length > UgcLimits.DescriptionLimit)
            body.Description = body.Description[..UgcLimits.DescriptionLimit];

        // Ensure the coordinates are in a valid range
        if (body.Location != null)
        {
            body.Location.X = Math.Clamp(body.Location.X, 0, ushort.MaxValue);
            body.Location.Y = Math.Clamp(body.Location.Y, 0, ushort.MaxValue);
        }

        return null;
    }

    [ApiV3Endpoint("playlists", HttpMethods.Post)]
    [DocSummary("Posts a new playlist")]
    [DocError(typeof(ApiValidationError), ApiValidationError.InvalidPlaylistIdWhen)]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.ParentPlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.NoPlaylistEditPermissionErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.IconMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.IconMustBeImageErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.InvalidTextureGuidErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.CreatePlaylist)]
    [DocQueryParam("parentId", "If set, the new playlist will be added to the playlist specified by ID here instead of the root playlist. "
        + "If the specified playlist doesn't exist or is not owned by the user calling this endpoint, nothing will happen.")]
    public ApiResponse<ApiGamePlaylistResponse> CreatePlaylist(RequestContext context, DataContext dataContext,
        GameUser user, ApiPlaylistCreationRequest body, RolePermissionsConfig config, AssetImporter importer, AipiService? aipi)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;
        
        EntityUploadRateLimitProperties uploadLimit = user.GetRolePermissionsForUser(config).PlaylistUploadRateLimit;
        if (uploadLimit.Enabled)
        {
            TimeSpan? rateLimitExpiresIn = dataContext.Database.GetRemainingTimeIfUploadRateLimitReached(user, GameDatabaseEntity.Playlist, uploadLimit.UploadQuota);
            if (rateLimitExpiresIn != null)
            {
                return new ApiValidationError
                (
                    $"You have created too many playlists recently! Your limit is {uploadLimit.UploadQuota} playlists per {uploadLimit.TimeSpanHours} hours. "+
                    $"Try again in {rateLimitExpiresIn.Value.Hours} hours and {rateLimitExpiresIn.Value.Minutes} minutes."
                );
            }
        }

        ApiError? error = this.ValidatePlaylist(body, dataContext, importer, aipi);
        if (error != null) return error;

        string? parentIdStr = context.QueryString.Get("parentId");
        GamePlaylist? parent;

        if (parentIdStr != null)
        {
            bool parsed = int.TryParse(parentIdStr, out int parentId);
            if (!parsed) return ApiValidationError.InvalidPlaylistId;

            parent = dataContext.Database.GetPlaylistById(parentId);
            if (parent == null) return ApiNotFoundError.ParentPlaylistMissingError;

            if (parent.PublisherId != user.UserId) 
                return ApiValidationError.NoPlaylistEditPermissionError;
        }
        else
        {
            // Get the root playlist. If the user has none yet, create a new one.
            parent = dataContext.Database.GetUserRootPlaylist(user) 
                ?? dataContext.Database.CreateRootPlaylist(user);
        }

        GamePlaylist playlist = dataContext.Database.CreatePlaylist(user, body, false);
        if (uploadLimit.Enabled)
        {
            dataContext.Database.IncrementUploadRateLimitForEntity(user, GameDatabaseEntity.Playlist, uploadLimit.TimeSpanHours);
        }
        dataContext.Database.AddPlaylistToPlaylist(playlist, parent);

        return ApiGamePlaylistResponse.FromOld(playlist, dataContext);
    }

    [ApiV3Endpoint("playlists/id/{id}", HttpMethods.Patch)]
    [DocSummary("Updates an existing playlist specified by ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.PlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.NoPlaylistEditPermissionErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.IconMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.IconMustBeImageErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.InvalidTextureGuidErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.UpdatePlaylistMetadata)]
    public ApiResponse<ApiGamePlaylistResponse> UpdatePlaylist(RequestContext context, DataContext dataContext,
        GameUser user, ApiPlaylistCreationRequest body, int id, RolePermissionsConfig config, AssetImporter importer, AipiService? aipi)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GamePlaylist? playlist = dataContext.Database.GetPlaylistById(id);
        if (playlist == null) return ApiNotFoundError.PlaylistMissingError;

        if (user.UserId != playlist.PublisherId) 
            return ApiValidationError.NoPlaylistEditPermissionError;

        ApiError? error = this.ValidatePlaylist(body, dataContext, importer, aipi);
        if (error != null) return error;

        playlist = dataContext.Database.UpdatePlaylist(playlist, body);
        return ApiGamePlaylistResponse.FromOld(playlist, dataContext);
    }

    [ApiV3Endpoint("playlists/id/{id}", HttpMethods.Delete)]
    [DocSummary("Deletes an existing playlist specified by ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.PlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.NoPlaylistDeletePermissionErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.DeletePlaylist)]
    public ApiOkResponse DeletePlaylist(RequestContext context, DataContext dataContext,
        GameUser user, int id)
    {
        GamePlaylist? playlist = dataContext.Database.GetPlaylistById(id);
        if (playlist == null) return ApiNotFoundError.PlaylistMissingError;

        if (user.UserId != playlist.PublisherId) 
            return ApiValidationError.NoPlaylistDeletePermissionError;

        dataContext.Database.DeletePlaylist(playlist);
        return new ApiOkResponse();
    }

    [ApiV3Endpoint("playlists/id/{id}"), Authentication(false)]
    [DocSummary("Gets a playlist specified by ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.PlaylistMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.ApiGetSinglePlaylist)]
    public ApiResponse<ApiGamePlaylistResponse> GetPlaylistById(RequestContext context, DataContext dataContext, int id)
    {
        GamePlaylist? playlist = dataContext.Database.GetPlaylistById(id);
        if (playlist == null) return ApiNotFoundError.PlaylistMissingError;

        return ApiGamePlaylistResponse.FromOld(playlist, dataContext);
    }

    [ApiV3Endpoint("playlists/id/{playlistId}/addLevel/id/{levelId}", HttpMethods.Post)]
    [DocSummary("Adds a level by ID to a playlist by ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.ParentPlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.NoPlaylistEditPermissionErrorWhen)]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.UpdatePlaylistContents)]
    public ApiOkResponse AddLevelToPlaylist(RequestContext context, DataContext dataContext,
        GameUser user, int playlistId, int levelId, RolePermissionsConfig config)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GamePlaylist? playlist = dataContext.Database.GetPlaylistById(playlistId);
        if (playlist == null) return ApiNotFoundError.ParentPlaylistMissingError;

        if (user.UserId != playlist.PublisherId) 
            return ApiValidationError.NoPlaylistEditPermissionError;

        GameLevel? level = dataContext.Database.GetLevelById(levelId);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        dataContext.Database.AddLevelToPlaylist(level, playlist);
        return new ApiOkResponse();
    }

    [ApiV3Endpoint("playlists/id/{playlistId}/removeLevel/id/{levelId}", HttpMethods.Post)]
    [DocSummary("Removes a level by ID from a playlist by ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.ParentPlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.NoPlaylistEditPermissionErrorWhen)]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.LevelMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.UpdatePlaylistContents)]
    public ApiOkResponse RemoveLevelFromPlaylist(RequestContext context, DataContext dataContext,
        GameUser user, int playlistId, int levelId, RolePermissionsConfig config)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GamePlaylist? playlist = dataContext.Database.GetPlaylistById(playlistId);
        if (playlist == null) return ApiNotFoundError.ParentPlaylistMissingError;

        if (user.UserId != playlist.PublisherId) 
            return ApiValidationError.NoPlaylistEditPermissionError;

        GameLevel? level = dataContext.Database.GetLevelById(levelId);
        if (level == null) return ApiNotFoundError.LevelMissingError;

        dataContext.Database.RemoveLevelFromPlaylist(level, playlist);
        return new ApiOkResponse();
    }

    [ApiV3Endpoint("playlists/id/{playlistId}/addPlaylist/id/{subPlaylistId}", HttpMethods.Post)]
    [DocSummary("Adds a playlist by ID to another playlist by ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.ParentPlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.NoPlaylistEditPermissionErrorWhen)]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.SubPlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.CannotAddPlaylistToItselfErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.SubPlaylistContainsParentErrorWhen)]
    [DocError(typeof(ApiInternalError), ApiInternalError.ValidationIsTakingTooLongErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.UpdatePlaylistContents)]
    public ApiOkResponse AddPlaylistToPlaylist(RequestContext context, DataContext dataContext,
        GameUser user, int playlistId, int subPlaylistId, RolePermissionsConfig config)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GamePlaylist? parent = dataContext.Database.GetPlaylistById(playlistId);
        if (parent == null) return ApiNotFoundError.ParentPlaylistMissingError;

        if (user.UserId != parent.PublisherId) 
            return ApiValidationError.NoPlaylistEditPermissionError;

        GamePlaylist? child = dataContext.Database.GetPlaylistById(subPlaylistId);
        if (child == null) return ApiNotFoundError.SubPlaylistMissingError;

        // Dont allow a playlist to be a child of itself
        if (child.PlaylistId == parent.PlaylistId)
            return ApiValidationError.CannotAddPlaylistToItselfError;
        
        try
        {
            // If adding this child will cause an infinite loop/recursion, cancel the request.
            if (parent.WillAddingChildCauseInfiniteLoop(child, dataContext.Database, context.Logger))
                return ApiValidationError.SubPlaylistContainsParentError;
        }
        catch (TakingTooLongException ex)
        {
            context.Logger.LogWarning(BunkumCategory.UserContent, $"{ex.GetType().Name} - {ex.Message}");
            return ApiInternalError.ValidationIsTakingTooLongError;
        }

        dataContext.Database.AddPlaylistToPlaylist(child, parent);
        return new ApiOkResponse();
    }

    [ApiV3Endpoint("playlists/id/{playlistId}/removePlaylist/id/{subPlaylistId}", HttpMethods.Post)]
    [DocSummary("Removes a playlist by ID from a playlist by ID")]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.ParentPlaylistMissingErrorWhen)]
    [DocError(typeof(ApiValidationError), ApiValidationError.NoPlaylistEditPermissionErrorWhen)]
    [DocError(typeof(ApiNotFoundError), ApiNotFoundError.SubPlaylistMissingErrorWhen)]
    [EndpointRateLimit(EndpointBucketId.UpdatePlaylistContents)]
    public ApiOkResponse RemovePlaylistFromPlaylist(RequestContext context, DataContext dataContext,
        GameUser user, int playlistId, int subPlaylistId, RolePermissionsConfig config)
    {
        if (user.IsWriteBlocked(config)) 
            return ApiAuthenticationError.ReadOnlyError;

        GamePlaylist? parent = dataContext.Database.GetPlaylistById(playlistId);
        if (parent == null) return ApiNotFoundError.ParentPlaylistMissingError;

        if (user.UserId != parent.PublisherId) 
            return ApiValidationError.NoPlaylistEditPermissionError;

        GamePlaylist? child = dataContext.Database.GetPlaylistById(subPlaylistId);
        if (child == null) return ApiNotFoundError.SubPlaylistMissingError;

        dataContext.Database.RemovePlaylistFromPlaylist(child, parent);
        return new ApiOkResponse();
    }
}