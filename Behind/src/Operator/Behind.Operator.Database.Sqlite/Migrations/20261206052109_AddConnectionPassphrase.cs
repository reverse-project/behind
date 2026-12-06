using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Operator.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261206052109_AddConnectionPassphrase : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PassphraseSecretId",
            table: "OperatorConnections",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_OperatorConnections_PassphraseSecretId",
            table: "OperatorConnections",
            column: "PassphraseSecretId");

        migrationBuilder.AddForeignKey(
            name: "FK_OperatorConnections_OperatorSecrets_PassphraseSecretId",
            table: "OperatorConnections",
            column: "PassphraseSecretId",
            principalTable: "OperatorSecrets",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_OperatorConnections_OperatorSecrets_PassphraseSecretId",
            table: "OperatorConnections");

        migrationBuilder.DropIndex(
            name: "IX_OperatorConnections_PassphraseSecretId",
            table: "OperatorConnections");

        migrationBuilder.DropColumn(
            name: "PassphraseSecretId",
            table: "OperatorConnections");
    }
}
