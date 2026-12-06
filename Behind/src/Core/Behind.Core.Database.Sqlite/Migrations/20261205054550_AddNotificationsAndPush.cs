using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Core.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261205054550_AddNotificationsAndPush : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NotificationReceipts",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                NotificationId = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                IsRead = table.Column<bool>(type: "INTEGER", nullable: false),
                IsArchived = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationReceipts", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "Notifications",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                ModuleKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                EventKey = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                TitleKey = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                Link = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                RecipientId = table.Column<Guid>(type: "TEXT", nullable: true),
                RequiredGrant = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Notifications", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "WebPushDeliveries",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                NotificationId = table.Column<Guid>(type: "TEXT", nullable: false),
                SubscriptionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                Attempts = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WebPushDeliveries", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateTable(
            name: "WebPushSubscriptions",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Endpoint = table.Column<string>(type: "TEXT", maxLength: 4096, nullable: false),
                P256dh = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                Auth = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                Enabled = table.Column<bool>(type: "INTEGER", nullable: false)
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
