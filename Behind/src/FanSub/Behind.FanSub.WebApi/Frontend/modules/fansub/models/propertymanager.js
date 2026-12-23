define(["models/http", "modules/fansub/models/editorio"], function (http, io) {
    var path = "/fansub/manage/intellectual-properties";
    return {
        list: function (page, search, letter, deleted) {
            return http.get(path + "?page=" + encodeURIComponent(page) + "&search="
                + encodeURIComponent(search) + (letter ? "&letter=" + encodeURIComponent(letter) : "")
                + (deleted ? "&deleted=true" : ""));
        },
        create: function (draft) { return http.post(path, draft); },
        update: function (id, draft) { return http.post(path + "/" + encodeURIComponent(id), draft); },
        lifecycle: function (id, action, version, lifecycleToken) {
            return http.post(path + "/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        uploadHeaderImage: function (id, version, file) {
            return io.upload(path + "/" + encodeURIComponent(id) + "/header-image?expectedVersion="
                + encodeURIComponent(version) + "&fileName=" + encodeURIComponent(file.name), file);
        },
        uploadCoverImage: function (id, version, file) {
            return io.upload(path + "/" + encodeURIComponent(id) + "/cover-image?expectedVersion="
                + encodeURIComponent(version) + "&fileName=" + encodeURIComponent(file.name), file);
        },
        removeCoverImage: function (id, version) {
            return http.post(path + "/" + encodeURIComponent(id) + "/cover-image/remove?expectedVersion="
                + encodeURIComponent(version));
        }
    };
});
