define(["models/http"], function (http) {
    var path = "/fansub/manage/catalog-aliases";
    return {
        list: function (ownerScope, ownerId, page, search) {
            return http.get(path + "?ownerScope=" + encodeURIComponent(ownerScope)
                + "&ownerId=" + encodeURIComponent(ownerId) + "&page=" + encodeURIComponent(page)
                + "&search=" + encodeURIComponent(search || ""));
        },
        create: function (draft) { return http.post(path, draft); },
        update: function (id, draft) { return http.post(path + "/" + encodeURIComponent(id), draft); }
    };
});
