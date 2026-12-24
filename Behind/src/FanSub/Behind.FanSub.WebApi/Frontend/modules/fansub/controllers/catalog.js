define(["ko", "controllers/controller", "text!modules/fansub/views/catalog.html", "modules/fansub/viewmodels/catalog", "modules/fansub/components/favouritebutton", "modules/fansub/components/cataloglinks", "modules/fansub/components/catalogreleases", "modules/fansub/components/authenticatedimage", "modules/fansub/components/subscriptionbutton"], function (ko, createController, view, ViewModel, favourite, links, releases, authenticatedImage) {
    if (!ko.components.isRegistered("fansub-authenticated-image")) {
        ko.components.register("fansub-authenticated-image", authenticatedImage);
    }
    if (!ko.components.isRegistered("fansub-catalog-links")) {
        ko.components.register("fansub-catalog-links", links);
    }
    if (!ko.components.isRegistered("fansub-catalog-releases")) {
        ko.components.register("fansub-catalog-releases", releases);
    }
    return createController(view, ViewModel);
});
