define(["ko", "controllers/controller", "text!modules/fansub/views/teamcatalog.html",
    "modules/fansub/components/teamcatalog", "modules/fansub/components/authenticatedimage"],
function (ko, createController, view, teamCatalog, authenticatedImage) {
    if (!ko.components.isRegistered("fansub-authenticated-image")) {
        ko.components.register("fansub-authenticated-image", authenticatedImage);
    }
    if (!ko.components.isRegistered("fansub-team-catalog")) {
        ko.components.register("fansub-team-catalog", teamCatalog);
    }
    return createController(view, function () {});
});
