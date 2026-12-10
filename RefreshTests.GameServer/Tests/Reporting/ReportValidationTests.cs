using System.Reflection;
using System.Text;
using System.Security.Cryptography;
using Refresh.Common.Helpers;
using Refresh.Database.Models.Authentication;
using Refresh.Database;
using Refresh.Database.Models.Users;
using RefreshTests.GameServer.Extensions;
using Refresh.Database.Models.Assets;
using Refresh.Database.Models.Levels;
using Refresh.Database.Models.Photos;
using Refresh.Database.Models.Reports;
using Refresh.Interfaces.Game.Types.Report;
using Refresh.Database.Models.Relations;
using Refresh.Interfaces.APIv3.Endpoints.DataTypes.Request;

namespace RefreshTests.GameServer.Tests.Reporting;

[NonParallelizable]
[TestFixture(true)]
[TestFixture(false)]
public class ReportValidationTests : GameServerTest
{
    private const string TEST_ASSET_HASH = "0ec63b140374ba704a58fa0c743cb357683313dd";
    private static readonly byte[] TestAsset = ResourceHelper.ReadResource("RefreshTests.GameServer.Resources.1x1.png", Assembly.GetExecutingAssembly());
    
    private readonly bool _redirectToPhotos;

    public ReportValidationTests(bool redirectToPhotos)
    {
        this._redirectToPhotos = redirectToPhotos;
    }

    [Test]
    [TestCase("")]
    [TestCase("0")]
    [TestCase("g")]
    [TestCase("g1087")]
    [TestCase("g18406")] // valid texture GUIDs are also blocked
    [TestCase("lol")]
    public void CannotUploadGriefReportWithNonHashPhoto(string photoRef)
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        GameLevel level = context.CreateLevel(user);

        context.Database.UpdateUserData(user, new ApiUpdateUserRequest
        {
            RedirectGriefReportsToPhotos = this._redirectToPhotos
        });

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Game, TokenGame.LittleBigPlanet1, TokenPlatform.PS3, user);
        SerializedGriefReport report = context.CreateGriefReport(photoRef, level, []);
        
        HttpResponseMessage response = client.PostAsync("/lbp/grief", new StringContent(report.AsXML())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(BadRequest));

        context.Database.Refresh();

        // Ensure no reports or photos were created from this
        Assert.That(context.Database.GetTotalGriefReportCount(), Is.Zero);
        Assert.That(context.Database.GetTotalPhotoCount(), Is.Zero);
    }

    // TODO adjust once we allow BetaBuild to upload grief reports with missing assets
    [Test]
    public void CannotUploadGriefReportWithMissingPhoto()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        GameLevel level = context.CreateLevel(user);

        context.Database.UpdateUserData(user, new ApiUpdateUserRequest
        {
            RedirectGriefReportsToPhotos = this._redirectToPhotos
        });

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Game, TokenGame.LittleBigPlanet1, TokenPlatform.PS3, user);
        SerializedGriefReport report = context.CreateGriefReport(TEST_ASSET_HASH, level, []);
        
        HttpResponseMessage response = client.PostAsync("/lbp/grief", new StringContent(report.AsXML())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(NotFound));

        context.Database.Refresh();

        // Ensure no reports or photos were created from this
        Assert.That(context.Database.GetTotalGriefReportCount(), Is.Zero);
        Assert.That(context.Database.GetTotalPhotoCount(), Is.Zero);
    }

    [Test]
    public void CannotUploadGriefReportWithDisallowedPhoto()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        GameLevel level = context.CreateLevel(user);

        context.Database.UpdateUserData(user, new ApiUpdateUserRequest
        {
            RedirectGriefReportsToPhotos = this._redirectToPhotos
        });

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Game, TokenGame.LittleBigPlanet1, TokenPlatform.PS3, user);

        //Upload our """photo"""
        HttpResponseMessage response = client.PostAsync($"/lbp/upload/{TEST_ASSET_HASH}", new ReadOnlyMemoryContent(TestAsset)).Result;
        Assert.That(response.StatusCode, Is.EqualTo(OK));

        // Disallow now, because we block uploads of disallowed assets too
        context.Database.DisallowAsset(TEST_ASSET_HASH, GameAssetType.Png, "cringe");
        SerializedGriefReport report = context.CreateGriefReport(TEST_ASSET_HASH, level, []);
        
        response = client.PostAsync("/lbp/grief", new StringContent(report.AsXML())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(Unauthorized));

        context.Database.Refresh();

        // Ensure no reports or photos were created from this
        Assert.That(context.Database.GetTotalGriefReportCount(), Is.Zero);
        Assert.That(context.Database.GetTotalPhotoCount(), Is.Zero);
    }

    [Test]
    public void OnlyUseAipiOnReportPhotoIfRedirect()
    {
        // TODO refactor SetupAipi()
    }

    [Test]
    public void CannotUploadGriefReportWithDuplicatePhoto()
    {
        using TestContext context = this.GetServer();
        GameUser user = context.CreateUser();
        GameLevel level = context.CreateLevel(user);

        context.Database.UpdateUserData(user, new ApiUpdateUserRequest
        {
            RedirectGriefReportsToPhotos = this._redirectToPhotos
        });

        using HttpClient client = context.GetAuthenticatedClient(TokenType.Game, TokenGame.LittleBigPlanet1, TokenPlatform.PS3, user);

        //Upload our """photo"""
        ReadOnlySpan<byte> imageResourceA = new(Encoding.ASCII.GetBytes($"TEX A"));
        string imageHashA = BitConverter.ToString(SHA1.HashData(imageResourceA)).Replace("-", "").ToLower();

        HttpResponseMessage response = client.PostAsync($"/lbp/upload/{imageHashA}", new ReadOnlyMemoryContent(imageResourceA.ToArray())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(OK));

        // Upload report the first time
        SerializedGriefReport report = context.CreateGriefReport(imageHashA, level, []);
        
        response = client.PostAsync("/lbp/grief", new StringContent(report.AsXML())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(OK));

        // Try to upload again, with the same screenshot
        response = client.PostAsync("/lbp/grief", new StringContent(report.AsXML())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(BadRequest));

        // Change screenshot and upload again
        ReadOnlySpan<byte> imageResourceB = new(Encoding.ASCII.GetBytes($"TEX B"));
        string imageHashB = BitConverter.ToString(SHA1.HashData(imageResourceB)).Replace("-", "").ToLower();

        response = client.PostAsync($"/lbp/upload/{imageHashB}", new ReadOnlyMemoryContent(imageResourceB.ToArray())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(OK));

        report.JpegHash = imageHashB;
        response = client.PostAsync("/lbp/grief", new StringContent(report.AsXML())).Result;
        Assert.That(response.StatusCode, Is.EqualTo(OK));

        context.Database.Refresh();

        // Ensure only one photo or report exists at all, and test the get photo/report by hash DB methods along the way
        if (this._redirectToPhotos)
        {
            Assert.That(context.Database.GetTotalPhotoCount(), Is.EqualTo(2));
            Assert.That(context.Database.GetPhotoByAnyHash(imageHashA, imageHashA, imageHashA, null), Is.Not.Null);
            Assert.That(context.Database.GetPhotoByAnyHash(imageHashB, imageHashB, imageHashB, null), Is.Not.Null);
            Assert.That(context.Database.GetReportByScreenshotHash(imageHashA), Is.Null);
            Assert.That(context.Database.GetReportByScreenshotHash(imageHashB), Is.Null);
            Assert.That(context.Database.GetTotalGriefReportCount(), Is.Zero);
        }
        else
        {
            Assert.That(context.Database.GetTotalGriefReportCount(), Is.EqualTo(2));
            Assert.That(context.Database.GetPhotoByAnyHash(imageHashA, imageHashA, imageHashA, null), Is.Null);
            Assert.That(context.Database.GetPhotoByAnyHash(imageHashB, imageHashB, imageHashB, null), Is.Null);
            Assert.That(context.Database.GetReportByScreenshotHash(imageHashA), Is.Not.Null);
            Assert.That(context.Database.GetReportByScreenshotHash(imageHashB), Is.Not.Null);
            Assert.That(context.Database.GetTotalPhotoCount(), Is.Zero);
        }
    }
}