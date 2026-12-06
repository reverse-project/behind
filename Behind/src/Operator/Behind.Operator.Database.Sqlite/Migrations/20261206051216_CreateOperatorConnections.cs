using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261206051216_CreateOperatorConnections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OperatorSecrets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                ProtectedValue = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorSecrets", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "OperatorConnections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", nullable: false),
                Account = table.Column<string>(type: "TEXT", nullable: false),
                User = table.Column<string>(type: "TEXT", nullable: false),
                Warehouse = table.Column<string>(type: "TEXT", nullable: false),
                Database = table.Column<string>(type: "TEXT", nullable: false),
                Schema = table.Column<string>(type: "TEXT", nullable: false),
                Role = table.Column<string>(type: "TEXT", nullable: false),
                Authentication = table.Column<string>(type: "TEXT", nullable: false),
                SecretId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorConnections", x => x.Id);
                table.ForeignKey(
                    name: "FK_OperatorConnections_OperatorSecrets_SecretId",
                    column: x => x.SecretId,
                    principalTable: "OperatorSecrets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OperatorConnections_SecretId",
            table: "OperatorConnections",
            column: "SecretId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OperatorConnections");

        migrationBuilder.DropTable(
            name: "OperatorSecrets");
    }
}
