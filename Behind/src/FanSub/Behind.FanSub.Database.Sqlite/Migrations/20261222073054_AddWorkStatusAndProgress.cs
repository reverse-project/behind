using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261222073054_AddWorkStatusAndProgress : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Status",
            table: "FanSubWorks",
            type: "TEXT",
            maxLength: 32,
            nullable: false,
            defaultValue: "Active");

        migrationBuilder.AddColumn<string>(
            name: "TranslationProgress",
            table: "FanSubWorks",
            type: "TEXT",
            nullable: false,
            defaultValueSql: "'[]'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Status",
            table: "FanSubWorks");

        migrationBuilder.DropColumn(
            name: "TranslationProgress",
            table: "FanSubWorks");
    }
}
