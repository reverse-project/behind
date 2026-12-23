define(["models/http", "modules/fansub/models/editorio"], function (http, io) {
    function path(workId) {
        return "/fansub/manage/works/" + encodeURIComponent(workId) + "/units";
    }
    function groupsPath(workId) {
        return "/fansub/manage/works/" + encodeURIComponent(workId) + "/groups";
    }
    return {
        list: function (workId, page, search, group, isFiller, deleted) { return http.get(path(workId) + "?page=" + encodeURIComponent(page)
            + "&search=" + encodeURIComponent(search || "")
            + (group ? group.id ? "&groupId=" + encodeURIComponent(group.id) : "&ungrouped=true" : "")
            + (isFiller == null ? "" : "&isFiller=" + encodeURIComponent(isFiller))
            + (deleted ? "&deleted=true" : "")); },
        lifecycle: function (id, action, version, lifecycleToken) {
            return http.post("/fansub/manage/work-units/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        create: function (workId, draft) { return http.post(path(workId), draft); },
        update: function (workId, id, draft) { return http.post(path(workId) + "/" + encodeURIComponent(id), draft); },
        uploadUnitCover: function (workId, id, version, file) {
            return io.upload(path(workId) + "/" + encodeURIComponent(id) + "/cover-image?expectedVersion="
                + encodeURIComponent(version) + "&fileName=" + encodeURIComponent(file.name), file);
        },
        removeUnitCover: function (workId, id, version) {
            return http.post(path(workId) + "/" + encodeURIComponent(id) + "/cover-image/remove?expectedVersion="
                + encodeURIComponent(version));
        },
        listGroups: function (workId, page, search, isFiller, deleted) { return http.get(groupsPath(workId) + "?page=" + encodeURIComponent(page)
            + "&search=" + encodeURIComponent(search || "")
            + (isFiller == null ? "" : "&isFiller=" + encodeURIComponent(isFiller))
            + (deleted ? "&deleted=true" : "")); },
        createGroup: function (workId, draft) { return http.post(groupsPath(workId), draft); },
        updateGroup: function (workId, id, draft) { return http.post(groupsPath(workId) + "/" + encodeURIComponent(id), draft); },
        uploadGroupCover: function (workId, id, version, file) {
            return io.upload(groupsPath(workId) + "/" + encodeURIComponent(id) + "/cover-image?expectedVersion="
                + encodeURIComponent(version) + "&fileName=" + encodeURIComponent(file.name), file);
        },
        removeGroupCover: function (workId, id, version) {
            return http.post(groupsPath(workId) + "/" + encodeURIComponent(id) + "/cover-image/remove?expectedVersion="
                + encodeURIComponent(version));
        },
        groupLifecycle: function (id, action, version, lifecycleToken) {
            return http.post("/fansub/manage/work-groups/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        assignGroup: function (workId, id, draft) { return http.post(path(workId) + "/" + encodeURIComponent(id) + "/group", draft); }
    };
});
