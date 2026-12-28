using System.Diagnostics.CodeAnalysis;
using Bunkum.Core.Configuration;

namespace Refresh.Core.Configuration;

/// <summary>
/// Contains various configs related to registration and login behaviour, such as what platforms/auth methods are allowed, patchwork settings,
/// allowed registration methods etc.
/// </summary>
[SuppressMessage("ReSharper", "AutoPropertyCanBeMadeGetOnly.Global")]
[SuppressMessage("ReSharper", "RedundantDefaultMemberInitializer")]
public class AuthenticationConfig : Config
{
    public override int CurrentConfigVersion => 1;
    public override int Version { get; set; } = 0;

    protected override void Migrate(int oldVer, dynamic oldConfig)
    {
        // Nothing for now, initial configs are migrated here from GameServerConfig
    }

    public bool PermitPsnLogin { get; set; } = true;
    public bool PermitRpcnLogin { get; set; } = true;
    public bool PermitWebLogin { get; set; } = true;

    /// <summary>
    /// Secondary safety switch incase the PSN and RPCN toggles somehow fail.
    /// </summary>
    public bool PermitAllLogins { get; set; } = true;

    public PatchworkProperties Patchwork { get; set; } = new();

    /// <summary>
    /// Whether users may bypass ticket verification by opting into IP-address-based game login,
    /// where they manually whitelist their own IP address.
    /// </summary>
    public bool AllowUsersToUseIpAuthentication { get; set; } = false;

    /// <summary>
    /// Whether to verify the signatures of PSN and RPCN NP tickets.
    /// </summary>
    public bool UseTicketVerification { get; set; } = true;

    public bool RegistrationEnabled { get; set; } = true;
    public bool RequireGameLoginToRegister { get; set; } = false;

    /// <summary>
    /// Whether to unconditionally print data like token, token owner, remote IP, request URI etc during authentication outside of exceptions
    /// </summary>
    public bool PrintAuthenticationData { get; set; } = false;
}