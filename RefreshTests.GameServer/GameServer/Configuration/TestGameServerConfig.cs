using Refresh.Core.Configuration;
using Refresh.Database.Models.Assets;

namespace RefreshTests.GameServer.GameServer.Configuration;

public class TestGameServerConfig : GameServerConfig
{
    public void TestMigration(RolePermissionsConfig? rolePermsConfig = null, AuthenticationConfig? authConfig = null)
    {
        this.MigrateUsingOtherConfigs(this.Version, this, [rolePermsConfig ?? new RolePermissionsConfig(), authConfig ?? new AuthenticationConfig()]);
    }

    // Various attributes to migrate from
    public ConfigAssetFlags BlockedAssetFlags { get; set; } = new(AssetFlags.Dangerous | AssetFlags.Modded);
    public ConfigAssetFlags BlockedAssetFlagsForTrustedUsers { get; set; } = new(AssetFlags.Dangerous | AssetFlags.Modded);
    public bool ReadOnlyMode { get; set; } = false;
    public bool ReadonlyModeForTrustedUsers { get; set; } = false;
    public TestEntityUploadRateLimitProperties TimedLevelUploadLimits { get; set; } = new()
    {
        Enabled = false,
        TimeSpanHours = 24,
        LevelQuota = 10,
    };

    public int MaximumAssetSafetyLevel { get; set; } = 0;
    public int MaximumAssetSafetyLevelForTrustedUsers { get; set; } = 0;
    public int UserFilesizeQuota { get; set; } = 141;

    public RolePermissions NormalUserPermissions = new();
    public RolePermissions TrustedUserPermissions = new();

    public bool PermitPsnLogin { get; set; } = true;
    public bool PermitRpcnLogin { get; set; } = true;
    public bool PermitWebLogin { get; set; } = true;
    public bool PermitAllLogins { get; set; } = true;

    public bool EnforcePatchwork { get; set; } = new();
    public int RequiredPatchworkMajorVersion { get; set; } = new();
    public int RequiredPatchworkMinorVersion { get; set; } = new();
    public bool AllowJoinKeylessPatchwork { get; set; } = new();
    public bool AllowUsersToUseIpAuthentication { get; set; } = false;
    public bool UseTicketVerification { get; set; } = true;

    public bool RegistrationEnabled { get; set; } = true;
    public bool RequireGameLoginToRegister { get; set; } = false;
    public bool PrintAuthenticationData { get; set; } = false;
}