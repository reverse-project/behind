using Behind.Core.Tools;
using Behind.Sites.RPDotHu.Tools;
using Microsoft.Extensions.Hosting;

await Host
    .CreateApplicationBuilder()
    .AddTools(RpDotHuToolsModules.Catalog)
    .Build()
    .RunAsync();
