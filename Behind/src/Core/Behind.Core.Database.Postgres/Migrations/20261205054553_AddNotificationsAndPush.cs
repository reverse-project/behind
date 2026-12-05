using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Core.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261205054553_AddNotificationsAndPush : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NotificationReceipts",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                NotificationId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                IsRead = table.Column<bool>(type: "boolean", nullable: false),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationReceipts", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "Notifications",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                ModuleKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                EventKey = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                TitleKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Link = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                RecipientId = table.Column<Guid>(type: "uuid", nullable: true),
                RequiredGrant = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Notifications", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "WebPushDeliveries",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                NotificationId = table.Column<Guid>(type: "uuid", nullable: false),
                SubscriptionId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WebPushDeliveries", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "WebPushSubscriptions",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                Endpoint = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                P256dh = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Auth = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Enabled = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WebPushSubscriptions", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_NotificationReceipts_NotificationId_UserId_Version",
            table: "NotificationReceipts",
            columns: new[] { "NotificationId", "UserId", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NotificationReceipts_UserId",
            table: "NotificationReceipts",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_RecipientId",
            table: "Notifications",
            column: "RecipientId");

        migrationBuilder.CreateIndex(
            name: "IX_WebPushDeliveries_NotificationId",
            table: "WebPushDeliveries",
            column: "NotificationId");

        migrationBuilder.CreateIndex(
            name: "IX_WebPushDeliveries_SubscriptionId",
            table: "WebPushDeliveries",
            column: "SubscriptionId");

        migrationBuilder.CreateIndex(
            name: "IX_WebPushSubscriptions_SessionId",
            table: "WebPushSubscriptions",
            column: "SessionId");

        migrationBuilder.CreateIndex(
            name: "IX_WebPushSubscriptions_UserId",
            table: "WebPushSubscriptions",
            column: "UserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NotificationReceipts");

        migrationBuilder.DropTable(
            name: "Notifications");

        migrationBuilder.DropTable(
            name: "WebPushDeliveries");

        migrationBuilder.DropTable(
            name: "WebPushSubscriptions");
    }
}
