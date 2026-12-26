using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261220185209_AddFanSubTeamMemberAccountLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubTeamMemberAccountLinks",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                RequestedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                DecisionNote = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                MemberIndex = table.Column<int>(type: "INTEGER", nullable: false),
                RemovalRequestedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                RemovalRequestedBy = table.Column<Guid>(type: "TEXT", nullable: true),
                ReviewedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                ReviewedBy = table.Column<Guid>(type: "TEXT", nullable: true),
                TeamId = table.Column<Guid>(type: "TEXT", nullable: false),
                TeamVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubTeamMemberAccountLinks", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubTeamMemberAccountLinks_AccountId",
            table: "FanSubTeamMemberAccountLinks",
            column: "AccountId");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubTeamMemberAccountLinks_TeamId_TeamVersion_MemberIndex",
            table: "FanSubTeamMemberAccountLinks",
            columns: new[] { "TeamId", "TeamVersion", "MemberIndex" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubTeamMemberAccountLinks");
    }
}
