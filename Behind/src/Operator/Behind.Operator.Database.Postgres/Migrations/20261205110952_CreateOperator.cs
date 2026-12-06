using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261205110952_CreateOperator : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OperatorGraphs",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                DocumentJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorGraphs", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "OperatorRuns",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                StateJson = table.Column<string>(type: "text", nullable: false),
                GraphKey = table.Column<Guid>(type: "uuid", nullable: false),
                GraphVersion = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OperatorRuns", x => new { x.Key, x.Version });
                table.ForeignKey(
                    name: "FK_OperatorRuns_OperatorGraphs_GraphKey_GraphVersion",
                    columns: x => new { x.GraphKey, x.GraphVersion },
                    principalTable: "OperatorGraphs",
                    principalColumns: new[] { "Key", "Version" });
            });

        migrationBuilder.CreateIndex(
            name: "IX_OperatorRuns_GraphKey_GraphVersion",
            table: "OperatorRuns",
            columns: new[] { "GraphKey", "GraphVersion" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OperatorRuns");

        migrationBuilder.DropTable(
            name: "OperatorGraphs");
    }
}
