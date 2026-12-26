define(["ko", "controllers/controller", "text!modules/fansub/views/teamregistration.html",
    "modules/fansub/components/teamregistration"],
function (ko, createController, view, registration) {
    if (!ko.components.isRegistered("fansub-team-registration")) {
        ko.components.register("fansub-team-registration", registration);
    }
    return createController(view, function () {});
});
