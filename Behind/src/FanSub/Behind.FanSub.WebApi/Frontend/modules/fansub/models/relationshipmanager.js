define(["models/http"], function (http) {
    function path(source) {
        return "/fansub/manage/works/" + encodeURIComponent(source) + "/relationships";
    }
    return {
        list: function (workId, page, search, kind) { return http.get(path(workId) + "?page=" + encodeURIComponent(page)
            + "&search=" + encodeURIComponent(search || "")
            + (kind === "" || kind == null ? "" : "&kind=" + encodeURIComponent(kind))); },
        works: function (page, search) {
            return http.get("/fansub/manage/works?page=" + encodeURIComponent(page)
                + "&search=" + encodeURIComponent(search));
        },
        create: function (source, target, draft) {
            return http.post(path(source) + "/" + encodeURIComponent(target), draft);
        },
        update: function (source, target, id, draft) {
            return http.post(path(source) + "/" + encodeURIComponent(target) + "/" + encodeURIComponent(id), draft);
        }
    };
});
