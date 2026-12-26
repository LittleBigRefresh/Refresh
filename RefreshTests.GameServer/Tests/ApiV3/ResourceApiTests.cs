using System.Net;

namespace RefreshTests.GameServer.Tests.ApiV3;

public class ResourceApiTests : GameServerTest
{
    [Test]
    [TestCase("/api/v3/assets/{0}/download")]
    [TestCase("/api/v3/assets/psp/{0}/download")]
    [TestCase("/api/v3/assets/{0}/image")]
    [TestCase("/api/v3/assets/psp/{0}/image")]
    public void MissingAssetHasShortCacheHeader(string routeFormat)
    {
        using TestContext context = this.GetServer();
        string hash = new('0', 40);

        using HttpResponseMessage response = context.Http.GetAsync(string.Format(routeFormat, hash)).Result;

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(response.Headers.CacheControl?.MaxAge, Is.EqualTo(TimeSpan.FromMinutes(5)));
    }
}
