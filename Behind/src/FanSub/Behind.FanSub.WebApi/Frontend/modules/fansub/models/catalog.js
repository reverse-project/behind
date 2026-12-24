define(["models/http", "models/i18n"], function (http, i18n) {
    return {
        filterChoices: function () {
            return http.get("/fansub/catalog/filter-choices");
        },
        list: function (page, search, filters) {
            var url = "/fansub/catalog/intellectual-properties?page=" + encodeURIComponent(page)
                + "&search=" + encodeURIComponent(search || "");
            filters = filters || {};
            ["team", "genre", "kind", "status", "teamId"].forEach(function (name) {
                if (filters[name]) {
                    url += "&" + name + "=" + encodeURIComponent(filters[name]);
                }
            });
            return http.get(url);
        },
        releases: function (id, page, teamId) {
            var url = "/fansub/catalog/intellectual-properties/" + encodeURIComponent(id)
                + "/releases?page=" + encodeURIComponent(page);
            return http.get(teamId ? url + "&teamId=" + encodeURIComponent(teamId) : url);
        },
        workNewsGroups: function (id, workId) {
            return http.get("/fansub/catalog/intellectual-properties/" + encodeURIComponent(id)
                + "/works/" + encodeURIComponent(workId) + "/news-groups").then(function (response) {
                if (!response.ok || response.stale || !Array.isArray(response.data)) {
                    throw new Error(i18n.t("fansub.workNews.error"));
                }
                return response.data;
            });
        },
        workContributors: function (id, workId) {
            return http.get("/fansub/catalog/intellectual-properties/" + encodeURIComponent(id)
                + "/works/" + encodeURIComponent(workId) + "/contributors").then(function (response) {
                if (!response.ok || response.stale || !response.data
                    || !Array.isArray(response.data.teams) || !Array.isArray(response.data.credits)) {
                    throw new Error(i18n.t("fansub.catalog.contributorsError"));
                }
                return response.data;
            });
        },
        get: function (id, teamId) {
            var url = "/fansub/catalog/intellectual-properties/" + encodeURIComponent(id);
            return http.get(teamId ? url + "?teamId=" + encodeURIComponent(teamId) : url).then(function (response) {
                if (!response.ok) {
                    var key = response.status === 403 ? "fansub.catalog.denied"
                        : response.status === 404 ? "fansub.catalog.notFound" : "common.error.generic";

                    throw new Error(i18n.t(key));
                }

                return response.data;
            });
        },
        likers: function (id, page) {
            return http.get("/fansub/catalog/intellectual-properties/" + encodeURIComponent(id)
                + "/likers?page=" + encodeURIComponent(page)).then(function (response) {
                if (!response.ok) {
                    throw new Error(i18n.t("fansub.favourites.likersError"));
                }
                return response.data.users;
            });
        }
    };
});
