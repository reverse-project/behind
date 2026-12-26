using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261220160101_AddFanSubReleaseFoundation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseChecklistItems",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Locale = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Completed = table.Column<bool>(type: "boolean", nullable: false),
                ReleaseId = table.Column<Guid>(type: "uuid", nullable: false),
                ReleaseVersion = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseChecklistItems", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubReleaseCredits",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                PersonName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Position = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Scope = table.Column<int>(type: "integer", nullable: false),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerScope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ReleaseId = table.Column<Guid>(type: "uuid", nullable: false),
                ReleaseVersion = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseCredits", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubReleases",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Locale = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Description = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                WorkUnitId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleases", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseChecklistItems_ReleaseId_ReleaseVersion",
            table: "FanSubReleaseChecklistItems",
            columns: new[] { "ReleaseId", "ReleaseVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseCredits_OwnerId_OwnerScope",
            table: "FanSubReleaseCredits",
            columns: new[] { "OwnerId", "OwnerScope" });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseCredits_ReleaseId_ReleaseVersion",
            table: "FanSubReleaseCredits",
            columns: new[] { "ReleaseId", "ReleaseVersion" });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleases_Locale",
            table: "FanSubReleases",
            column: "Locale");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleases_WorkUnitId",
            table: "FanSubReleases",
            column: "WorkUnitId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubReleaseChecklistItems");

        migrationBuilder.DropTable(
            name: "FanSubReleaseCredits");

        migrationBuilder.DropTable(
            name: "FanSubReleases");
    }
}
