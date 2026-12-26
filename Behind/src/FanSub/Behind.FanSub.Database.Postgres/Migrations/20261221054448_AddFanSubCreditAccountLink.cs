using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261221054448_AddFanSubCreditAccountLink : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "AccountId",
            table: "FanSubReleaseCredits",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseCredits_AccountId",
            table: "FanSubReleaseCredits",
            column: "AccountId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_FanSubReleaseCredits_AccountId",
            table: "FanSubReleaseCredits");

        migrationBuilder.DropColumn(
            name: "AccountId",
            table: "FanSubReleaseCredits");
    }
}
