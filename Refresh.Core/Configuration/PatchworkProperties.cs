namespace Refresh.Core.Configuration;

public class PatchworkProperties
{
    /// <summary>
    /// Should all game logins be required to use Patchwork?
    /// </summary>
    public bool EnforcePatchwork { get; set; } = true;

    /// <summary>
    /// The minimum required major version of Patchwork on the client to be able to connect.
    /// </summary>
    public int RequiredMajorVersion { get; set; } = 1;

    /// <summary>
    /// The minimum required minor version of Patchwork on the client to be able to connect.
    /// </summary>
    public int RequiredMinorVersion { get; set; } = 0;

    /// <summary>
    /// Whether to accept Patchwork clients whose User-Agent carries the " NK" (no join key) marker,
    /// which Patchwork appends when lobby passwords are disabled (e.g. "PatchworkLBPV 1.0 NK libhttp/3.74 (PS Vita)").
    /// When false, those clients fail the Patchwork version check, preserving the previous behaviour.
    /// </summary>
    public bool AllowJoinKeylessPatchwork { get; set; } = false;
}