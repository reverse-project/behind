using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261221065946_AddFanSubWikiPages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubWikiPages",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Body = table.Column<string>(type: "character varying(100000)", maxLength: 100000, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CoreArticleUrl = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                ReferencedIntellectualPropertyId = table.Column<Guid>(type: "uuid", nullable: true),
                ReferencedWorkId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubWikiPages", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWikiPages_ReferencedIntellectualPropertyId",
            table: "FanSubWikiPages",
            column: "ReferencedIntellectualPropertyId");

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWikiPages_ReferencedWorkId",
            table: "FanSubWikiPages",
            column: "ReferencedWorkId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubWikiPages");
    }
}
