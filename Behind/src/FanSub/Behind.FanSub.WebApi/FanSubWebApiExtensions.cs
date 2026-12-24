using Behind.Common.Configuration;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.FanSub.WebApi;

public static class FanSubWebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddFanSub()
        {
            builder.AddReloadableJsonFile("fansub.json", true);
            builder.Services.AddOptions<FanSubConfiguration>()
                .Bind(builder.Configuration.GetSection(FanSubConfiguration.SectionName))
                .Validate(
                    configuration => configuration.MaxPageImageBytes is > 0
                                     and <= FanSubConfiguration.MaxRequestBytes,
                    "FanSub:MaxPageImageBytes must be positive and no larger than the request limit.")
                .Validate(
                    configuration => configuration.MaxReleaseArchiveBytes is > 0
                                     and <= FanSubConfiguration.MaxReleaseArchiveBytesLimit,
                    "FanSub:MaxReleaseArchiveBytes is outside the supported range.")
                .Validate(
                    configuration => configuration.MaxReleaseImportBytes is > 0
                                     and <= FanSubConfiguration.MaxRequestBytes,
                    "FanSub:MaxReleaseImportBytes must be positive and no larger than the request limit.")
                .Validate(
                    configuration => configuration.MaxReleaseImportExpandedBytes is > 0
                                     and <= FanSubConfiguration.MaxReleaseImportExpandedBytesLimit,
                    "FanSub:MaxReleaseImportExpandedBytes is outside the supported range.")
                .Validate(
                    configuration => configuration.MaxReleaseImportPages is > 0
                                     and <= FanSubConfiguration.MaxReleaseImportPagesLimit,
                    "FanSub:MaxReleaseImportPages is outside the supported range.")
                .Validate(
                    configuration => configuration.MaxDecodedPagePixels is > 0
                                     and <= FanSubConfiguration.MaxDecodedPagePixelsLimit,
                    "FanSub:MaxDecodedPagePixels is outside the supported range.")
                .ValidateOnStart();
            builder.Services
                .AddModule(FanSubModule.Descriptor)
                .AddFanSubDatabase();
            builder.Services.AddScoped<IModuleNotificationAccess, FanSubNotificationAccess>();

            return builder;
        }
    }

    extension(WebApplication application)
    {
        public WebApplication UseFanSub()
        {
            var module = application.MapGroup("")
                .WithMetadata(new ModuleEndpoint(FanSubModule.Descriptor.Key));
            module.MapFanSubGenreEndpoints();
            module.MapFanSubCatalogEndpoints();
            module.MapFanSubWorkContributorEndpoints();
            module.MapFanSubReleaseEndpoints();
            module.MapFanSubReleasePageEndpoints();
            module.MapFanSubReleaseDeliveryEndpoints();
            module.MapFanSubTeamEndpoints();
            module.MapFanSubWorkflowEndpoints();
            module.MapFanSubWikiEndpoints();
            module.MapFanSubCatalogLinkEndpoints();

            return application;
        }
    }
}
