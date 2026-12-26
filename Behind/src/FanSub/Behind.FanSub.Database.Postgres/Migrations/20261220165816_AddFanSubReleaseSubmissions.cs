using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261220165816_AddFanSubReleaseSubmissions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseSubmissions",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                SubmittedBy = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                DecisionNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ReleaseId = table.Column<Guid>(type: "uuid", nullable: false),
                ReleaseVersion = table.Column<long>(type: "bigint", nullable: false),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                SubmitterTeamId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseSubmissions", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseSubmissions_ReleaseId_ReleaseVersion",
            table: "FanSubReleaseSubmissions",
            columns: new[] { "ReleaseId", "ReleaseVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseSubmissions_SubmitterTeamId",
            table: "FanSubReleaseSubmissions",
            column: "SubmitterTeamId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubReleaseSubmissions");
    }
}
