using System.Reflection;
using Refresh.Common.Helpers;
using Refresh.Core.Services;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Users;
using RefreshTests.GameServer.Extensions;
using Refresh.Database.Models.Levels;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes.Errors;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Levels;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Categories;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Users;

namespace RefreshTests.GameServer.Tests.ApiV3;

public class LevelApiTests : GameServerTest
{
    private const string TEST_ASSET_HASH = "0ec63b140374ba704a58fa0c743cb357683313dd";
    private static readonly byte[] TestAsset = ResourceHelper.ReadResource("RefreshTests.GameServer.Resources.1x1.png", Assembly.GetExecutingAssembly());

    [Test]
    public void SlotsHeartedFailsWhenNoUser()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        GameLevel level = context.CreateLevel(user);
        
        HttpResponseMessage message = context.Http.GetAsync("/api/v3/levels/hearted").Result;
        Assert.That(message.StatusCode, Is.EqualTo(NotFound));
    }

    [Test]
    public void GetsLevelCategories()
    {
        using TestContext context = this.GetServer();

        ApiListResponse<ApiCategoryResponse>? categories = context.Http.GetList<ApiCategoryResponse>("/api/v3/levels");
        Assert.That(categories, Is.Not.Null);
        Assert.That(categories!.ListInfo!.TotalItems, Is.EqualTo(categories.Data!.Count));
        Assert.That(categories.ListInfo.TotalItems, Is.Not.Zero);
    }
    
    [Test]
    public void GetsLevelCategoriesWithPreviews()
    {
        using TestContext context = this.GetServer();
        GameLevel level = context.CreateLevel(context.CreateUser());

        ApiListResponse<ApiCategoryResponse>? categories = context.Http.GetList<ApiCategoryResponse>("/api/v3/levels?includePreviews=true");
        Assert.That(categories, Is.Not.Null);
        
        ApiCategoryResponse? category = categories?.Data?.FirstOrDefault(c => c.ApiRoute == "newest");
        Assert.That(category, Is.Not.Null);
        
        Assert.Multiple(() =>
        {
            Assert.That(category!.PreviewLevel, Is.Not.Null);
            Assert.That(category!.PreviewLevel, Is.InstanceOf<ApiGameLevelResponse>());
        });
    }
    
    [Test]
    public void DoesntGetLevelCategoriesWithGarbledPreviews()
    {
        using TestContext context = this.GetServer();
        
        ApiListResponse<ApiCategoryResponse>? categories = context.Http.GetList<ApiCategoryResponse>("/api/v3/levels?includePreviews=babelababehbaooh", false, true); // https://youtu.be/K4w1h_r8l2Y?t=17
        Assert.That(categories, Is.Not.Null);
        categories!.AssertErrorIsEqual(ApiValidationError.BooleanParseError);
    }

    [Test]
    public void GetsNewestLevels()
    {
        using TestContext context = this.GetServer();
        GameLevel level = context.CreateLevel(context.CreateUser());

        ApiListResponse<ApiGameLevelResponse>? levels = context.Http.GetList<ApiGameLevelResponse>("/api/v3/levels/newest?count=1");
        Assert.That(levels, Is.Not.Null);
        
        Assert.That(levels!.Data, Has.Count.EqualTo(1));
        Assert.That(levels.Data![0].LevelId, Is.EqualTo(level.LevelId));
    }
    
    [Test]
    public void GetsLevelById()
    {
        using TestContext context = this.GetServer();
        GameLevel level = context.CreateLevel(context.CreateUser());

        ApiResponse<ApiGameLevelResponse>? levelResponse = context.Http.GetData<ApiGameLevelResponse>($"/api/v3/levels/id/{level.LevelId}");
        Assert.That(levelResponse, Is.Not.Null);
        Assert.That(levelResponse!.Data, Is.Not.Null);
        Assert.That(levelResponse.Data!.LevelId, Is.EqualTo(level.LevelId));
    }
    
    [Test]
    public void DoesntGetLevelByInvalidId()
    {
        using TestContext context = this.GetServer();
        context.CreateLevel(context.CreateUser());

        ApiResponse<ApiGameLevelResponse>? levelResponse = context.Http.GetData<ApiGameLevelResponse>($"/api/v3/levels/id/{int.MaxValue}", false, true);
        Assert.That(levelResponse, Is.Not.Null);
        levelResponse!.AssertErrorIsEqual(ApiNotFoundError.LevelMissingError);
    }

    [Test]
    public async Task CanDeleteLevel()
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameLevel level = context.CreateLevel(author);

        int id = level.LevelId;

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, author);
        HttpResponseMessage response = await client.DeleteAsync($"/api/v3/levels/id/{id}");
        Assert.That(response.IsSuccessStatusCode, Is.True);
        Assert.That(context.Database.GetLevelById(id), Is.Null);
    }

    [Test]
    public void CannoEditOthersLevel()
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameUser moron = context.CreateUser();
        GameLevel level = context.CreateLevel(author, title: "Cool lavel");

        ApiEditLevelRequest request = new()
        {
            Title = "lololol"
        };
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, moron);
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>($"/api/v3/levels/id/{level.LevelId}", request, false, false);
        Assert.That(response, Is.Not.Null);

        Assert.That(response!.Error, Is.Not.Null);
        Assert.That(response!.Error!.StatusCode, Is.EqualTo(Unauthorized));

        // Ensure level wasn't silently updated anyway
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.Title, Is.EqualTo("Cool lavel"));
    }

    [Test]
    [TestCase("0", TokenGame.LittleBigPlanet1, true)]
    [TestCase("g", TokenGame.LittleBigPlanet1, false)]
    [TestCase("g1087", TokenGame.LittleBigPlanet1, false)]
    [TestCase("g1087", TokenGame.LittleBigPlanetVita, false)]
    // texture GUID only valid in mainline
    [TestCase("g18451", TokenGame.LittleBigPlanet1, true)]
    [TestCase("g18451", TokenGame.LittleBigPlanetVita, false)]
    [TestCase("g18451", TokenGame.LittleBigPlanetPSP, false)]
    // texture GUID only valid in vita
    [TestCase("g1180264", TokenGame.LittleBigPlanet1, false)]
    [TestCase("g1180264", TokenGame.LittleBigPlanetVita, true)]
    [TestCase("g1180264", TokenGame.LittleBigPlanetPSP, false)]
    // texture GUID only valid in PSP
    [TestCase("g27", TokenGame.LittleBigPlanet1, false)]
    [TestCase("g27", TokenGame.LittleBigPlanetVita, false)]
    [TestCase("g27", TokenGame.LittleBigPlanetPSP, true)]
    public void ValidateLevelIcon(string newIcon, TokenGame levelGame, bool isValid)
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameLevel level = context.CreateLevel(author, gameVersion: levelGame);

        ApiEditLevelRequest request = new()
        {
            IconHash = newIcon
        };
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, author);
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>($"/api/v3/levels/id/{level.LevelId}", request, false, false);
        Assert.That(response, Is.Not.Null);

        if (isValid)
        {
            Assert.That(response!.Data, Is.Not.Null);
            Assert.That(response!.Data!.IconHash, Is.EqualTo(levelGame == TokenGame.LittleBigPlanetPSP
                ? "psp/" + newIcon
                : newIcon));
        }
        else
        {
            Assert.That(response!.Error, Is.Not.Null);
            Assert.That(response!.Error!.StatusCode, Is.EqualTo(BadRequest));
        }

        context.Database.Refresh();

        // Check actual level data as well
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.IconHash, Is.EqualTo(isValid ? newIcon : "0"));
    }

    [Test]
    public void CannotSetLevelIconToNonexistent()
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameLevel level = context.CreateLevel(author);

        ApiEditLevelRequest request = new()
        {
            IconHash = TEST_ASSET_HASH
        };
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, author);
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>($"/api/v3/levels/id/{level.LevelId}", request, false, false);
        Assert.That(response, Is.Not.Null);

        Assert.That(response!.Error, Is.Not.Null);
        Assert.That(response!.Error!.StatusCode, Is.EqualTo(NotFound));

        // Check actual level data as well
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.IconHash, Is.EqualTo("0"));
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public void CannotSetLevelIconToDisallowed(bool writeToStore)
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameLevel level = context.CreateLevel(author);

        context.Database.DisallowAsset(TEST_ASSET_HASH, GameAssetType.Png, "cringe");

        if (writeToStore)
        {
            // The asset should be detected as disallowed regardless of whether it gets written to store
            context.GetDataStore().WriteToStore(TEST_ASSET_HASH, TestAsset);
            context.GetDataStore().WriteToStore("png/" + TEST_ASSET_HASH, TestAsset);
        }

        ApiEditLevelRequest request = new()
        {
            IconHash = TEST_ASSET_HASH
        };
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, author);
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>($"/api/v3/levels/id/{level.LevelId}", request, false, false);
        Assert.That(response, Is.Not.Null);

        Assert.That(response!.Error, Is.Not.Null);
        Assert.That(response!.Error!.StatusCode, Is.EqualTo(Unauthorized));

        // Check actual level data as well
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.IconHash, Is.EqualTo("0"));
    }

    [Test]
    public void CannotSetLevelIconIfBlockedByAipi()
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameLevel level = context.CreateLevel(author);

        context.GetDataStore().WriteToStore(TEST_ASSET_HASH, TestAsset);
        context.GetDataStore().WriteToStore("png/" + TEST_ASSET_HASH, TestAsset);
        AipiService aipi = context.SetupAipi(0.0f, ["hi"], false); // instantly flag any textures sent to AIPI

        ApiEditLevelRequest request = new()
        {
            IconHash = TEST_ASSET_HASH
        };
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, author);
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>($"/api/v3/levels/id/{level.LevelId}", request, false, false);
        Assert.That(response, Is.Not.Null);

        Assert.That(response!.Error, Is.Not.Null);
        Assert.That(response!.Error!.StatusCode, Is.EqualTo(UnprocessableContent));

        // Check actual level data as well
        GameLevel? updated = context.Database.GetLevelById(level.LevelId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.IconHash, Is.EqualTo("0"));
    }
    
    [Test]
    public async Task CantDeleteLevelIfNotAuthor()
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameUser moron = context.CreateUser();
        GameLevel level = context.CreateLevel(author);

        int id = level.LevelId;

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, moron);
        HttpResponseMessage response = await client.DeleteAsync($"/api/v3/levels/id/{id}");
        Assert.That(response.IsSuccessStatusCode, Is.False);
        Assert.That(context.Database.GetLevelById(id), Is.Not.Null);
    }
    
    [Test]
    public async Task CantDeleteLevelIfLevelInvalid()
    {
        using TestContext context = this.GetServer();
        GameUser author = context.CreateUser();
        GameLevel level = context.CreateLevel(author);

        int id = level.LevelId;

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, author);
        HttpResponseMessage response = await client.DeleteAsync($"/api/v3/levels/id/{int.MaxValue}");
        Assert.That(response.StatusCode, Is.EqualTo(NotFound));
        Assert.That(context.Database.GetLevelById(id), Is.Not.Null);
    }

    [Test]
    public void OnlyIncludesOwnLevelRelationsWhenSignedIn()
    {
        using TestContext context = this.GetServer();
        GameUser me = context.CreateUser();
        GameLevel level = context.CreateLevel(me);

        // Try fetching the level without being signed in
        ApiResponse<ApiGameLevelResponse>? response = context.Http.GetData<ApiGameLevelResponse>($"/api/v3/levels/id/{level.LevelId}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.OwnRelations, Is.Null);
        
        // Sign in and then get level again
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, me);
        response = client.GetData<ApiGameLevelResponse>($"/api/v3/levels/id/{level.LevelId}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.OwnRelations, Is.Not.Null);
    }
}
