using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261206055247_OperatorSecretRevision : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "Version",
            table: "OperatorSecrets",
            type: "bigint",
            nullable: false,
            defaultValue: 1L);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Version",
            table: "OperatorSecrets");
    }
}
