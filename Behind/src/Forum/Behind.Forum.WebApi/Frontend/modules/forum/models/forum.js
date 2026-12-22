define(["models/http", "models/i18n", "models/invalidation"], function (http, i18n, invalidation) {
    var checked = function (response) {
        if (!response.ok) {
            var key = response.status === 401 ? "common.error.sessionExpired"
                : response.status === 403 ? "forum.denied"
                    : response.status === 409 ? "forum.conflict" : "common.error.generic";

            throw new Error(i18n.t(key));
        }

        return response.data;
    };

    return {
        get: function (path) {
            return http.get("/forum/" + path).then(checked);
        },
        save: function (path, body) {
            return http.post("/forum/" + path, body).then(checked).then(function (data) {
                return Promise.all([
                    invalidation.invalidate("widget:forum.posts"),
                    invalidation.invalidate("widget:forum.stats")
                ]).then(function () {
                    return data;
                });
            });
        },
        searchContentLinks: function (moduleKey, resourceKind, query) {
            var url = "/content-links/targets?moduleKey=" + encodeURIComponent(moduleKey)
                + "&resourceKind=" + encodeURIComponent(resourceKind)
                + "&query=" + encodeURIComponent(query);
            return http.get(url).then(checked);
        }
    };
});
