using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261220152848_CreateFanSubCatalog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubGenres",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubGenres", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubIntellectualProperties",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubIntellectualProperties", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubIntellectualPropertyGenres",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                GenreId = table.Column<Guid>(type: "uuid", nullable: false),
                IntellectualPropertyId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubIntellectualPropertyGenres", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubWorkGenres",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                GenreId = table.Column<Guid>(type: "uuid", nullable: false),
                WorkId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubWorkGenres", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubWorkRelationships",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                SourceWorkId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetWorkId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubWorkRelationships", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubWorks",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                IntellectualPropertyId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubWorks", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "FanSubWorkUnits",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Position = table.Column<int>(type: "integer", nullable: false),
                WorkId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubWorkUnits", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubGenres_Name",
            table: "FanSubGenres",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubIntellectualProperties_Name",
            table: "FanSubIntellectualProperties",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubIntellectualPropertyGenres_IntellectualPropertyId_Gen~",
            table: "FanSubIntellectualPropertyGenres",
            columns: new[] { "IntellectualPropertyId", "GenreId" });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorkGenres_WorkId_GenreId",
            table: "FanSubWorkGenres",
            columns: new[] { "WorkId", "GenreId" });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorkRelationships_SourceWorkId",
            table: "FanSubWorkRelationships",
            column: "SourceWorkId");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorkRelationships_TargetWorkId",
            table: "FanSubWorkRelationships",
            column: "TargetWorkId");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorks_IntellectualPropertyId",
            table: "FanSubWorks",
            column: "IntellectualPropertyId");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorks_Name",
            table: "FanSubWorks",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorkUnits_WorkId_Position",
            table: "FanSubWorkUnits",
            columns: new[] { "WorkId", "Position" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubGenres");

        migrationBuilder.DropTable(
            name: "FanSubIntellectualProperties");

        migrationBuilder.DropTable(
            name: "FanSubIntellectualPropertyGenres");

        migrationBuilder.DropTable(
            name: "FanSubWorkGenres");

        migrationBuilder.DropTable(
            name: "FanSubWorkRelationships");

        migrationBuilder.DropTable(
            name: "FanSubWorks");

        migrationBuilder.DropTable(
            name: "FanSubWorkUnits");
    }
}
