define(["ko", "controllers/controller", "text!modules/fansub/views/admin.html",
    "modules/fansub/viewmodels/admin",
    "modules/fansub/components/propertymanager", "modules/fansub/components/genremanager",
    "modules/fansub/components/teammanager", "modules/fansub/components/releaseeditor",
    "modules/fansub/components/draftpreview", "modules/fansub/components/releasereview",
    "modules/fansub/components/wikieditor", "modules/fansub/components/cataloglinksmanager",
    "modules/fansub/components/workmanager", "modules/fansub/components/unitmanager",
    "modules/fansub/components/aliasmanager", "modules/fansub/components/relationshipmanager",
    "modules/fansub/components/authenticatedimage",
    "modules/fansub/components/genreassignmentmanager", "modules/fansub/components/worknewsgroups",
    "modules/fansub/components/registrationreview", "modules/fansub/components/deliverylist",
    "modules/fansub/components/accountreview"],
function (ko, createController, view, ViewModel, property, genre, team, release, preview, review, wiki, links,
    work, unit, alias, relationship, authenticatedImage, assignments, workNewsGroups, registrationReview, deliveryList,
    accountReview) {
    [
        ["fansub-property-manager", property], ["fansub-genre-manager", genre],
        ["fansub-team-manager", team], ["fansub-release-editor", release],
        ["fansub-draft-preview", preview], ["fansub-release-review", review],
        ["fansub-wiki-editor", wiki], ["fansub-catalog-links-manager", links],
        ["fansub-work-manager", work], ["fansub-unit-manager", unit],
        ["fansub-alias-manager", alias], ["fansub-relationship-manager", relationship],
        ["fansub-authenticated-image", authenticatedImage], ["fansub-genre-assignment-manager", assignments],
        ["fansub-work-news-groups", workNewsGroups],
        ["fansub-registration-review", registrationReview], ["fansub-delivery-list", deliveryList],
        ["fansub-account-review", accountReview]
    ].forEach(function (item) {
        if (!ko.components.isRegistered(item[0])) {
            ko.components.register(item[0], item[1]);
        }
    });
    var controller = createController(view, ViewModel);
    controller.subpage = function (page) {
        return createController(view, function (context) { return new ViewModel(context, page); });
    };
    return controller;
});
