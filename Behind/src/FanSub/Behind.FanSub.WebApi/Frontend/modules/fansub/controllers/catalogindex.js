define(["ko", "controllers/controller", "text!modules/fansub/views/catalogindex.html",
    "modules/fansub/components/catalogindex", "modules/fansub/components/authenticatedimage"],
function (ko, createController, view, catalogIndex, authenticatedImage) {
    if (!ko.components.isRegistered("fansub-authenticated-image")) {
        ko.components.register("fansub-authenticated-image", authenticatedImage);
    }
    if (!ko.components.isRegistered("fansub-catalog-index")) {
        ko.components.register("fansub-catalog-index", catalogIndex);
    }
    return createController(view, function (context) {
        this.teamId = context.params.teamId || "";
    });
});
