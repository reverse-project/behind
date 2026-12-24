define(["ko", "controllers/controller", "text!modules/fansub/views/teamprofile.html",
    "modules/fansub/components/teamprofile", "modules/fansub/components/authenticatedimage"],
function (ko, createController, view, teamProfile, authenticatedImage) {
    if (!ko.components.isRegistered("fansub-authenticated-image")) {
        ko.components.register("fansub-authenticated-image", authenticatedImage);
    }
    if (!ko.components.isRegistered("fansub-team-profile")) {
        ko.components.register("fansub-team-profile", teamProfile);
    }
    return createController(view, function (context) {
        this.teamId = context.params.teamId || "";
    });
});
