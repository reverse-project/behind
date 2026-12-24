define(["models/http"], function (http) {
    var publicPath = "/fansub/wiki/pages";
    var managePath = "/fansub/manage/wiki/pages";
    var token = /\[\[([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\|((?:\\[\\\]]|[^\]\\])*)\]\]/gi;

    function list(path, page, search, deleted) {
        return http.get(path + "?page=" + encodeURIComponent(page) + "&pageSize=20&search="
            + encodeURIComponent(search || "") + (deleted ? "&deleted=true" : ""));
    }
    function parts(body) {
        var result = [];
        var match;
        var start = 0;
        token.lastIndex = 0;
        while ((match = token.exec(body)) !== null) {
            if (match.index > start) {
                result.push({ text: body.slice(start, match.index) });
            }
            result.push({
                text: match[2].replace(/\\([\\\]])/g, "$1"),
                token: match[0],
                id: match[1]
            });
            start = token.lastIndex;
        }
        if (start < body.length) {
            result.push({ text: body.slice(start) });
        }
        return result;
    }
    return {
        properties: function (page, search) {
            return list("/fansub/manage/wiki/catalog/properties", page, search, false);
        },
        property: function (id) {
            return http.get("/fansub/manage/wiki/catalog/properties/" + encodeURIComponent(id));
        },
        works: function (page, search, propertyId) {
            var path = "/fansub/manage/wiki/catalog/works";
            return http.get(path + "?page=" + encodeURIComponent(page) + "&pageSize=20&search="
                + encodeURIComponent(search || "") + (propertyId ? "&intellectualPropertyId=" + encodeURIComponent(propertyId) : ""));
        },
        work: function (id) {
            return http.get("/fansub/manage/wiki/catalog/works/" + encodeURIComponent(id));
        },
        list: function (page, search) { return list(publicPath, page, search, false); },
        get: function (id) { return http.get(publicPath + "/" + encodeURIComponent(id)); },
        manage: function (page, search, deleted) { return list(managePath, page, search, deleted); },
        getDraft: function (id) { return http.get(managePath + "/" + encodeURIComponent(id)); },
        create: function (draft) { return http.post(managePath, draft); },
        update: function (id, draft) { return http.post(managePath + "/" + encodeURIComponent(id), draft); },
        publish: function (id, version) {
            return http.post(managePath + "/" + encodeURIComponent(id) + "/publish", { expectedVersion: version });
        },
        remove: function (id, action, version, lifecycleToken) {
            return http.post(managePath + "/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        link: function (page) {
            return "[[" + page.id + "|" + page.title.replace(/[\\\]]/g, "\\$&") + "]]";
        },
        parts: parts,
        segments: function (body) {
            return parts(body).map(function (part) {
                return { text: part.text, href: part.id ? "#/fansub/wiki/" + encodeURIComponent(part.id) : null };
            });
        }
    };
});
