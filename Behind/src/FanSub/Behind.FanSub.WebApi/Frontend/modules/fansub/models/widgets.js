define(["ko", "models/http", "models/i18n", "modules/fansub/components/headerwidget",
    "modules/fansub/components/authenticatedimage"],
function (ko, http, i18n, headerWidget, authenticatedImage) {
    if (!ko.components.isRegistered("fansub-header-widget")) {
        ko.components.register("fansub-header-widget", headerWidget);
    }
    if (!ko.components.isRegistered("fansub-authenticated-image")) {
        ko.components.register("fansub-authenticated-image", authenticatedImage);
    }

    return {
        load: function () {
            return http.get("/fansub/widgets/header").then(function (response) {
                if (!response.ok) {
                    var message = response.status === 401 ? "widgets.fansubSignInRequired"
                        : response.status === 403 ? "widgets.fansubAccessDenied" : "common.error.generic";
                    throw new Error(i18n.t(message));
                }

                return {
                    component: {
                        name: "fansub-header-widget",
                        params: { items: response.data.items || [] }
                    }
                };
            });
        }
    };
});
