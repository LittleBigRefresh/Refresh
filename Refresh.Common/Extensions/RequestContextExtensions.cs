using System.Net;
using Bunkum.Core;
using JetBrains.Annotations;

namespace Refresh.Common.Extensions;

public static class RequestContextExtensions
{
    [Pure]
    public static (int, int) GetPageData(this RequestContext context, int maxCount = 100)
    {
        bool api = context.IsApi();
        return context.GetPageData(context.QueryString[api ? "skip" : "pageStart"], context.QueryString[api ? "count" : "pageSize"], maxCount);
    }

    public static (int, int) GetPageData(this RequestContext context, string? skipStr, string? countStr, int maxCount = 100)
    {
        bool parsed = int.TryParse(skipStr, out int skip);
        if (parsed) skip--; // If we parsed, subtract the number of items to skip by one to prevent an off-by-one.
        
        parsed = int.TryParse(countStr, out int count);
        if (!parsed) count = 20; // Default items in a page
        
        count = Math.Clamp(count, 0, maxCount);
        skip = Math.Max(0, skip);

        return (skip, count);
    }

    [Pure]
    public static bool IsPSP(this RequestContext context) => context.RequestHeaders.Get("User-Agent") == "LBPPSP CLIENT";

    [Pure]
    public static bool IsApi(this RequestContext context) => context.Url.AbsolutePath.StartsWith("/api/");

    [Pure]
    public static bool IsPatchworkVersionValid(this RequestContext context, int requiredMajor, int requiredMinor, bool allowNoJoinKeyMarker = false)
    {
        ReadOnlySpan<char> userAgent = context.RequestHeaders.Get("User-Agent").AsSpan();
        if (userAgent.IsEmpty)
            return false;

        return IsPatchworkVersionValid(userAgent, requiredMajor, requiredMinor, allowNoJoinKeyMarker);
    }

    [Pure]
    public static bool IsPatchworkVersionValid(ReadOnlySpan<char> userAgent, int requiredMajor, int requiredMinor, bool allowNoJoinKeyMarker = false)
    {
        // example: PatchworkLBP2 1.0
        const string namePrefix = "PatchworkLBP";
        int versionPos = namePrefix.Length + 2;

        // does the useragent even match patchwork's name?
        if (!userAgent.StartsWith(namePrefix))
            return false;
        
        // is the game version valid?
        char gameVersion = userAgent[namePrefix.Length];
        if (gameVersion is not '1' and not '2' and not '3' and not 'V')
            return false;

        // The version is the first space-delimited token; everything after it is a platform-specific
        // trailer (empty on PS3, " libhttp/3.74 (PS Vita)" on Vita).
        ReadOnlySpan<char> afterName = userAgent[versionPos..];
        int spaceIndex = afterName.IndexOf(' ');
        ReadOnlySpan<char> versionString = spaceIndex == -1 ? afterName : afterName[..spaceIndex];
        ReadOnlySpan<char> trailer = spaceIndex == -1 ? ReadOnlySpan<char>.Empty : afterName[spaceIndex..];

        // Patchwork appends " NK" (no join key) right after the version when lobby passwords are
        // disabled, e.g. "PatchworkLBPV 1.0 NK libhttp/3.74 (PS Vita)" or "PatchworkLBP2 1.0 NK".
        // Reject those clients unless the server opts in; if it does, drop the marker and validate
        // the rest as if it were never there.
        if (trailer.StartsWith(" NK"))
        {
            if (!allowNoJoinKeyMarker)
                return false;

            trailer = trailer[3..];
        }

        if (gameVersion == 'V')
        {
            // the Vita's HTTP library appends e.g. " libhttp/3.74 (PS Vita)"
            if (!trailer.StartsWith(" libhttp/") || !trailer.EndsWith(" (PS Vita)"))
                return false;
        }
        else if (!trailer.IsEmpty)
        {
            // non-Vita builds must carry nothing after the version
            return false;
        }

        // does the version string parse out?
        if (!Version.TryParse(versionString, out Version? version))
            return false;

        // are we on a supported version?
        if ((version.Major < requiredMajor) || (version.Major == requiredMajor && version.Minor < requiredMinor))
            return false;

        // if everything held up, this client is up to date on security patches!
        return true;
    }
    
    [Pure]
    public static string RemoteIp(this RequestContext context) => ((IPEndPoint)context.RemoteEndpoint).Address.ToString();
}