using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261221214158_AddWorkTeamAssignments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubWorkTeamAssignments",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                WorkId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubWorkTeamAssignments", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorkTeamAssignments_TeamId",
            table: "FanSubWorkTeamAssignments",
            column: "TeamId");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorkTeamAssignments_WorkId",
            table: "FanSubWorkTeamAssignments",
            column: "WorkId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubWorkTeamAssignments");
    }
}
