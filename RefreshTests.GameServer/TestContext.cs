using Bunkum.Core;
using Bunkum.Core.Services;
using Bunkum.Core.Storage;
using Bunkum.Protocols.Http.Direct;
using JetBrains.Annotations;
using Refresh.Core.Services;
using Refresh.Core.Types.Data;
using Refresh.Core.Configuration;
using Refresh.Core.Importing;
using Refresh.Database.Models.Authentication;
using Refresh.Database;
using Refresh.Database.Models.Users;
using RefreshTests.GameServer.Time;
using Refresh.Database.Models.Levels.Scores;
using Refresh.Database.Models.Levels;
using Refresh.Interfaces.Game.Types.UserData.Leaderboard;
using Refresh.Workers;
using Refresh.Interfaces.Game.Endpoints.DataTypes.Request;
using Refresh.Database.Models.Playlists;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;
using Refresh.Database.Models.Photos;
using Microsoft.EntityFrameworkCore;
using Refresh.Interfaces.Game.Types.Report;
using Refresh.Database.Models.Reports;
using RefreshTests.GameServer.AipiServer;

namespace RefreshTests.GameServer;

public class TestContext : IDisposable
{
    public Lazy<TestRefreshGameServer> Server { get; }
    public GameDatabaseContext Database { get; protected set; }
    public TestGameDatabaseProvider DatabaseProvider { get; }
    public HttpClient Http { get; }
    public MockDateTimeProvider Time { get; }
    private DirectHttpListener Listener { get; }
    
    public TestContext(Lazy<TestRefreshGameServer> server, TestGameDatabaseProvider database, HttpClient http, DirectHttpListener listener, MockDateTimeProvider time)
    {
        this.Server = server;
        this.DatabaseProvider = database;
        this.Database = database.GetContext();
        this.Http = http;
        this.Listener = listener;
        this.Time = time;
    }

    private int _users = 100; // start at 100 since usernames require 3 characters
    private int UserIncrement => this._users++;

    public HttpClient GetAuthenticatedClient(TokenType type,
        GameUser? user = null,
        int tokenExpirySeconds = GameDatabaseContext.DefaultTokenExpirySeconds,
        string? ipAddress = null)
    {
        return this.GetAuthenticatedClient(type, out _, user, tokenExpirySeconds, ipAddress);
    }
    
    public HttpClient GetAuthenticatedClient(TokenType type, TokenGame game, TokenPlatform platform,
        GameUser? user = null,
        int tokenExpirySeconds = GameDatabaseContext.DefaultTokenExpirySeconds,
        string? ipAddress = null)
    {
        return this.GetAuthenticatedClient(type, game, platform, out string _, user, tokenExpirySeconds, ipAddress);
    }

    public HttpClient GetAuthenticatedClient(TokenType type, out string tokenData,
        GameUser? user = null,
        int tokenExpirySeconds = GameDatabaseContext.DefaultTokenExpirySeconds,
        string? ipAddress = null)
    {
        user ??= this.CreateUser();

        TokenGame game = type switch
        {
            TokenType.Game => TokenGame.LittleBigPlanet2,
            _ => TokenGame.Website,
        };

        TokenPlatform platform = type switch
        {
            TokenType.Game => TokenPlatform.PS3,
            _ => TokenPlatform.Website,
        };

        return this.GetAuthenticatedClient(type, game, platform, out tokenData, user, tokenExpirySeconds, ipAddress);
    }
    
    public HttpClient GetAuthenticatedClient(TokenType type, TokenGame game, TokenPlatform platform, out string tokenData,
        GameUser? user = null,
        int tokenExpirySeconds = GameDatabaseContext.DefaultTokenExpirySeconds, 
        string? ipAddress = null)
    {
        Token token = this.GenerateToken(user, type, game, platform, ipAddress, tokenExpirySeconds);
        tokenData = token.TokenData;
        return this.GetAuthenticatedClient(token.TokenData, type);
    }

    public HttpClient GetAuthenticatedClient(TokenType type, TokenGame game, TokenPlatform platform, out Token token,
        GameUser? user = null,
        int tokenExpirySeconds = GameDatabaseContext.DefaultTokenExpirySeconds, 
        string? ipAddress = null)
    {
        token = this.GenerateToken(user, type, game, platform, ipAddress, tokenExpirySeconds);
        return this.GetAuthenticatedClient(token.TokenData, type);
    }

    public HttpClient GetAuthenticatedClient(string tokenData, TokenType type)
    {
        HttpClient client = this.Listener.GetClient();

        if (type == TokenType.Game)
        {
            client.DefaultRequestHeaders.Add("Cookie", "MM_AUTH=" + tokenData);
        }
        else
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", tokenData);
        }

        return client;
    }

    public Token GenerateToken(GameUser? user, TokenType type, TokenGame game, TokenPlatform platform, string? ipAddress, int tokenExpirySeconds)
    {
        return this.Database.GenerateTokenForUser(user ?? this.CreateUser(), type, game, platform, ipAddress ?? "0.0.0.0", tokenExpirySeconds);
    }

    public GameUser CreateUser(string? username = null, GameUserRole role = GameUserRole.User, bool verifyEmail = true)
    {
        username ??= this.UserIncrement.ToString();
        
        GameUser user = this.Database.CreateUser(username, $"{username}@{username}.local");
        if (user.Role != role) this.Database.SetUserRole(user, role);
        if (verifyEmail) this.Database.VerifyUserEmail(user);
        this.Database.Entry(user).State = EntityState.Unchanged;

        return user;
    }

    public Token CreateToken(GameUser user, TokenType type = TokenType.Game, TokenGame game = TokenGame.LittleBigPlanet2, TokenPlatform platform = TokenPlatform.PS3)
    {
        return this.Database.GenerateTokenForUser(user, type, game, platform, "0.0.0.0");
    }
    
    public GameLevel CreateLevel(GameUser author, string title = "Level", TokenGame gameVersion = TokenGame.LittleBigPlanet1, int minPlayers = 1, int maxPlayers = 4)
    {
        GameLevelRequest levelRequest = new()
        {
            Title = title,
            RootResource = "0",
        };

        GameLevel level = this.Database.AddLevel(levelRequest, gameVersion, author);
        return level;
    }

    public GameLevel CreateLevel(GameUser author, string title, string description, TokenGame gameVersion = TokenGame.LittleBigPlanet1)
    {
        GameLevelRequest levelRequest = new()
        {
            Title = title,
            Description = description,
            RootResource = "0",
        };

        GameLevel level = this.Database.AddLevel(levelRequest, gameVersion, author);
        return level;
    }

    public GameLevel CreateLevelWithRootResource(GameUser author, string rootResource, TokenGame gameVersion = TokenGame.LittleBigPlanet1, string iconHash = "g18451")
    {
        GameLevelRequest levelRequest = new()
        {
            IconHash = iconHash,
            RootResource = rootResource,
        };

        GameLevel level = this.Database.AddLevel(levelRequest, gameVersion, author);
        return level;
    }

    public GamePhoto CreatePhotoWithSubject(GameUser author, string imageHash, GameLevel? level = null, List<SerializedPhotoSubject>? subjects = null)
    {
        // TODO: Return newly created GamePhoto
        if (this.Database.GetAssetFromHash(imageHash) == null)
        {
            this.Database.AddAssetToDatabase(new()
            {
                AssetHash = imageHash,
            });
        }
        
        SerializedPhoto photo = new()
        {
            AuthorName = author.Username,
            SmallHash = imageHash,
            MediumHash = imageHash,
            LargeHash = imageHash,
            
        };
        subjects ??= 
        [
            new()
            {
                Username = author.Username,
                DisplayName = author.Username,
                BoundsList = "10,10,10,10"
            }
        ];

        return this.Database.UploadPhoto(photo, subjects, author, level);
    }

    public void FillLeaderboard(GameLevel level, int count, byte type)
    {
        for (byte i = 0; i < count; i++)
        {
            string username = "score" + i;
            GameUser scoreUser = this.Database.GetUserByUsername(username) ?? this.CreateUser(username);
            this.SubmitScore(i, type, level, scoreUser, TokenGame.LittleBigPlanet2, TokenPlatform.PS3);
        }
    }

    public GameScore SubmitScore(int score, byte type, GameLevel level, GameUser user, TokenGame game, TokenPlatform platform, List<GameUser>? players = null)
    {
        SerializedScore scoreObject = new()
        {
            Host = true,
            Score = score,
            ScoreType = type,
            PlayerUsernames = players?.Select(u => u.Username).ToList() ?? [user.Username],
        };

        GameScore submittedScore = this.Database.SubmitScore(scoreObject, user, level, game, platform);
        Assert.That(submittedScore, Is.Not.Null);

        return submittedScore;
    }

    public GamePlaylist CreatePlaylist(GameUser author, string? title = null)
    {
        ApiPlaylistCreationRequest playlist = new()
        {
            Name = title
        };

        return this.Database.CreatePlaylist(author, playlist);
    }

    public SerializedReportPlayer CreateGriefReportPlayer(string username, int playerNum)
    {
        return new()
        {
            PlayerNumber = playerNum,
            Username = username,
            Rectangle = new SerializedReportRect
            {
                Top = 10,
                Left = 10,
                Bottom = 20,
                Right = 20,
            },
            Reporter = true,
            IngameNow = true,
            Text = "Some text",
            ScreenRect = new SerializedReportScreenRect
            {
                Rect = new SerializedReportRect
                {
                    Top = 10,
                    Left = 10,
                    Bottom = 20,
                    Right = 20,
                },
            },
        };
    }

    public SerializedGriefReport CreateGriefReport(string imageHash, GameLevel level, SerializedReportPlayer[] players)
    {
        return new()
        {
            InfoBubble = [],
            Type = GriefReportType.TermsOfService,
            Marqee = new SerializedReportMarqee
            {
                Rect = new SerializedReportRect
                {
                    Top = 10,
                    Left = 10,
                    Bottom = 20,
                    Right = 20,
                },
            },
            LevelOwner = level.Publisher!.Username,
            LevelType = "user",
            LevelId = level.LevelId,
            JpegHash = imageHash,
            Players = players,
            ScreenElements = new SerializedReportScreenElements(),
        };
    }

    [Pure]
    public TService GetService<TService>() where TService : Service => this.Server.Value.GetService<TService>();

    public DataContext GetDataContext(Token? token = null, IDataStore? dataStore = null)
    {
        return new DataContext
        {
            Database = this.Database,
            Logger = this.Server.Value.Logger,
            DataStore = dataStore ?? (IDataStore)this.GetService<StorageService>()
                .AddParameterToEndpoint(null!, new BunkumParameterInfo(typeof(IDataStore), ""), null!)!,
            Match = this.GetService<MatchService>(),
            Token = token,
            GuidChecker = this.GetService<GuidCheckerService>(),
        };
    }
    
    public WorkContext GetWorkContext()
    {
        return new WorkContext
        {
            Database = this.Database,
            Logger = this.Server.Value.Logger,
            DataStore = this.GetDataStore(),
            TimeProvider = this.Time,
        };
    }

    public IDataStore GetDataStore()
    {
        return (IDataStore)this.GetService<StorageService>()
            .AddParameterToEndpoint(null!, new BunkumParameterInfo(typeof(IDataStore), ""), null!)!;
    }

    public AipiService SetupAipi(float threshold, string[] bannedTags, bool autoRestrict = false)
    {
        TestRefreshGameServer server = this.Server.Value;
        server.Server.AddEndpointGroup<TestAipiEndpoints>();
        ImportService importer = server.GetService<ImportService>();

        IntegrationConfig integration = new()
        {
            AipiEnabled = true,
            AipiThreshold = threshold,
            AipiBannedTags = bannedTags,
            AipiRestrictAccountOnDetection = autoRestrict,
            DiscordStaffWebhookEnabled = false,
        };

        AipiService aipi = new(server.Logger, integration, importer, null, this.Http);
        aipi.Initialize();
        server.Server.AddService(aipi);

        return aipi;
    }

    public void RefreshDatabase()
    {
        this.Database = this.DatabaseProvider.GetContext();
    }

    // TODO use this on all unit tests that edit time
    public void IncrementTime(int milliseconds)
    {
        this.Time.TimestampMilliseconds += milliseconds;
        ((MockDateTimeProvider)this.Server.Value.DateTimeProvider).TimestampMilliseconds += milliseconds;
    }

    public void SetTime(int milliseconds)
    {
        this.Time.TimestampMilliseconds = milliseconds;
        ((MockDateTimeProvider)this.Server.Value.DateTimeProvider).TimestampMilliseconds = milliseconds;
    }

    public void Dispose()
    {
        this.Database.Dispose();
        this.DatabaseProvider.Dispose();
        this.Http.Dispose();
        this.Listener.Dispose();

        if (this.Server.IsValueCreated)
            this.Server.Value.Stop();

        GC.SuppressFinalize(this);
    }
}