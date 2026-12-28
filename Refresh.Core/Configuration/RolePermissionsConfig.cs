using System.Diagnostics.CodeAnalysis;
using Bunkum.Core.Configuration;
using Microsoft.CSharp.RuntimeBinder;

namespace Refresh.Core.Configuration;

[SuppressMessage("ReSharper", "AutoPropertyCanBeMadeGetOnly.Global")]
[SuppressMessage("ReSharper", "RedundantDefaultMemberInitializer")]
public class RolePermissionsConfig : Config
{
    public override int CurrentConfigVersion => 1;
    public override int Version { get; set; } = 0;

    protected override void Migrate(int oldVer, dynamic oldConfig)
    {
        // Nothing for now, perms are migrated here from GameServerConfig
    }

    /// <summary>
    /// Role-specific permissions for normal users.
    /// </summary>
    public RolePermissions NormalUserPermissions = new();
    /// <summary>
    /// Role-specific permissions for trusted users and above.
    /// </summary>
    public RolePermissions TrustedUserPermissions = new();
}