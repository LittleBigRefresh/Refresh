using Bunkum.Core;
using NotEnoughLogs;
using Refresh.Core.Configuration;
using Refresh.Database.Models.Assets;
using RefreshTests.GameServer.GameServer.Configuration;

namespace RefreshTests.GameServer.Tests.Configs;

public class GameServerConfigTests : GameServerTest
{
    private readonly Logger _logger;
    private readonly string _rootDirectory;

    public GameServerConfigTests()
    {
        using Logger logger = GameServerTest.Logger;
        this._logger = logger;

        // Ensure test config directory is created
        this._rootDirectory = Path.Combine(BunkumFileSystem.DataDirectory, $"RefreshTests/{nameof(GameServerConfigTests)}");
        Directory.CreateDirectory(this._rootDirectory);
    }

    [Test]
    public void MigratesRolePermsFromVersion26()
    {
        using Logger logger = GameServerTest.Logger;
        TestGameServerConfig config = new()
        {
            Version = 26,
            ReadOnlyMode = true,
            ReadonlyModeForTrustedUsers = false,
            TimedLevelUploadLimits = new()
            {
                Enabled = true,
                TimeSpanHours = 67,
                LevelQuota = 2,
            },
            BlockedAssetFlags = new(AssetFlags.Dangerous | AssetFlags.Media),
            BlockedAssetFlagsForTrustedUsers = new(AssetFlags.Modded),
            UserFilesizeQuota = 141,
        };

        RolePermissionsConfig roleConfig = config.TestMigration(logger, Path.Combine(this._rootDirectory, nameof(MigratesRolePermsFromVersion26))).RolePermissions;

        Assert.That(roleConfig.NormalUserPermissions.ReadOnlyMode, Is.True);
        Assert.That(roleConfig.TrustedUserPermissions.ReadOnlyMode, Is.False);

        Assert.That(roleConfig.NormalUserPermissions.LevelUploadRateLimit.Enabled, Is.True);
        Assert.That(roleConfig.TrustedUserPermissions.LevelUploadRateLimit.Enabled, Is.True);

        Assert.That(roleConfig.NormalUserPermissions.LevelUploadRateLimit.TimeSpanHours, Is.EqualTo(67));
        Assert.That(roleConfig.TrustedUserPermissions.LevelUploadRateLimit.TimeSpanHours, Is.EqualTo(67));

        Assert.That(roleConfig.NormalUserPermissions.LevelUploadRateLimit.UploadQuota, Is.EqualTo(2));
        Assert.That(roleConfig.TrustedUserPermissions.LevelUploadRateLimit.UploadQuota, Is.EqualTo(2));

        Assert.That(roleConfig.NormalUserPermissions.BlockedAssetFlags.ToAssetFlags(), Is.EqualTo(AssetFlags.Dangerous | AssetFlags.Media));
        Assert.That(roleConfig.TrustedUserPermissions.BlockedAssetFlags.ToAssetFlags(), Is.EqualTo(AssetFlags.Modded));

        Assert.That(roleConfig.NormalUserPermissions.UserFilesizeQuota, Is.EqualTo(141));
        Assert.That(roleConfig.TrustedUserPermissions.UserFilesizeQuota, Is.EqualTo(141));
    }

    [Test]
    public void MigratesEntityUploadRateLimitsFromVersion27()
    {
        using Logger logger = GameServerTest.Logger;
        TestGameServerConfig config = new()
        {
            Version = 27,
            NormalUserPermissions = new TestRolePermissions()
            {
                TimedLevelUploadLimits = new()
                {
                    Enabled = true,
                    TimeSpanHours = 1234567,
                    LevelQuota = 852094,
                },
            },
            TrustedUserPermissions = new TestRolePermissions()
            {
                TimedLevelUploadLimits = new()
                {
                    Enabled = false,
                    TimeSpanHours = 230,
                    LevelQuota = 7122036,
                },
            },
        };

        RolePermissionsConfig roleConfig = config.TestMigration(logger, Path.Combine(this._rootDirectory, nameof(MigratesEntityUploadRateLimitsFromVersion27))).RolePermissions;

        Assert.That(roleConfig.NormalUserPermissions.LevelUploadRateLimit.Enabled, Is.True);
        Assert.That(roleConfig.NormalUserPermissions.LevelUploadRateLimit.TimeSpanHours, Is.EqualTo(1234567));
        Assert.That(roleConfig.NormalUserPermissions.LevelUploadRateLimit.UploadQuota, Is.EqualTo(852094));

        Assert.That(roleConfig.TrustedUserPermissions.LevelUploadRateLimit.Enabled, Is.False);
        Assert.That(roleConfig.TrustedUserPermissions.LevelUploadRateLimit.TimeSpanHours, Is.EqualTo(230));
        Assert.That(roleConfig.TrustedUserPermissions.LevelUploadRateLimit.UploadQuota, Is.EqualTo(7122036));
    }

    [Test]
    public void MigratesRolePermsFromVersion17()
    {
        using Logger logger = GameServerTest.Logger;
        TestGameServerConfig config = new()
        {
            Version = 17,
            MaximumAssetSafetyLevel = 1,
            MaximumAssetSafetyLevelForTrustedUsers = 2,
        };

        RolePermissionsConfig roleConfig = config.TestMigration(logger, Path.Combine(this._rootDirectory, nameof(MigratesRolePermsFromVersion17))).RolePermissions;

        Assert.That(roleConfig.NormalUserPermissions.BlockedAssetFlags.ToAssetFlags(), Is.EqualTo(AssetFlags.Dangerous | AssetFlags.Modded));
        Assert.That(roleConfig.TrustedUserPermissions.BlockedAssetFlags.ToAssetFlags(), Is.EqualTo(AssetFlags.Dangerous));
    }

    [Test]
    [TestCase(30)]
    [TestCase(26)]
    public void MigratesAuthSettings(int fromVersion)
    {
        using Logger logger = GameServerTest.Logger;
        TestGameServerConfig config = new()
        {
            Version = fromVersion,
            PermitPsnLogin = false,
            PermitRpcnLogin = false,
            PermitWebLogin = false,
            PermitAllLogins = false,

            EnforcePatchwork = false,
            RequiredPatchworkMajorVersion = 2,
            RequiredPatchworkMinorVersion = 67,
            AllowJoinKeylessPatchwork = fromVersion >= 30, // false by default, so don't set if version is too low

            AllowUsersToUseIpAuthentication = true,
            UseTicketVerification = false,
            RegistrationEnabled = false,
            RequireGameLoginToRegister = true,
            PrintAuthenticationData = true,
        };

        AuthenticationConfig authConfig = config.TestMigration(logger, Path.Combine(this._rootDirectory, $"{nameof(MigratesAuthSettings)}({fromVersion})")).Authentication;

        Assert.That(authConfig.PermitPsnLogin, Is.False);
        Assert.That(authConfig.PermitRpcnLogin, Is.False);
        Assert.That(authConfig.PermitWebLogin, Is.False);
        Assert.That(authConfig.PermitAllLogins, Is.False);

        Assert.That(authConfig.Patchwork.EnforcePatchwork, Is.False);
        Assert.That(authConfig.Patchwork.RequiredMajorVersion, Is.EqualTo(2));
        Assert.That(authConfig.Patchwork.RequiredMinorVersion, Is.EqualTo(67));
        Assert.That(authConfig.Patchwork.AllowJoinKeylessPatchwork, Is.EqualTo(fromVersion >= 30));

        Assert.That(authConfig.AllowUsersToUseIpAuthentication, Is.True);
        Assert.That(authConfig.UseTicketVerification, Is.False);
        Assert.That(authConfig.RegistrationEnabled, Is.False);
        Assert.That(authConfig.RequireGameLoginToRegister, Is.True);
        Assert.That(authConfig.PrintAuthenticationData, Is.True);
    }
}