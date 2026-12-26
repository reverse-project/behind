using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261220162606_AddFanSubReleaseTeamMemberships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseTeamMemberships",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                ReleaseId = table.Column<Guid>(type: "uuid", nullable: false),
                ReleaseVersion = table.Column<long>(type: "bigint", nullable: false),
                TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                TeamVersion = table.Column<long>(type: "bigint", nullable: false)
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
