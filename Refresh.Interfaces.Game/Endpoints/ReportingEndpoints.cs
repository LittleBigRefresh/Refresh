using System.Drawing;
using Bunkum.Core;
using Bunkum.Core.Endpoints;
using Bunkum.Core.Responses;
using Bunkum.Listener.Protocol;
using Bunkum.Protocols.Http;
using Refresh.Common.Constants;
using Refresh.Common.Time;
using Refresh.Core.Authentication.Permission;
using Refresh.Core.Configuration;
using Refresh.Core.RateLimits.EndpointRateLimiting;
using Refresh.Core.Services;
using Refresh.Core.Importing;
using Refresh.Core.Helpers;
using Refresh.Core.Types.Assets.Validation;
using Refresh.Core.Types.Data;
using Refresh.Database;
using Refresh.Database.Models;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Photos;
using Refresh.Database.Models.Relations;
using Refresh.Database.Models.Reports;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.Game.Types.Report;

namespace Refresh.Interfaces.Game.Endpoints; 

public class ReportingEndpoints : EndpointGroup 
{
    // TODO: LBP1 beta builds upload all related assets after sending the report itself to this endpoint, handle that case
    [GameEndpoint("grief", HttpMethods.Post, ContentType.Xml)]
    [RequireEmailVerified]
    [EndpointRateLimit(EndpointBucketId.GameUploadGriefReport)]
    public Response UploadReport(RequestContext context, GameDatabaseContext database, SerializedGriefReport body, GameUser user,
        IDateTimeProvider time, Token token, RolePermissionsConfig config, DataContext dataContext, AssetImporter importer, AipiService? aipi)
    {
        if (user.IsWriteBlocked(config))
            return Unauthorized;
        
        GameLevel? level = database.GetLevelByIdAndType(body.LevelType, body.LevelId);
        Size imageSize;
        switch (token.TokenGame)
        {
            case TokenGame.LittleBigPlanet1:
            case TokenGame.LittleBigPlanet2:
            case TokenGame.LittleBigPlanet3:
            case TokenGame.BetaBuild:
                imageSize = new Size(640, 360);
                break;
            case TokenGame.LittleBigPlanetVita:
                imageSize = new Size(512, 290);
                break;
            case TokenGame.LittleBigPlanetPSP:
                imageSize = new Size(480, 272);
                break;
            case TokenGame.Website:
            default:
                context.Logger.LogWarning(BunkumCategory.Game, $"User {user} tried to upload grief report with invalid token type {token.TokenGame}!");
                return BadRequest;
        }
        
        string jpegHash = body.JpegHash;

        //Basic validation
        if (body.Players is { Length: > 4 } || body.ScreenElements is { Player.Length: > 4 })
            // Return OK on PSP, since if we dont, it will error when trying to access the community moon and soft-lock the save file
            return context.IsPSP() ? OK : BadRequest;
        
        // Ensure the image has been uploaded and is valid.
        // If this is a photo redirect, also use AIPI, otherwise don't, because the user shouldn't be punished because of AIPI
        // finding something forbidden in their report screenshot. No need to validate level hashes.
        ValidatedAssetResult photoResult = ResourceValidationHelper.ValidateReference(new(jpegHash, dataContext, importer,
            user.RedirectGriefReportsToPhotos ? aipi : null)
        {
            MayBeBlank = false,
            MayBeGuid = false,
            MustBeTexture = true,
            AssetContextTypeStr = "report screenshot",
            MustBeInDataStoreIfHash = true // TODO LBP1 beta builds upload reports before dependencies, handle that case
        }, context.Logger);

        jpegHash = photoResult.NewAssetRef;

        if (photoResult.Status != OK)
        {
            if (photoResult.ErrorMessage != null) database.AddErrorNotification("Grief report upload failed", photoResult.ErrorMessage, user);
            return photoResult.Status;
        }

        if (user.RedirectGriefReportsToPhotos)
        {
            // Don't allow duplicate photos via this endpoint
            if (database.GetPhotoByAnyHash(jpegHash, jpegHash, jpegHash, null) != null)
            {
                database.AddErrorNotification("Report to Photo redirection failed", "The photo already exists on the server", user);
                return BadRequest;
            }

            // Since we are redirecting to GamePhotos, enforce our photo limit
            EntityUploadRateLimitProperties uploadLimit = user.GetRolePermissionsForUser(config).PhotoUploadRateLimit;
            if (uploadLimit.Enabled)
            {
                TimeSpan? rateLimitExpiresIn = database.GetRemainingTimeIfUploadRateLimitReached(user, GameDatabaseEntity.Photo, uploadLimit.UploadQuota);
                if (rateLimitExpiresIn != null)
                {
                    dataContext.Database.AddErrorNotification
                    (
                        "Report to Photo redirection failed",
                        $"You have uploaded too many photos recently! Your limit is {uploadLimit.UploadQuota} photos per {uploadLimit.TimeSpanHours} hours. " +
                        $"Try again in {rateLimitExpiresIn.Value.Hours} hours and {rateLimitExpiresIn.Value.Minutes} minutes.", 
                        user
                    );
                    return Unauthorized;
                }
            }

            List<SerializedPhotoSubject> subjects = new();
            if (body.Players != null)
                subjects.AddRange(body.Players.Select(player => new SerializedPhotoSubject
                {
                    Username = player.Username,
                    DisplayName = player.Username,
                    BoundsList = player.Rectangle == null ? null : NormalizeRectangle(player.Rectangle, imageSize),
                }));

            database.UploadPhoto(new SerializedPhoto
            {
                Timestamp = time.TimestampSeconds,
                AuthorName = user.Username,
                SmallHash = jpegHash,
                MediumHash = jpegHash,
                LargeHash = jpegHash,
                PlanHash = "0",
                Level = new SerializedPhotoLevel
                {
                    LevelId = body.LevelId,
                    Title = level?.Title ?? "",
                    Type = body.LevelType
                },
                PhotoSubjects = subjects,
            }, subjects, user, level);

            if (uploadLimit.Enabled)
            {
                database.IncrementUploadRateLimitForEntity(user, GameDatabaseEntity.Photo, uploadLimit.TimeSpanHours);
            }
        
            return OK; // just upload photo
        }

        // Don't allow reports with duplicate screenshot either
        if (database.GetReportByScreenshotHash(jpegHash) != null)
        {
            database.AddErrorNotification("Grief report upload failed", "A report with this screenshot already exists on the server", user);
            return BadRequest;
        }
        
        // create report //

        string marqeeRect = body.Marqee == null ? string.Empty : NormalizeRectangle(body.Marqee.Rect, imageSize);

        List<ReportPlayerRelation> players = new();
        if (body.Players != null)
        {
            // We don't preserve player numbers since bugged or forged requests could cause issues otherwise,
            // but we will still use them to preserve the player order, for our own player numbers.
            int newPlayerNumber = 1;
            foreach (SerializedReportPlayer player in body.Players.OrderBy(p => p.PlayerNumber))
            {
                // Even if the user doesn't exist (local guest or user from another server),
                // we should save their presence in this report anyway, just like with photos.
                GameUser? playerUser = database.GetUserByUsername(player.Username);

                players.Add(new ReportPlayerRelation
                {
                    User = playerUser,
                    Username = player.Username,
                    PlayerNumber = newPlayerNumber,
                    IsReporter = player.Reporter,
                    IsInGameNow = player.IngameNow,
                    PlayerRect = player.Rectangle == null ? string.Empty : NormalizeRectangle(player.Rectangle, imageSize)
                });

                newPlayerNumber++;
            }
        }

        // Trim description
        if (body.Description != null && body.Description.Length > UgcLimits.DescriptionLimit)
            body.Description = body.Description[..UgcLimits.DescriptionLimit];

        GameGriefReport griefReport = new()
        {
            Reporter = user,
            GameVersion = token.TokenGame,
            Level = level,
            LevelType = body.LevelType,
            InitialStateHash = body.InitialStateHash ?? "0",
            GriefStateHash = body.GriefStateHash ?? "0", 
            PhotoAssetHash = jpegHash ?? "0",
            MarkerRect = marqeeRect,
            Type = body.Type,
            Description = body.Description ?? string.Empty,
            Players = players
        };

        database.CreateReport(griefReport);
            
        return OK;
    }
    
    private static string NormalizeRectangle(SerializedReportRect rect, Size imageSize)
    {
        float halfWidth = imageSize.Width / 2f;
        float halfHeight = imageSize.Height / 2f;
    
        return $"{(rect.Left - halfWidth) / halfWidth}," +
               $"{(rect.Top - halfHeight) / halfHeight}," +
               $"{(rect.Right - halfWidth) / halfWidth}," +
               $"{(rect.Bottom - halfHeight) / halfHeight}"; // "l,t,r,b"
    }
}