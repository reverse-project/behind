using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261220182736_AddFanSubCatalogAliases : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubCatalogAliases",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                OwnerScope = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubCatalogAliases", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubCatalogAliases_Name",
            table: "FanSubCatalogAliases",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubCatalogAliases_OwnerScope_OwnerId",
            table: "FanSubCatalogAliases",
            columns: new[] { "OwnerScope", "OwnerId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubCatalogAliases");
    }
}
