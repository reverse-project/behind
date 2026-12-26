using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261221074045_AddFanSubCatalogLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubCatalogLinks",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerScope = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubCatalogLinks", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubCatalogLinks_OwnerScope_OwnerId",
            table: "FanSubCatalogLinks",
            columns: new[] { "OwnerScope", "OwnerId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubCatalogLinks");
    }
}
