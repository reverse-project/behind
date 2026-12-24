using Behind.Sites.BehindDotHu.Database.Migrator;
using Microsoft.Extensions.Hosting;

await Host.CreateApplicationBuilder()
    .AddBehindDotHuMigrator()
    .Build()
    .RunAsync();
