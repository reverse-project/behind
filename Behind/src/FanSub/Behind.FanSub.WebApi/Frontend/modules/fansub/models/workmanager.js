define(["models/http", "modules/fansub/models/editorio"], function (http, io) {
    function path(propertyId) {
        return "/fansub/manage/intellectual-properties/" + encodeURIComponent(propertyId) + "/works";
    }
    function teamAssignmentsPath(workId) {
        return "/fansub/manage/works/" + encodeURIComponent(workId) + "/team-assignments";
    }
    function validVersionedResult(response) {
        if (response.ok && !response.stale && (!response.data || typeof response.data.id !== "string"
            || !Number.isSafeInteger(response.data.version) || response.data.version < 1)) {
            throw new Error("Invalid work-team assignment response.");
        }
        return response;
    }
    function validateAssignments(response) {
        if (!response.ok || response.stale) { return response; }
        var page = response.data && response.data.items;
        if (!page || !Array.isArray(page.items) || !Number.isSafeInteger(page.total) || page.total < 0
            || !Number.isInteger(page.page) || page.page < 1 || !Number.isInteger(page.pageCount)
            || page.pageCount < 0 || !Number.isInteger(page.pageSize) || page.pageSize < 1
            || page.items.some(function (item) {
            return !item || typeof item.id !== "string" || !Number.isSafeInteger(item.version)
                || item.version < 1 || typeof item.workId !== "string" || typeof item.teamId !== "string"
                || !Number.isSafeInteger(item.teamVersion) || item.teamVersion < 1
                || typeof item.teamFullName !== "string" || typeof item.teamShortCode !== "string"
                || typeof item.teamIsDeleted !== "boolean";
        })) {
            throw new Error("Invalid work-team assignment list response.");
        }
        return response;
    }
    function validateChoices(response) {
        if (!response.ok || response.stale) { return response; }
        var page = response.data && response.data.items;
        if (!page || !Array.isArray(page.items) || !Number.isInteger(page.page)
            || !Number.isInteger(page.pageCount) || page.items.some(function (item) {
                return !item || typeof item.id !== "string" || !Number.isSafeInteger(item.version)
                    || item.version < 1 || typeof item.fullName !== "string"
                    || typeof item.shortCode !== "string";
            })) {
            throw new Error("Invalid work-team choice response.");
        }
        return response;
    }
    return {
        list: function (propertyId, page, search, deleted) {
            return http.get("/fansub/manage/works?intellectualPropertyId=" + encodeURIComponent(propertyId)
                + "&page=" + encodeURIComponent(page) + "&search=" + encodeURIComponent(search)
                + (deleted ? "&deleted=true" : ""));
        },
        create: function (propertyId, draft) { return http.post(path(propertyId), draft); },
        update: function (propertyId, id, draft) {
            return http.post(path(propertyId) + "/" + encodeURIComponent(id), draft);
        },
        lifecycle: function (id, action, version, lifecycleToken) {
            return http.post("/fansub/manage/works/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        uploadCoverImage: function (propertyId, id, version, file) {
            return io.upload(path(propertyId) + "/" + encodeURIComponent(id) + "/cover-image?expectedVersion="
                + encodeURIComponent(version) + "&fileName=" + encodeURIComponent(file.name), file);
        },
        removeCoverImage: function (propertyId, id, version) {
            return http.post(path(propertyId) + "/" + encodeURIComponent(id) + "/cover-image/remove?expectedVersion="
                + encodeURIComponent(version));
        },
        listTeamAssignments: function (workId, page, search, teamStatus) {
            var url = teamAssignmentsPath(workId) + "?page=" + encodeURIComponent(page)
                + "&search=" + encodeURIComponent(search);
            if (teamStatus && teamStatus !== "all") {
                url += "&teamStatus=" + encodeURIComponent(teamStatus);
            }
            return http.get(url).then(validateAssignments);
        },
        listTeamChoices: function (workId, page, search) {
            return http.get("/fansub/manage/works/" + encodeURIComponent(workId) + "/team-choices?page="
                + encodeURIComponent(page) + "&search=" + encodeURIComponent(search)).then(validateChoices);
        },
        assignTeam: function (workId, assignment) {
            return http.post(teamAssignmentsPath(workId), assignment).then(validVersionedResult);
        },
        removeTeamAssignment: function (workId, assignmentId, expectedVersion) {
            return http.post(teamAssignmentsPath(workId) + "/" + encodeURIComponent(assignmentId) + "/remove",
                { expectedVersion: expectedVersion }).then(validVersionedResult);
        }
    };
});
