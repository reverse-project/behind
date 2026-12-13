using Behind.Core.Tools;
using Microsoft.Extensions.Hosting;
using Behind.Common.Modules;

await Host
    .CreateApplicationBuilder()
    .AddTools(ModuleCatalog.Empty)
    .Build()
    .RunAsync();