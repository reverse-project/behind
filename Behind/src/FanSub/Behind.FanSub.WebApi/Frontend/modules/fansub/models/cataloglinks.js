define(["models/http"], function (http) {
    var managePath = "/fansub/manage/catalog-links";
    function validUrl(value) {
        if (typeof value !== "string" || !/^https?:\/\/[^\s\\\u0000-\u001f\u007f]+$/i.test(value)) {
            return false;
        }
        try {
            var url = new URL(value);
            return (url.protocol === "http:" || url.protocol === "https:") && !!url.hostname
                && !url.username && !url.password;
        } catch (_) {
            return false;
        }
    }
    return {
        validUrl: validUrl,
        href: function (value) { return validUrl(value) ? value : null; },
        manage: function (scope, id, page, deleted, search, kind) {
            var url = managePath + "?ownerScope=" + encodeURIComponent(scope) + "&ownerId="
                + encodeURIComponent(id) + "&page=" + encodeURIComponent(page) + "&deleted=" + deleted;
            if (search) { url += "&search=" + encodeURIComponent(search); }
            if (kind !== "" && kind != null) { url += "&kind=" + encodeURIComponent(kind); }
            return http.get(url);
        },
        list: function (scope, id, page) {
            return http.get("/fansub/catalog/" + encodeURIComponent(scope) + "/" + encodeURIComponent(id)
                + "/links?page=" + encodeURIComponent(page));
        },
        create: function (draft) { return http.post(managePath, draft); },
        update: function (id, draft) { return http.post(managePath + "/" + encodeURIComponent(id), draft); },
        lifecycle: function (id, action, version, lifecycleToken) {
            return http.post(managePath + "/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        }
    };
});
