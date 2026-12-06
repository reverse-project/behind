using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261206051221_CreateOperatorConnections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OperatorSecrets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                ProtectedValue = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorSecrets", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "OperatorConnections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Provider = table.Column<string>(type: "text", nullable: false),
                Account = table.Column<string>(type: "text", nullable: false),
                User = table.Column<string>(type: "text", nullable: false),
                Warehouse = table.Column<string>(type: "text", nullable: false),
                Database = table.Column<string>(type: "text", nullable: false),
                Schema = table.Column<string>(type: "text", nullable: false),
                Role = table.Column<string>(type: "text", nullable: false),
                Authentication = table.Column<string>(type: "text", nullable: false),
                SecretId = table.Column<Guid>(type: "uuid", nullable: false)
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
