using Behind.Common.Modules;
using Behind.Common.WebApi.ProfileSections;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Queries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Behind.FanSub.WebApi.Profile;

public sealed class FanSubProfileSectionProvider(
    IFanSubProfileQueries profiles,
    IHttpContextAccessor http,
    IAuthorizationService authorization) : IProfileSectionProvider
{
    public sealed class Contribution : IModuleServiceContribution
    {
        public Type ServiceType => typeof(FanSubProfileSectionProvider);
    }

    public async Task<IReadOnlyList<ProfileSection>> GetSections(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var current = http.HttpContext
            ?? throw new InvalidOperationException("A profile request requires an HTTP context.");
        if (!(await authorization.AuthorizeAsync(current.User, FanSubModuleNames.CatalogReadGrant)).Succeeded)
        {
            return [];
        }

        var profile = await profiles.Find(userId, cancellationToken);
        var sections = new List<ProfileSection>();
        if (profile.Teams.Count > 0)
        {
            sections.Add(new ProfileSection(
                "fansub.profile.teams",
                profile.Teams.Select(team => new ProfileSectionItem(
                    $"{team.Name} ({team.ShortCode})", null, [])).ToArray()));
        }

        if (profile.Properties.Count > 0)
        {
            sections.Add(new ProfileSection(
                "fansub.profile.credits",
                profile.Properties.Select(property => new ProfileSectionItem(
                    property.Name,
                    $"#/fansub/catalog/{property.Id}",
                    property.Works.Select(work => new ProfileSectionItem(work.Name, null, [])).ToArray()))
                    .ToArray()));
        }
        return sections;
    }
}
