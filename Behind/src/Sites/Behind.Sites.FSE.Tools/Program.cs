using Behind.Core.Tools;
using Behind.Sites.FSE.Tools;
using Microsoft.Extensions.Hosting;

await Host
    .CreateApplicationBuilder()
    .AddTools(FseToolsModules.Catalog)
    .Build()
    .RunAsync();
