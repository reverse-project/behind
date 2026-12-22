define(["models/http", "models/i18n"], function (http, i18n) {
    return {
        load: function () {
            return http.get("/fansub/widgets/header").then(function (response) {
                if (!response.ok) {
                    throw new Error(i18n.t("common.error.generic"));
                }

                return response.data;
            });
        }
    };
});
