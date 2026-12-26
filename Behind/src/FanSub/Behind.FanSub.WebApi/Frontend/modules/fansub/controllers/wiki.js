define(["ko", "controllers/controller", "text!modules/fansub/views/wiki.html",
    "modules/fansub/components/wiki"],
function (ko, createController, view, wiki) {
    if (!ko.components.isRegistered("fansub-wiki")) {
        ko.components.register("fansub-wiki", wiki);
    }
    return createController(view, function (context) { this.id = context.params.id; });
});
