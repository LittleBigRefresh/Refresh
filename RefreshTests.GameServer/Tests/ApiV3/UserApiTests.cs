using System.Reflection;
using System.Net;
using Refresh.Common.Constants;
using Refresh.Common.Helpers;
using Refresh.Core.Services;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Authentication;
using Refresh.Database.Models.Users;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes;
using Refresh.Interfaces.APIv3.Endpoints.ApiTypes.Errors;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request.Authentication;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Categories;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Response.Users;
using RefreshTests.GameServer.Extensions;

namespace RefreshTests.GameServer.Tests.ApiV3;

public class UserApiTests : GameServerTest
{
    private const string TEST_ASSET_HASH = "0ec63b140374ba704a58fa0c743cb357683313dd";
    private static readonly byte[] TestAsset = ResourceHelper.ReadResource("RefreshTests.GameServer.Resources.1x1.png", Assembly.GetExecutingAssembly());

    [Test]
    public void GetsUserByUsername()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        
        ApiResponse<ApiGameUserResponse>? response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/name/{user.Username}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));
        
        // Also works with "username", not just "name"
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/username/{user.Username}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));
        
        // Passing UUID when name is expected will not work
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/username/{user.UserId}", false, true);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data, Is.Null);
        response!.AssertErrorIsEqual(ApiNotFoundError.UserMissingError);
        
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/name/{user.UserId}", false, true);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data, Is.Null);
        response!.AssertErrorIsEqual(ApiNotFoundError.UserMissingError);
    }

    [Test]
    public void GetsUserByUuidOrUsername()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser("Casing");
        
        ApiResponse<ApiGameUserResponse>? response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/uuid/{user.UserId}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));
        
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/username/{user.Username}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));
        
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/name/{user.Username}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));

        // Can get by username even if wrong casing
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/username/caSing");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));
        
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/name/caSing");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));
    }

    [Test]
    public void RegisterAccount()
    {
        using TestContext context = this.GetServer();

        const string username = "a_lil_guy";
        
        ApiResponse<ApiAuthenticationResponse>? response = context.Http.PostData<ApiAuthenticationResponse>("/api/v3/register", new ApiRegisterRequest
        {
            Username = username,
            EmailAddress = "guy@lil.com",
            PasswordSha512 = "ee26b0dd4af7e749aa1a8ee3c10ae9923f618980772e473f8819a5d4940e0db27ac185f8a0e1d5f84f88bc887fd67b143732c304cc5fa9ad8e6f57f50028a8ff",
        });
        Assert.That(response, Is.Not.EqualTo(null));
        
        context.Database.Refresh();
        Assert.That(context.Database.GetUserByUsername(username), Is.Not.EqualTo(null));
    }

    [Test]
    public void CanRegisterAccountWithPreviouslyTakenUsername()
    {
        using TestContext context = this.GetServer();
        GameUser owner = context.CreateUser("original", GameUserRole.User);

        context.Database.RenameUser(owner, "original_2");
        GameUser? modifiedOwner = context.Database.GetUserByObjectId(owner.UserId);
        Assert.That(modifiedOwner, Is.Not.Null);
        Assert.That(modifiedOwner!.Username, Is.EqualTo("original_2"));
        
        ApiResponse<ApiAuthenticationResponse>? response = context.Http.PostData<ApiAuthenticationResponse>("/api/v3/register", new ApiRegisterRequest
        {
            Username = "original",
            EmailAddress = "guy@lil.com",
            PasswordSha512 = "ee26b0dd4af7e749aa1a8ee3c10ae9923f618980772e473f8819a5d4940e0db27ac185f8a0e1d5f84f88bc887fd67b143732c304cc5fa9ad8e6f57f50028a8ff",
        }, true, false);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data, Is.Not.Null);
        
        context.Database.Refresh();
        GameUser? newUser = context.Database.GetUserByUuid(response!.Data!.UserId);
        Assert.That(newUser, Is.Not.Null);
        Assert.That(newUser!.Username, Is.EqualTo("original"));
        
        // Ensure the original "original" usage is tracked
        Assert.That(context.Database.WasUsernamePreviouslyTaken("original"));
    }

    [Test]
    public void CannotRegisterAccountWithCurrentlyTakenUsername()
    {
        using TestContext context = this.GetServer();
        GameUser owner = context.CreateUser("original", GameUserRole.User);

        ApiRegisterRequest request = new ApiRegisterRequest
        {
            Username = "original",
            EmailAddress = "guy@lil.com",
            PasswordSha512 = "ee26b0dd4af7e749aa1a8ee3c10ae9923f618980772e473f8819a5d4940e0db27ac185f8a0e1d5f84f88bc887fd67b143732c304cc5fa9ad8e6f57f50028a8ff",
        };
        ApiResponse<ApiAuthenticationResponse>? response = context.Http.PostData<ApiAuthenticationResponse>("/api/v3/register", request, false, true);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Error, Is.Not.Null);
        
        context.Database.Refresh();
        
        // Our initial user still exists and hasn't been touched
        GameUser? newUser = context.Database.GetUserByObjectId(owner.UserId);
        Assert.That(newUser, Is.Not.Null);
        Assert.That(newUser!.Username, Is.EqualTo("original"));
        Assert.That(newUser!.EmailAddress, Is.Not.EqualTo(request.EmailAddress));
        Assert.That(newUser!.PasswordBcrypt, Is.Not.EqualTo(request.PasswordSha512));
        
        // Ensure there is nothing tracked as no rename has happened
        Assert.That(!context.Database.WasUsernamePreviouslyTaken("original"));
    }
    
    [TestCase("4")]
    [TestCase("44444444444444444444444444444444444444")]
    [TestCase("$#*(72($&8#$")]
    public void CannotRegisterAccountWithInvalidUsername(string username)
    {
        using TestContext context = this.GetServer();
        
        ApiResponse<ApiAuthenticationResponse>? response = context.Http.PostData<ApiAuthenticationResponse>("/api/v3/register", new ApiRegisterRequest
        {
            Username = username,
            EmailAddress = "far4@toolkit.vita",
            PasswordSha512 = "ee26b0dd4af7e749aa1a8ee3c10ae9923f618980772e473f8819a5d4940e0db27ac185f8a0e1d5f84f88bc887fd67b143732c304cc5fa9ad8e6f57f50028a8ff",
        }, false, true);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Error, Is.Not.Null);
        Assert.That(response.Error!.Name, Is.EqualTo("ApiValidationError"));
        
        context.Database.Refresh();
        Assert.That(context.Database.GetUserByUsername(username), Is.EqualTo(null));
    }
    
    [Test]
    public void GetsUserByUuid()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        
        ApiResponse<ApiGameUserResponse>? response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/uuid/{user.UserId}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.UserId, Is.EqualTo(user.UserId.ToString()));
        
        // Passing name when UUID is expected will not work
        response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/uuid/{user.Username}", false, true);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data, Is.Null);
        response!.AssertErrorIsEqual(ApiNotFoundError.UserMissingError);
    }
    
    [Test]
    public void UserNotFound()
    {
        using TestContext context = this.GetServer();
        context.CreateUser();

        ApiResponse<ApiGameUserResponse>? response = context.Http.GetData<ApiGameUserResponse>("/api/v3/users/name/dingus", false, true);
        Assert.That(response, Is.Not.Null);
        response!.AssertErrorIsEqual(ApiNotFoundError.UserMissingError);
        
        response = context.Http.GetData<ApiGameUserResponse>("/api/v3/users/uuid/dingus", false, true);
        Assert.That(response, Is.Not.Null);
        response!.AssertErrorIsEqual(ApiNotFoundError.UserMissingError);
    }
    
    [Test]
    public void DoesntGetOwnUserWhenUnauthed()
    {
        using TestContext context = this.GetServer();
        context.CreateUser();

        HttpResponseMessage response = context.Http.GetAsync("/api/v3/users/me").Result;
        Assert.That(response.StatusCode, Is.EqualTo(Forbidden));
    }
    
    [Test]
    public void GetsOwnUserWhenAuthed()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, user);

        ApiResponse<ApiGameUserResponse>? response = client.GetData<ApiGameUserResponse>("/api/v3/users/me");
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data!.Username, Is.EqualTo(user.Username));
    }

    [Test]
    public void CanPatchOwnUser()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        const string description = "yeah";

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, user);
        
        Assert.That(user.Description, Is.EqualTo(string.Empty));

        object payload = new { description };
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>("/api/v3/users/me", payload);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data!.Description, Is.EqualTo(description));

        context.Database.Refresh();
        user = context.Database.GetUserByObjectId(user.UserId)!;
        Assert.That(user.Description, Is.EqualTo(description));
    }

    [Test]
    [TestCase("")]
    [TestCase("0")]
    public void CanResetOwnIcon(string newIcon)
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, user);
        
        // Prepare by setting icon to something
        string fakeIcon = "mmmmm";
        context.Database.UpdateUserData(user, new ApiUpdateUserRequest()
        {
            IconHash = fakeIcon
        });
        GameUser? userPrepared = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(userPrepared, Is.Not.Null);
        Assert.That(userPrepared!.IconHash, Is.EqualTo(fakeIcon));

        // Now try resetting
        ApiUpdateUserRequest request = new()
        {
            IconHash = newIcon
        };
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>("/api/v3/users/me", request);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data!.IconHash, Is.EqualTo("0"));

        context.Database.Refresh();

        GameUser? userUpdated = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(userUpdated, Is.Not.Null);
        Assert.That(userUpdated!.IconHash, Is.EqualTo("0"));
    }

    private void TryUpdateIcons(TestContext context, string mainIcon, string vitaIcon, string betaIcon, HttpStatusCode result, bool areIconsValid)
    {
        GameUser user = context.CreateUser();
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, user);

        // Try update main
        ApiUpdateUserRequest request = new()
        {
            IconHash = mainIcon
        };
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>("/api/v3/users/me", request, false, false);
        Assert.That(response, Is.Not.Null);

        if (areIconsValid)
        {
            Assert.That(response!.Data, Is.Not.Null);
            Assert.That(response!.Data!.IconHash, Is.EqualTo(mainIcon));
        }
        else
        {
            Assert.That(response!.Error, Is.Not.Null);
            Assert.That(response!.Error!.StatusCode, Is.EqualTo(result));
        }

        context.Database.Refresh();

        // Check actual user data as well
        GameUser? updated = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.IconHash, Is.EqualTo(areIconsValid ? mainIcon : "0"));

        // Try update vita
        request = new()
        {
            VitaIconHash = vitaIcon
        };
        response = client.PatchData<ApiGameUserResponse>("/api/v3/users/me", request, false, false);
        Assert.That(response, Is.Not.Null);

        if (areIconsValid)
        {
            Assert.That(response!.Data, Is.Not.Null);
            Assert.That(response!.Data!.VitaIconHash, Is.EqualTo(vitaIcon));
        }
        else
        {
            Assert.That(response!.Error, Is.Not.Null);
            Assert.That(response!.Error!.StatusCode, Is.EqualTo(result));
        }

        context.Database.Refresh();

        // Check actual user data as well
        updated = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.VitaIconHash, Is.EqualTo(areIconsValid ? vitaIcon : "0"));

        // Try update beta
        request = new()
        {
            BetaIconHash = betaIcon
        };
        response = client.PatchData<ApiGameUserResponse>("/api/v3/users/me", request, false, false);
        Assert.That(response, Is.Not.Null);

        if (areIconsValid)
        {
            Assert.That(response!.Data, Is.Not.Null);
            Assert.That(response!.Data!.BetaIconHash, Is.EqualTo(betaIcon));
        }
        else
        {
            Assert.That(response!.Error, Is.Not.Null);
            Assert.That(response!.Error!.StatusCode, Is.EqualTo(result));
        }

        context.Database.Refresh();

        // Check actual user data as well
        updated = context.Database.GetUserByObjectId(user.UserId);
        Assert.That(updated, Is.Not.Null);
        Assert.That(updated.BetaIconHash, Is.EqualTo(areIconsValid ? betaIcon : "0"));
    }

    [Test]
    [TestCase("0","0", "0", true)]
    [TestCase("g", "g", "g", false)]
    [TestCase("g1087", "g1087", "g1087", false)]
    // below 2 cases make sure that vita icon only allows valid vita GUIDs, and main/beta only allow valid main GUIDs
    // (g18451 only appears in mainline GUID list, and g1180264 only appears in vita GUID list)
    [TestCase("g18451", "g1180264","g18451", true)]
    [TestCase("g1180264", "g18451","g1180264", false)]
    [TestCase("lol", "lol", "lol", false)] // syntactically invalid hash
    public void ValidateIconUpdate(string mainIconRef, string vitaIconRef, string betaIconRef, bool areIconsValid)
    {
        using TestContext context = this.GetServer();
        this.TryUpdateIcons(context, mainIconRef, vitaIconRef, betaIconRef, BadRequest, areIconsValid);
    }

    [Test]
    public void CannotUpdateAvatarToNonExistent()
    {
        using TestContext context = this.GetServer();
        this.TryUpdateIcons(context, TEST_ASSET_HASH, TEST_ASSET_HASH, TEST_ASSET_HASH, NotFound, false);
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public void CannotUpdateAvatarToDisallowed(bool writeToStore)
    {
        using TestContext context = this.GetServer();
        context.Database.DisallowAsset(TEST_ASSET_HASH, GameAssetType.Png, "cringe");

        if (writeToStore)
        {
            // The asset should be detected as disallowed regardless of whether it gets written to store
            context.GetDataStore().WriteToStore(TEST_ASSET_HASH, TestAsset);
            context.GetDataStore().WriteToStore("png/" + TEST_ASSET_HASH, TestAsset);
        }

        this.TryUpdateIcons(context, TEST_ASSET_HASH, TEST_ASSET_HASH, TEST_ASSET_HASH, Unauthorized, false);
    }

    [Test]
    public void CannotUpdateAvatarIfBlockedByAipi()
    {
        using TestContext context = this.GetServer();
        context.GetDataStore().WriteToStore(TEST_ASSET_HASH, TestAsset);
        context.GetDataStore().WriteToStore("png/" + TEST_ASSET_HASH, TestAsset);

        AipiService aipi = context.SetupAipi(0.0f, ["hi"], false); // instantly flag any textures sent to AIPI
        this.TryUpdateIcons(context, TEST_ASSET_HASH, TEST_ASSET_HASH, TEST_ASSET_HASH, UnprocessableContent, false);
    }

    [Test]
    public void UpdateShowModdedPlanets()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, user);

        // Disable and ensure the option is set to hide
        ApiUpdateUserRequest payload = new()
        {
            ShowModdedPlanets = false,
        };
        ApiResponse<ApiExtendedGameUserResponse>? response = client.PatchData<ApiExtendedGameUserResponse>("/api/v3/users/me", payload);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data!.ShowModdedPlanets, Is.False);

        context.Database.Refresh();
        Assert.That(context.Database.GetUserByObjectId(user.UserId)!.ShowModdedPlanets, Is.False);

        // Enable again and ensure the option is set to show
        payload.ShowModdedPlanets = true;
        response = client.PatchData<ApiExtendedGameUserResponse>("/api/v3/users/me", payload);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data!.ShowModdedPlanets, Is.True);

        context.Database.Refresh();
        Assert.That(context.Database.GetUserByObjectId(user.UserId)!.ShowModdedPlanets, Is.True);
    }
    
    [Test]
    public void UserDescriptionGetsTrimmed()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, user);

        ApiUpdateUserRequest payload = new()
        {
            Description = new string('S', 600),
        };
        ApiResponse<ApiGameUserResponse>? response = client.PatchData<ApiGameUserResponse>("/api/v3/users/me", payload);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Data!.Description.Length, Is.EqualTo(UgcLimits.DescriptionLimit));
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public void GetsUserCategories(bool showOnlineUsers)
    {
        using TestContext context = this.GetServer();

        // Prepare config
        context.Server.Value.GameServerConfig.PermitShowingOnlineUsers = showOnlineUsers;

        ApiListResponse<ApiCategoryResponse>? categories = context.Http.GetList<ApiCategoryResponse>("/api/v3/users");
        Assert.That(categories, Is.Not.Null);

        if (!showOnlineUsers)
        {
            Assert.That(categories!.ListInfo!.TotalItems, Is.Zero);
            return;
        }

        Assert.That(categories!.ListInfo!.TotalItems, Is.EqualTo(categories.Data!.Count));
        Assert.That(categories.ListInfo.TotalItems, Is.Not.Zero);
    }
    
    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public void GetsUserCategoriesWithPreviews(bool showOnlineUsers)
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();

        // Prepare config
        context.Server.Value.GameServerConfig.PermitShowingOnlineUsers = showOnlineUsers;

        ApiListResponse<ApiCategoryResponse>? categories = context.Http.GetList<ApiCategoryResponse>("/api/v3/users?includePreviews=true");
        Assert.That(categories, Is.Not.Null);

        if (!showOnlineUsers)
        {
            Assert.That(categories!.ListInfo!.TotalItems, Is.Zero);
            return;
        }
        
        ApiCategoryResponse? category = categories?.Data?.FirstOrDefault(c => c.ApiRoute == "newest");
        Assert.That(category, Is.Not.Null);
        Assert.That(category!.PreviewItem, Is.Not.Null);
        Assert.That(category!.PreviewItem, Is.InstanceOf<ApiGameUserResponse>());
    }
    
    [Test]
    public void DoesntGetUserCategoriesWithGarbledPreviews()
    {
        using TestContext context = this.GetServer();
        
        ApiListResponse<ApiCategoryResponse>? categories = context.Http.GetList<ApiCategoryResponse>("/api/v3/users?includePreviews=IIIIIIIIHEHAHAHAHAHAHAHA", false, true); // https://youtu.be/mpAnsf12JkA?t=2
        Assert.That(categories, Is.Not.Null);
        categories!.AssertErrorIsEqual(ApiValidationError.BooleanParseError);
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public void GetsNewestUsers(bool showOnlineUsers)
    {
        using TestContext context = this.GetServer();
        List<GameUser> users = [];
        const int usersCount = 10;

        // Prepare users
        for (int i = 0; i < usersCount; i++)
        {
            GameUser user = context.CreateUser();
            users.Add(user);
        }
        
        // Prepare config
        context.Server.Value.GameServerConfig.PermitShowingOnlineUsers = showOnlineUsers;

        if (!showOnlineUsers)
        {
            HttpResponseMessage message = context.Http.GetAsync("/api/v3/users/newest").Result;
            Assert.That(message.StatusCode, Is.EqualTo(NotFound));
            return;
        }

        ApiListResponse<ApiGameUserResponse>? response = context.Http.GetList<ApiGameUserResponse>("/api/v3/users/newest?count=20", false);
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response?.ListInfo, Is.Not.Null);
        Assert.That(response!.ListInfo!.TotalItems, Is.EqualTo(usersCount));
        Assert.That(response!.Data!, Has.Count.EqualTo(usersCount));

        int index = 0;
        users = users.OrderByDescending(u => u.JoinDate).ToList();
        foreach(ApiGameUserResponse user in response.Data!)
        {
            Assert.That(user.UserId, Is.EqualTo(users[index].UserId.ToString()));
            index++;
        }
    }

    [Test]
    public void OnlyIncludesOwnUserRelationsWhenSignedIn()
    {
        using TestContext context = this.GetServer();
        GameUser otherUser = context.CreateUser();
        GameUser me = context.CreateUser();

        // Try fetching the user without being signed in
        ApiResponse<ApiGameUserResponse>? response = context.Http.GetData<ApiGameUserResponse>($"/api/v3/users/name/{otherUser.Username}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.OwnRelations, Is.Null);
        
        // Sign in and then get user again
        using HttpClient client = context.GetAuthenticatedClient(TokenType.Api, me);
        response = client.GetData<ApiGameUserResponse>($"/api/v3/users/name/{otherUser.Username}");
        Assert.That(response?.Data, Is.Not.Null);
        Assert.That(response!.Data!.OwnRelations, Is.Not.Null);
    }
}