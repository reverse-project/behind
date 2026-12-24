define(["ko", "models/http", "models/i18n", "modules/fansub/components/releasewidget"],
function (ko, http, i18n, releaseWidget) {
    if (!ko.components.isRegistered("fansub-release-widget")) {
        ko.components.register("fansub-release-widget", releaseWidget);
    }

    return {
        load: function (type, limit) {
            return http.get("/fansub/widgets/releases?limit=" + encodeURIComponent(limit)).then(function (response) {
                if (!response.ok) {
                    var message = response.status === 401 ? "widgets.fansubSignInRequired"
                        : response.status === 403 ? "widgets.fansubAccessDenied" : "common.error.generic";
                    throw new Error(i18n.t(message));
                }

                return {
                    component: {
                        name: "fansub-release-widget",
                        params: { items: response.data.items || [] }
                    }
                };
            });
        }
    };
});
