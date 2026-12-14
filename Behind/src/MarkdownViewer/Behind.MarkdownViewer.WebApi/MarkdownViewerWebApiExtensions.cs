using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Modules;
using Behind.Common.WebApi.Middleware;
using Behind.MarkdownViewer.Common;
using Behind.MarkdownViewer.WebApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.MarkdownViewer.WebApi;

public static class MarkdownViewerWebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddMarkdownViewer()
        {
            builder.AddReloadableJsonFile(MarkdownViewerModuleNames.ConfigurationFile, true);
            builder.Services
                .AddReloadableOptions<MarkdownViewerConfiguration>(
                    builder.Configuration,
                    configuration => configuration
                        .GetSection(MarkdownViewerConfiguration.SectionName)
                        .GetOptionAware<MarkdownViewerConfiguration>()
                        .GetOrElse(new MarkdownViewerConfiguration()))
                .AddSingleton<MarkdownWorkspaceProvider>()
                .AddModule(MarkdownViewerModule.Descriptor);

            return builder;
        }
    }

    extension(WebApplication application)
    {
        public WebApplication UseMarkdownViewer()
        {
            application.MapGroup("").WithMetadata(new ModuleEndpoint(MarkdownViewerModule.Descriptor.Key))
                .MapMarkdownViewerEndpoints();

            return application;
        }
    }
}
