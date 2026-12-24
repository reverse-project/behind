define(["ko", "controllers/controller", "text!modules/fansub/views/registrationreview.html",
    "modules/fansub/components/registrationreview"],
function (ko, createController, view, review) {
    if (!ko.components.isRegistered("fansub-registration-review")) {
        ko.components.register("fansub-registration-review", review);
    }
    return createController(view, function () {});
});
