using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261205203856_CreateOperatorData : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OperatorDataKeys",
            columns: table => new
            {
                ModelKey = table.Column<Guid>(type: "TEXT", nullable: false),
                ProtectedKey = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorDataKeys", x => x.ModelKey);
            });

        migrationBuilder.CreateTable(
            name: "OperatorDataRecords",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                ModelKey = table.Column<Guid>(type: "TEXT", nullable: false),
                ModelVersion = table.Column<long>(type: "INTEGER", nullable: false),
                IdentityFingerprint = table.Column<string>(type: "TEXT", nullable: false),
                DataFingerprint = table.Column<string>(type: "TEXT", nullable: false),
                ProtectedValues = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorDataRecords", x => new { x.Key, x.Version });
                table.ForeignKey(
                    name: "FK_OperatorDataRecords_OperatorDataKeys_ModelKey",
                    column: x => x.ModelKey,
                    principalTable: "OperatorDataKeys",
                    principalColumn: "ModelKey");
                table.ForeignKey(
                    name: "FK_OperatorDataRecords_OperatorEntities_ModelKey_ModelVersion",
                    columns: x => new { x.ModelKey, x.ModelVersion },
                    principalTable: "OperatorEntities",
                    principalColumns: new[] { "Key", "Version" });
            });

        migrationBuilder.CreateIndex(
            name: "IX_OperatorDataRecords_ModelKey_ModelVersion",
            table: "OperatorDataRecords",
            columns: new[] { "ModelKey", "ModelVersion" });

        migrationBuilder.CreateIndex(
            name: "UX_OperatorDataIdentityRevision",
            table: "OperatorDataRecords",
            columns: new[] { "ModelKey", "IdentityFingerprint", "Version" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OperatorDataRecords");

        migrationBuilder.DropTable(
            name: "OperatorDataKeys");
    }
}
