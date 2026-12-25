using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Refresh.Database.Migrations;

/// <inheritdoc />
[DbContext(typeof(GameDatabaseContext))]
[Migration("20261225142541_UpgradeToEF11")]
public partial class _20261225142541_UpgradeToEF11 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {

    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {

    }
}
