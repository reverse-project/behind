define(["models/http"], function (http) {
    function ownerPath(propertyId, workId) {
        return workId
            ? "/fansub/manage/works/" + encodeURIComponent(workId) + "/genres"
            : "/fansub/manage/intellectual-properties/" + encodeURIComponent(propertyId) + "/genres";
    }

    function listQuery(page, search, letter) {
        var query = "?page=" + encodeURIComponent(page);
        if (search) query += "&search=" + encodeURIComponent(search);
        if (letter) query += "&letter=" + encodeURIComponent(letter);
        return query;
    }

    return {
        direct: function (propertyId, workId, page, search, letter, deleted) {
            var query = listQuery(page, search, letter);
            if (deleted) query += "&deleted=true";
            return http.get(ownerPath(propertyId, workId) + query);
        },
        effective: function (workId, page, search, letter) {
            return http.get("/fansub/manage/works/" + encodeURIComponent(workId)
                + "/genres/effective" + listQuery(page, search, letter));
        },
        assign: function (propertyId, workId, genreId) {
            return http.post(ownerPath(propertyId, workId) + "/" + encodeURIComponent(genreId));
        },
        lifecycle: function (workId, id, action, version, lifecycleToken) {
            var base = workId
                ? "/fansub/manage/work-genres/"
                : "/fansub/manage/intellectual-property-genres/";
            return http.post(base + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        }
    };
});
