using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Accounting.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261211083443_CreateAccountingSpaces : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccountingFamilyPermissions",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                FamilySpaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                Permissions = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountingFamilyPermissions", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "AccountingFamilySpaces",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                OwnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountingFamilySpaces", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_AccountingFamilyPermissions_FamilySpaceId_UserId_Version",
            table: "AccountingFamilyPermissions",
            columns: new[] { "FamilySpaceId", "UserId", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AccountingFamilySpaces_OwnerId",
            table: "AccountingFamilySpaces",
            column: "OwnerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccountingFamilyPermissions");

        migrationBuilder.DropTable(
            name: "AccountingFamilySpaces");
    }
}
