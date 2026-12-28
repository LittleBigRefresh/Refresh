namespace Refresh.Common.Helpers;

public static class UrlHelper
{
    /// <summary>
    /// Reduces a configured URL such as "https://lbp.example.com/lbp" to its bare host
    /// ("lbp.example.com"). LBP Vita treats the CDNHostName/TelemetryServer value as a DNS
    /// hostname, so the scheme and path must be stripped.
    /// </summary>
    public static string GetBareHost(string url)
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
}
