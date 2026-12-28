using Bunkum.Core.Configuration;
using NotEnoughLogs;
using Refresh.Core.Configuration;
using Refresh.Database.Models.Assets;

namespace RefreshTests.GameServer.GameServer.Configuration;

public class TestGameServerConfig : GameServerConfig
{
    public ConfigStore TestMigration(Logger logger, string rootDirectory)
    {
        // Ensure root directory is created
        Directory.CreateDirectory(rootDirectory);

        string rolePermsPath = Path.Combine(rootDirectory, "userRolePermissions.json");
        string authPath = Path.Combine(rootDirectory, "authentication.json");

        // Need to use LoadFromJsonFile() on both new configs, because GameServerConfig.MigrateUsingOtherConfigs()
        // calls SaveToJsonFile() on them, which throws if Filename is not set, but Filename's setter is private.
        RolePermissionsConfig rolePermsConfig = Config.LoadFromJsonFile<RolePermissionsConfig>(rolePermsPath, logger);
        AuthenticationConfig authConfig = Config.LoadFromJsonFile<AuthenticationConfig>(authPath, logger);

        this.MigrateUsingOtherConfigs(this.Version, this, [rolePermsConfig, authConfig]);

        // TODO since we already have to write the two new configs to filesystem, maybe we should also write the main config after migration

        return new ConfigStore()
        {
            GameServer = this,
            RolePermissions = rolePermsConfig,
            Authentication = authConfig,
        };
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

    public bool EnforcePatchwork { get; set; } = true;
    public int RequiredPatchworkMajorVersion { get; set; } = 1;
    public int RequiredPatchworkMinorVersion { get; set; } = 0;
    public bool AllowJoinKeylessPatchwork { get; set; } = false;
    public bool AllowUsersToUseIpAuthentication { get; set; } = false;
    public bool UseTicketVerification { get; set; } = true;

    public bool RegistrationEnabled { get; set; } = true;
    public bool RequireGameLoginToRegister { get; set; } = false;
    public bool PrintAuthenticationData { get; set; } = false;
}