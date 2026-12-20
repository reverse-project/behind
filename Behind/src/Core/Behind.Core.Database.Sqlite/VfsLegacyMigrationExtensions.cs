using System.Reflection;
using Behind.Common;
using Behind.Common.Storage;
using Behind.Core.Database.Sqlite.Migrations;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Behind.Core.Database.Sqlite;

public static class VfsLegacyMigrationExtensions
{
    private const string SiteImagesQuery =
        """
         SELECT f."Key", f."Type", f."ParentId", i."Content" FROM "VfsFiles" f
         JOIN "SiteImages" i ON i."Id" = f."Key"
         """;

    private const string GalleryImagesQuery =
        """
         SELECT f."Key", f."Type", f."ParentId", i."Content" FROM "VfsFiles" f
         JOIN "GalleryImages" i ON i."Key" = f."Key" AND i."Version" = f."Version"
         """;

    private static readonly string FilesAdded = IdOf<AddVfsFiles>();

    private static readonly string LegacyDropped = IdOf<DropLegacyImages>();

    private sealed record LegacyImage(Guid Key, string Type, Guid? ParentId, byte[] Content);

    extension(CoreContextSqlite context)
    {
        public async Task MigrateWithVfsAsync(IContentStore store, CancellationToken cancellationToken = default)
        {
            var latest = context.Database.GetMigrations().LastOrDefault();
            if (latest is not null)
            {
                await context.MigrateToWithVfsAsync(store, latest, cancellationToken);
            }
        }

        public async Task MigrateToWithVfsAsync(
            IContentStore store,
            string targetMigration,
            CancellationToken cancellationToken = default)
        {
            var migrations = context.Database.GetMigrations().ToList();
            var targetIndex = migrations.FindIndex(migration =>
                string.Equals(migration, targetMigration, StringComparison.Ordinal));
            if (targetIndex < 0)
            {
                throw new InvalidOperationException($"Target migration {targetMigration} was not found.");
            }

            var legacyIndex = migrations.FindIndex(migration =>
                string.Equals(migration, LegacyDropped, StringComparison.Ordinal));
            var pending = await context.Database.GetPendingMigrationsAsync(cancellationToken);
            if (legacyIndex <= targetIndex && pending.Contains(LegacyDropped))
            {
                await context.GetService<IMigrator>().MigrateAsync(FilesAdded, cancellationToken);
                await context.MoveLegacyImagesAsync(store, cancellationToken);
            }

            await context.GetService<IMigrator>().MigrateAsync(targetMigration, cancellationToken);
        }

        private async Task MoveLegacyImagesAsync(IContentStore store, CancellationToken cancellationToken)
        {
            foreach (var query in new[] { SiteImagesQuery, GalleryImagesQuery })
            {
                await foreach (var image in context.Database
                                   .SqlQueryRaw<LegacyImage>(query)
                                   .AsAsyncEnumerable()
                                   .WithCancellation(cancellationToken))
                {
                    await store.Write(
                        new VfsFile(image.Type, string.Empty, string.Empty, image.Content.LongLength)
                            .StorageKeyOf(image.Key, image.ParentId.ToOption()),
                        image.Content,
                        cancellationToken);
                }
            }
        }
    }

    private static string IdOf<TMigration>() where TMigration : Migration =>
        typeof(TMigration).GetCustomAttribute<MigrationAttribute>()!.Id;
}
