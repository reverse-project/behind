define(["models/http", "models/i18n"], function (http, i18n) {
    return {
        get: function (releaseId) {
            return http.get("/fansub/reader/releases/" + encodeURIComponent(releaseId)).then(function (response) {
                if (!response.ok && response.status !== 404) {
                    var key = response.status === 403 ? "fansub.reader.denied"
                        : response.status === 404 ? "fansub.reader.notFound" : "common.error.generic";

                    throw new Error(i18n.t(key));
                }
                return http.get("/fansub/reader/releases/" + encodeURIComponent(releaseId) + "/deliveries")
                    .then(function (deliveryResponse) {
                        if (!deliveryResponse.ok || !deliveryResponse.data.release) {
                            throw new Error(i18n.t(deliveryResponse.status === 403 ? "fansub.reader.denied"
                                : deliveryResponse.status === 404 ? "fansub.reader.notFound" : "common.error.generic"));
                        }
                        var delivery = deliveryResponse.data;
                        if (response.ok && response.data.version !== delivery.release.version) {
                            throw new Error(i18n.t("common.error.generic"));
                        }
                        if (!response.ok && !delivery.items.length) {
                            throw new Error(i18n.t("fansub.reader.notFound"));
                        }
                        var release = response.ok ? response.data : delivery.release;
                        if (!response.ok) { release.pages = []; }
                        release.deliveries = delivery.items;
                        return release;
                    });
            });
        }
    };
});
