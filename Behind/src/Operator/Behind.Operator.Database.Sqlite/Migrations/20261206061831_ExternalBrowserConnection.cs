using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261206061831_ExternalBrowserConnection : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "SecretId",
            table: "OperatorConnections",
            type: "TEXT",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "TEXT");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "SecretId",
            table: "OperatorConnections",
            type: "TEXT",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "TEXT",
            oldNullable: true);
    }
}
