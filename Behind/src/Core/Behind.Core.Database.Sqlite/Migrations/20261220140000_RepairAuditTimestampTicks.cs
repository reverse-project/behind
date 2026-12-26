using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Behind.Core.Database.Sqlite.Migrations;

[DbContext(typeof(CoreContextSqlite))]
[Migration("20261220140000_RepairAuditTimestampTicks")]
public sealed class RepairAuditTimestampTicks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TEMP TABLE "AuditTimestampFormatCheck" (
                "Valid" INTEGER NOT NULL CONSTRAINT "UnsupportedAuditTimestampFormat" CHECK ("Valid" = 1)
            );
            INSERT INTO "AuditTimestampFormatCheck" ("Valid")
            SELECT 0 FROM "AuditLogEntries"
            WHERE typeof("Timestamp") = 'text'
              AND ((strftime('%Y-%m-%d %H:%M:%f+00:00', "Timestamp") IS NOT "Timestamp"
                    AND strftime('%Y-%m-%d %H:%M:%S+00:00', "Timestamp") IS NOT "Timestamp")
                   OR substr("Timestamp", 1, 4) = '0000');

            UPDATE "AuditLogEntries"
            SET "Timestamp" = CAST(strftime('%s', "Timestamp") AS INTEGER) * 10000000
                              + 621355968000000000
                              + CAST(substr("Timestamp", 21, 3) AS INTEGER) * 10000
            WHERE typeof("Timestamp") = 'text';

            DROP TABLE "AuditTimestampFormatCheck";
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
