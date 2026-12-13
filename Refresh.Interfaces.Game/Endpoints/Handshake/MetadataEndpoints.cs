using System.Xml.Serialization;
using Bunkum.Core;
using Bunkum.Core.Endpoints;
using Bunkum.Core.Endpoints.Debugging;
using Bunkum.Core.Responses;
using Bunkum.Core.Responses.Serialization;
using Bunkum.Listener.Protocol;
using Bunkum.Protocols.Http;
using Refresh.Common.Time;
using Refresh.Core.Authentication.Permission;
using Refresh.Core.Configuration;
using Refresh.Core.RateLimits.EndpointRateLimiting;
using Refresh.Core.Types.Data;
using Refresh.Database;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.Game.Types.Challenges.Lbp3;
using Refresh.Interfaces.Game.Types.UserData;

namespace Refresh.Interfaces.Game.Endpoints.Handshake;

public class MetadataEndpoints : EndpointGroup
{
    [GameEndpoint("privacySettings", ContentType.Xml)]
    [MinimumRole(GameUserRole.Restricted)]
    [EndpointRateLimit(EndpointBucketId.GameSyncUserPrivacySettings)]
    public SerializedPrivacySettings GetPrivacySettings(RequestContext context, GameUser user)
    {
        return new SerializedPrivacySettings
        {
            LevelVisibility = user.LevelVisibility,
            ProfileVisibility = user.ProfileVisibility,
        };
    }
    
    [GameEndpoint("privacySettings", ContentType.Xml, HttpMethods.Post)]
    [MinimumRole(GameUserRole.Restricted)]
    [EndpointRateLimit(EndpointBucketId.GameSyncUserPrivacySettings)]
    public SerializedPrivacySettings SetPrivacySettings(RequestContext context, SerializedPrivacySettings body, GameDatabaseContext database, GameUser user)
    {
        database.SetPrivacySettings(user, body);
        
        return body;
    }

    [GameEndpoint("npdata", ContentType.Xml, HttpMethods.Post)]
    [EndpointRateLimit(EndpointBucketId.GameUploadFriendData)]
    public Response SetFriendData(RequestContext context, GameUser user, GameDatabaseContext database, SerializedFriendData body, DataContext dataContext, GameServerConfig config)
    {
        if (user.IsWriteBlocked(config))
            return OK; // else the game will send a new request for this every minute

        IEnumerable<GameUser> friends = body.FriendsList.Names
            .Take(128) // should be way more than enough - we'll see if this becomes a problem
            .Select(username => database.GetUserByUsername(username))
            .Where(u => u != null)!;
        
        foreach (GameUser userToFavourite in friends)
        {
            database.FavouriteUser(userToFavourite, user);
        }
        
        return OK;
    }

    private static readonly Lazy<string?> NetworkSettingsFile
        = new(() => 
        {
            string path = Path.Combine(Environment.CurrentDirectory, "network_settings.nws");

            return File.Exists(path) ? File.ReadAllText(path) : null;
        });
    
    [GameEndpoint("network_settings.nws")]
    [MinimumRole(GameUserRole.Restricted)]
    [EndpointRateLimit(EndpointBucketId.GameGetGameConfig)]
    public string NetworkSettings(RequestContext context, GameServerConfig config, Token token)
    {
        string? networkSettings = NetworkSettingsFile.Value;

        // LittleBigPlanet Vita (via Patchwork) resolves CDNHostName/TelemetryServer as a raw DNS
        // hostname, not a URL, so a full "https://host/lbp" value never resolves (confirmed against
        // multiple stock Refresh instances). Send Vita clients the bare host; every other game
        // keeps the full configured URL.
        string configStorageUrl = token.TokenGame == TokenGame.LittleBigPlanetVita
            ? GetBareHost(config.GameConfigStorageUrl)
            : config.GameConfigStorageUrl;

        // EnableHackChecks being false fixes the "There was a problem with the level you were playing on that forced a return to your Pod." error that LBP3 tends to show in the pod.
        // AlexDB
        //  - Enables the "Web Privacy Settings" option on LBP1
        //  - Enables in-game queuing on LBP1
        //  - Part of the check for enabling LBP1 Playlists
        //  - Adds "Mm Picks" and "Lucky Dip" search options on LBP1
        // OverheatingThreshholdDisallowMidgameJoin is set to >1.0 so that it never triggers
        // ShowLevelBoos, EnableCommunityDecorations, EnablePlayedFilter enable various game features
        // DisableDLCPublishCheck disables the game's DLC publish check.
        // SECONDS_BETWEEN_PINS_AWARDED_UPLOADS is forced to the value which both LBP2 and 3 default to (5 minutes) incase a beta build sets a different value.
        networkSettings ??= $"""
                            AllowOnlineCreate true
                            ShowErrorNumbers true
                            AllowModeratedLevels false
                            AllowModeratedPoppetItems false
                            ShowLevelBoos true
                            CDNHostName {configStorageUrl}
                            TelemetryServer {configStorageUrl}
                            OverheatingThresholdDisallowMidgameJoin 2.0
                            EnableCommunityDecorations true
                            EnablePlayedFilter true
                            EnableDiveIn {(config.EnableDiveIn ? "true" : "false")}
                            EnableHackChecks false
                            DisableDLCPublishCheck true
                            AlexDB true
                            SECONDS_BETWEEN_PINS_AWARDED_UPLOADS 300.0
                            """;
        
        return networkSettings;
    }

    /// <summary>
    /// Reduces a configured URL such as "https://lbp.example.com/lbp" to its bare host
    /// ("lbp.example.com"). LBP Vita treats the CDNHostName/TelemetryServer value as a DNS
    /// hostname, so the scheme and path must be stripped.
    /// </summary>
    private static string GetBareHost(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && !string.IsNullOrEmpty(uri.Host))
            return uri.Host;

        // Fallback for values Uri can't parse: strip any scheme, then cut at the first slash.
        string host = url;
        int schemeIndex = host.IndexOf("://", StringComparison.Ordinal);
        if (schemeIndex >= 0)
            host = host[(schemeIndex + 3)..];

        int slashIndex = host.IndexOf('/');
        if (slashIndex >= 0)
            host = host[..slashIndex];

        return host;
    }
    
    private static readonly Lazy<string?> TelemetryConfigFile
        = new(() => 
        {
            string path = Path.Combine(Environment.CurrentDirectory, "telemetry.xml");

            return File.Exists(path) ? File.ReadAllText(path) : null;
        });

    [GameEndpoint("t_conf")]
    [GameEndpoint("telemetry.cfg")]
    [MinimumRole(GameUserRole.Restricted)]
    [NullStatusCode(Gone)]
    [EndpointRateLimit(EndpointBucketId.GameGetGameConfig)]
    public string? TelemetryConfig(RequestContext context) 
    {
        bool created = TelemetryConfigFile.IsValueCreated;
        
        string? telemetryConfig = TelemetryConfigFile.Value;
        
        // Only log this warning once
        if (!created && telemetryConfig == null)
            context.Logger.LogWarning(BunkumCategory.Request, "telemetry.xml file is missing! " +
                                                             "LBP will work without it, but it may be relevant to you if you are an advanced user.");

        return telemetryConfig;
    }
    
    private static readonly Lazy<string?> PromotionsFile
        = new(() => 
        {
            string path = Path.Combine(Environment.CurrentDirectory, "promotions.xml");

            return File.Exists(path) ? File.ReadAllText(path) : null;
        });

    [GameEndpoint("promotions")]
    [NullStatusCode(OK)]
    [MinimumRole(GameUserRole.Restricted)]
    [EndpointRateLimit(EndpointBucketId.GameGetGameConfig)]
    public string? Promotions(RequestContext context) 
    {
        bool created = PromotionsFile.IsValueCreated;
        
        string? promotions = PromotionsFile.Value;
        
        // Only log this warning once
        if(!created && promotions == null)
            context.Logger.LogWarning(BunkumCategory.Request, "promotions.xml file is missing! " +
                                                             "LBP will work without it, but it may be relevant to you if you are an advanced user.");
        
        return promotions;
    }
    
    // TODO apparently this can be used to send a farc and map containing custom pin, dlc pack, and translation data to lbp2/3
    [GameEndpoint("farc_hashes")]
    [MinimumRole(GameUserRole.Restricted)]
    [EndpointRateLimit(EndpointBucketId.GameGetGameConfig)]
    public Response FarcHashes(RequestContext context) => Gone;
    
    //TODO: In the future this should allow you to have separate files per language since the game sends the language through the `language` query parameter.
    private static readonly Lazy<string?> DeveloperVideosFile
        = new(() =>
        {
            string path = Path.Combine(Environment.CurrentDirectory, "developer_videos.xml");
            
            return File.Exists(path) ? File.ReadAllText(path) : null;
        });
    
    [GameEndpoint("developer_videos")]
    [MinimumRole(GameUserRole.Restricted)]
    [NullStatusCode(OK)]
    [EndpointRateLimit(EndpointBucketId.GameGetGameConfig)]
    public string? DeveloperVideos(RequestContext context)
    {
        bool created = DeveloperVideosFile.IsValueCreated;
        
        string? developerVideos = DeveloperVideosFile.Value;
        
        // Only log this warning once
        if(!created && developerVideos == null)
            context.Logger.LogWarning(BunkumCategory.Request, "developer_videos.xml file is missing! " +
                                                              "LBP will work without it, but it may be relevant to you if you are an advanced user.");
        
        return developerVideos; 
    }
    
    [GameEndpoint("gameState", ContentType.Plaintext, HttpMethods.Post)]
    [MinimumRole(GameUserRole.Restricted)]
    // It's unknown what an "invalid" result/state would be.
    // Since it sends information like the current create mode tool in use,
    // maybe it was used as a server-side anti-cheat to detect hacks/cheats?
    // The packet captures show `VALID` being returned, so we stub this method to that.
    //
    // Example request bodies:
    // {"currentLevel": ["pod", 0],"participants":  ["turecross321","","",""]}
    // {"currentLevel": ["user_local", 59],"inCreateMode": true,"participants":  ["turecross321","","",""],"selectedCreateTool": ""}
    // {"currentLevel": ["developer_adventure_planet", 349],"inStore": true,"participants":  ["turecross321","","",""]}
    // {"highlightedSearchResult": ["level",811],"currentLevel": ["pod", 0],"inStore": true,"participants":  ["turecross321","","",""]}
    public string GameState(RequestContext context) => "VALID";

    private static readonly Lazy<string?> ChallengeConfigFile
        = new(() => 
        {
            string path = Path.Combine(Environment.CurrentDirectory, "ChallengeConfig.xml");

            return File.Exists(path) ? File.ReadAllText(path) : null;
        });
    
    [GameEndpoint("ChallengeConfig.xml", ContentType.Xml)]
    [MinimumRole(GameUserRole.Restricted)]
    [EndpointRateLimit(EndpointBucketId.GameGetGameConfig)]
    public string ChallengeConfig(RequestContext context)
    {
        bool created = ChallengeConfigFile.IsValueCreated;
        string? challengeConfig = ChallengeConfigFile.Value;
        
        // If file was read, return its contents. Else serialize and return a hard-coded default list of challenges.
        if (challengeConfig != null)
        {
            return challengeConfig;
        }
        else
        {
            // Only log this warning once
            if (!created) context.Logger.LogWarning(BunkumCategory.Request, 
                "ChallengeConfig.xml file is missing! We've defaulted to one which is loosely based off of the official server's config, "+
                "but it might be relevant to you if you are an advanced user.");
            
            using MemoryStream ms = new();
            using BunkumXmlTextWriter bunkumXmlTextWriter = new(ms);

            XmlSerializerNamespaces namespaces = new();
            namespaces.Add("", "");

            XmlSerializer serializer = new(typeof(SerializedLbp3ChallengeList));
            serializer.Serialize(bunkumXmlTextWriter, SerializedLbp3ChallengeList.Default, namespaces);
            
            ms.Seek(0, SeekOrigin.Begin);
            using StreamReader reader = new(ms);
            
            return reader.ReadToEnd();
        }
    }

    [GameEndpoint("tags")]
    [GameEndpoint("tags/popular")]
    [MinimumRole(GameUserRole.Restricted)]
    [EndpointRateLimit(EndpointBucketId.GameGetGameConfig)]
    public string Tags(RequestContext context) => TagExtensions.AllTags;

    // Stub this for now. Nothing will happen if this is unimplemented, and we likely won't use any data sent here for now.
    [GameEndpoint("rankData", ContentType.Plaintext, HttpMethods.Post)]
    [RequireEmailVerified]
    [DebugRequestBody]
    public Response SubmitRankData(RequestContext context, GameUser user, string body)
    {
        return NotImplemented;
    }
}