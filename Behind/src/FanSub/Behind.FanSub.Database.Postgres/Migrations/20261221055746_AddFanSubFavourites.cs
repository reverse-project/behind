using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261221055746_AddFanSubFavourites : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubFavourites",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                TargetId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubFavourites", x => new { x.UserId, x.TargetKind, x.TargetId });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubFavourites_TargetKind_TargetId_UserId",
            table: "FanSubFavourites",
            columns: new[] { "TargetKind", "TargetId", "UserId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubFavourites");
    }
}
