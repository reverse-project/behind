using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261206054750_OperatorSecretFixtures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Kind",
            table: "OperatorSecrets",
            type: "text",
            nullable: false,
            defaultValue: "secret");

        migrationBuilder.AddColumn<string>(
            name: "OwnersJson",
            table: "OperatorSecrets",
            type: "text",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "PublicKey",
            table: "OperatorSecrets",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Kind",
            table: "OperatorSecrets");

        migrationBuilder.DropColumn(
            name: "OwnersJson",
            table: "OperatorSecrets");

        migrationBuilder.DropColumn(
            name: "PublicKey",
            table: "OperatorSecrets");
    }
}
