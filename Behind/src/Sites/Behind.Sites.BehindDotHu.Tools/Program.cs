using Behind.Core.Tools;
using Behind.Sites.BehindDotHu.Tools;
using Microsoft.Extensions.Hosting;

await Host
    .CreateApplicationBuilder()
    .AddTools(BehindDotHuToolsModules.Catalog)
    .Build()
    .RunAsync();
