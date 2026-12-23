define(["models/http"], function (http) {
    var path = "/fansub/manage/genres";
    return {
        list: function (page, search, deleted) {
            return http.get(path + "?page=" + encodeURIComponent(page) + "&search=" + encodeURIComponent(search)
                + (deleted ? "&deleted=true" : ""))
                .then(function (response) {
                    if (!response.ok || response.stale) {
                        return response;
                    }
                    if (!response.data || !response.data.genres || !Array.isArray(response.data.genres.items)) {
                        throw new Error("Invalid genre list response.");
                    }
                    return Object.assign({}, response, { data: { items: response.data.genres } });
                });
        },
        lifecycle: function (id, action, version, lifecycleToken) {
            return http.post(path + "/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        create: function (draft) { return http.post(path, draft); },
        update: function (id, draft) { return http.post(path + "/" + encodeURIComponent(id), draft); }
    };
});
