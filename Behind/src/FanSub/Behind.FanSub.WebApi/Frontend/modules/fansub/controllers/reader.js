define(["ko", "controllers/controller", "text!modules/fansub/views/reader.html", "modules/fansub/viewmodels/reader", "modules/fansub/components/favouritebutton", "modules/fansub/components/cataloglinks", "modules/fansub/components/releasearchive", "modules/fansub/components/authenticatedimage", "modules/fansub/components/deliverylist", "modules/fansub/components/subscriptionbutton"], function (ko, createController, view, ViewModel, favourite, links, archive, authenticatedImage, deliveryList) {
    if (!ko.components.isRegistered("fansub-authenticated-image")) {
        ko.components.register("fansub-authenticated-image", authenticatedImage);
    }
    if (!ko.components.isRegistered("fansub-catalog-links")) {
        ko.components.register("fansub-catalog-links", links);
    }
    if (!ko.components.isRegistered("fansub-release-archive")) {
        ko.components.register("fansub-release-archive", archive);
    }
    if (!ko.components.isRegistered("fansub-delivery-list")) {
        ko.components.register("fansub-delivery-list", deliveryList);
    }
    return createController(view, ViewModel);
});
