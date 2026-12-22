using Behind.Common.Modules;
using Behind.Common.WebApi.ProfileSections;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Behind.FanSub.WebApi.Profile;

public sealed class FanSubFavouriteProfileSectionProvider(
    IFanSubFavourites favourites,
    IHttpContextAccessor http,
    IAuthorizationService authorization) : IProfileSectionProvider
{
    public sealed class Contribution : IModuleServiceContribution
    {
        public Type ServiceType => typeof(FanSubFavouriteProfileSectionProvider);
    }

    public async Task<IReadOnlyList<ProfileSection>> GetSections(Guid userId, CancellationToken cancellationToken)
    {
        var current = http.HttpContext
            ?? throw new InvalidOperationException("A profile request requires an HTTP context.");
        if (!(await authorization.AuthorizeAsync(current.User, FanSubModuleNames.CatalogReadGrant)).Succeeded)
        {
            return [];
        }
        var items = await favourites.ListForUser(userId, cancellationToken);
        var sections = new List<ProfileSection>();
        foreach (var (kind, title) in new[]
                 {
                     (FanSubFavouriteKinds.IntellectualProperty, "fansub.favourites.properties"),
                     (FanSubFavouriteKinds.Work, "fansub.favourites.works"),
                     (FanSubFavouriteKinds.WorkUnit, "fansub.favourites.units")
                 })
        {
            var matches = items.Where(item => item.Kind == kind)
                .Select(item => new ProfileSectionItem(
                    kind switch
                    {
                        FanSubFavouriteKinds.IntellectualProperty => item.Name,
                        FanSubFavouriteKinds.Work => $"{item.IntellectualPropertyName} - {item.Name}",
                        _ => $"{item.IntellectualPropertyName} - {item.WorkName} - {item.Name}"
                    },
                    kind == FanSubFavouriteKinds.IntellectualProperty
                        ? $"#/fansub/catalog/{item.IntellectualPropertyId}"
                        : item.ReleaseId.Match(
                            () => throw new InvalidOperationException("A work favourite requires a published release."),
                            id => $"#/fansub/reader/{id}"),
                    []))
                .ToArray();
            if (matches.Length > 0)
            {
                sections.Add(new ProfileSection(title, matches));
            }
        }
        return sections;
    }
}
