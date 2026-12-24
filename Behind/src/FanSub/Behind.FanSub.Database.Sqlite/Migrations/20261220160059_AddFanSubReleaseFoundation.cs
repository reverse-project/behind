using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261220160059_AddFanSubReleaseFoundation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseChecklistItems",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                Text = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                Locale = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                Completed = table.Column<bool>(type: "INTEGER", nullable: false),
                ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReleaseVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseChecklistItems", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubReleaseCredits",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                PersonName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Position = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Scope = table.Column<int>(type: "INTEGER", nullable: false),
                OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                OwnerScope = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReleaseVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseCredits", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubReleases",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                Locale = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Description = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: false),
                WorkUnitId = table.Column<Guid>(type: "TEXT", nullable: false)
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
