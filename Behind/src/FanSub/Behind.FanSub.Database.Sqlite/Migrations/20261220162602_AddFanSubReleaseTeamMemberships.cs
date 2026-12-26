using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261220162602_AddFanSubReleaseTeamMemberships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseTeamMemberships",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReleaseVersion = table.Column<long>(type: "INTEGER", nullable: false),
                TeamId = table.Column<Guid>(type: "TEXT", nullable: false),
                TeamVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseTeamMemberships", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseTeamMemberships_ReleaseId_ReleaseVersion",
            table: "FanSubReleaseTeamMemberships",
            columns: new[] { "ReleaseId", "ReleaseVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseTeamMemberships_TeamId_TeamVersion",
            table: "FanSubReleaseTeamMemberships",
            columns: new[] { "TeamId", "TeamVersion" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubReleaseTeamMemberships");
    }
}
