using Behind.Core.Tools;
using Behind.Web.Tools;
using Microsoft.Extensions.Hosting;

await Host
    .CreateApplicationBuilder()
    .AddTools(WebToolsModules.Catalog)
    .Build()
    .RunAsync();
