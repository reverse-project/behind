using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261220164412_AddFanSubTeamRegistrationRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubTeamRegistrationRequests",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                SubmittedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ReviewedBy = table.Column<Guid>(type: "TEXT", nullable: true),
                ReviewedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                DecisionNote = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                TeamId = table.Column<Guid>(type: "TEXT", nullable: false),
                TeamVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubTeamRegistrationRequests", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubTeamRegistrationRequests_TeamId_TeamVersion",
            table: "FanSubTeamRegistrationRequests",
            columns: new[] { "TeamId", "TeamVersion" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubTeamRegistrationRequests");
    }
}
