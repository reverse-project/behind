define(["models/http", "modules/fansub/models/editorio"], function (http, io) {
    function releasePath(id) {
        return "/fansub/manage/releases/" + encodeURIComponent(id);
    }
    function versionQuery(version) {
        return "?releaseVersion=" + encodeURIComponent(version);
    }
    function listFilters(search, filterName, filter) {
        var query = search ? "&search=" + encodeURIComponent(search) : "";
        return filter !== undefined && filter !== "" ? query + "&" + filterName + "=" + encodeURIComponent(filter) : query;
    }
    return {
        releases: function (page, filters) {
            var path = "/fansub/manage/releases?page=" + encodeURIComponent(page) + "&pageSize=20";
            if (filters && filters.workUnitId) {
                path += "&workUnitId=" + encodeURIComponent(filters.workUnitId);
            }
            if (filters && filters.locale) {
                path += "&locale=" + encodeURIComponent(filters.locale);
            }
            if (filters && filters.deleted) {
                path += "&deleted=true";
            }
            return http.get(path);
        },
        create: function (draft) { return http.post("/fansub/manage/releases", draft); },
        update: function (id, draft) { return http.post(releasePath(id), draft); },
        deleteRelease: function (id, version, lifecycleToken) {
            return http.post(releasePath(id) + "/delete/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        restoreRelease: function (id, version, lifecycleToken) {
            return http.post(releasePath(id) + "/restore/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        hardDeleteRelease: function (id, version, lifecycleToken) {
            return http.post(releasePath(id) + "/hard/delete/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        publish: function (id, version) {
            return http.post(releasePath(id) + "/publish", { expectedVersion: version });
        },
        discard: function (id, version) {
            return http.post(releasePath(id) + "/discard", { expectedVersion: version });
        },
        pages: function (id, version, deleted) {
            return http.get(releasePath(id) + "/pages" + versionQuery(version) + (deleted ? "&deleted=true" : ""));
        },
        deliveries: function (id, version, deleted) {
            return http.get(releasePath(id) + "/deliveries" + versionQuery(version)
                + (deleted ? "&deleted=true" : ""));
        },
        uploadDelivery: function (teamId, id, version, file) {
            return io.upload("/fansub/teams/" + encodeURIComponent(teamId) + "/releases/"
                + encodeURIComponent(id) + "/deliveries/files" + versionQuery(version)
                + "&fileName=" + encodeURIComponent(file.name), file);
        },
        addDeliveryLink: function (id, version, teamId, name, address) {
            return http.post(releasePath(id) + "/deliveries/links",
                { releaseVersion: version, teamId: teamId, name: name, address: address });
        },
        deleteDelivery: function (id, version, item) {
            return http.post(releasePath(id) + "/deliveries/" + encodeURIComponent(item.id) + "/delete/observed",
                { releaseVersion: version, expectedVersion: item.version, expectedLifecycleToken: item.lifecycleToken });
        },
        restoreDelivery: function (id, version, item) {
            return http.post(releasePath(id) + "/deliveries/" + encodeURIComponent(item.id) + "/restore/observed",
                { releaseVersion: version, expectedVersion: item.version, expectedLifecycleToken: item.lifecycleToken });
        },
        hardDeleteDelivery: function (id, version, item) {
            return http.post(releasePath(id) + "/deliveries/" + encodeURIComponent(item.id) + "/hard/delete/observed",
                { expectedVersion: item.version, expectedLifecycleToken: item.lifecycleToken });
        },
        reviewDeliveries: function (submissionId) {
            return http.get("/fansub/moderation/release-submissions/" + encodeURIComponent(submissionId) + "/deliveries");
        },
        previewUrl: function (id, version, pageId) {
            return http.get(releasePath(id) + "/pages/" + encodeURIComponent(pageId)
                + "/preview-url" + versionQuery(version));
        },
        upload: function (teamId, id, version, file, zip) {
            var path = "/fansub/teams/" + encodeURIComponent(teamId) + "/releases/"
                + encodeURIComponent(id) + "/pages" + (zip ? "/import" : "")
                + versionQuery(version);
            if (!zip) {
                path += "&fileName=" + encodeURIComponent(file.name);
            }
            return io.upload(path, file);
        },
        reorder: function (id, version, pages) {
            return http.post(releasePath(id) + "/pages/reorder/versioned", { releaseVersion: version, pages: pages });
        },
        deletePage: function (id, version, page) {
            return http.post(releasePath(id) + "/pages/" + encodeURIComponent(page.id) + "/delete/observed",
                { releaseVersion: version, expectedPageVersion: page.version, expectedLifecycleToken: page.lifecycleToken });
        },
        restorePage: function (id, version, page) {
            return http.post(releasePath(id) + "/pages/" + encodeURIComponent(page.id) + "/restore/observed",
                { releaseVersion: version, expectedPageVersion: page.version, expectedLifecycleToken: page.lifecycleToken });
        },
        hardDeletePage: function (id, version, page) {
            return http.post(releasePath(id) + "/pages/" + encodeURIComponent(page.id) + "/hard/delete/observed",
                { releaseVersion: version, expectedPageVersion: page.version, expectedLifecycleToken: page.lifecycleToken });
        },
        credits: function (id, version, page, search, scope) {
            return http.get(releasePath(id) + "/credits" + versionQuery(version)
                + "&page=" + encodeURIComponent(page) + "&pageSize=20" + listFilters(search, "scope", scope));
        },
        addCredit: function (id, credit) {
            return http.post(releasePath(id) + "/credits", credit);
        },
        deleteCredit: function (creditId) {
            return http.post("/fansub/manage/release-credits/" + encodeURIComponent(creditId) + "/delete");
        },
        account: function (id) {
            return http.get("/users/profiles/" + encodeURIComponent(id));
        },
        accounts: function (query) {
            return http.get("/fansub/translation/accounts?query=" + encodeURIComponent(query));
        },
        workUnits: function (search, page) {
            return http.get("/fansub/translation/work-units?search=" + encodeURIComponent(search)
                + "&page=" + encodeURIComponent(page) + "&pageSize=20");
        },
        teamChoices: function (search, page) {
            return http.get("/fansub/translation/teams?search=" + encodeURIComponent(search)
                + "&page=" + encodeURIComponent(page) + "&pageSize=20");
        },
        teams: function (id, version, page, search) {
            return http.get(releasePath(id) + "/teams" + versionQuery(version)
                + "&page=" + encodeURIComponent(page) + "&pageSize=20" + listFilters(search));
        },
        addTeam: function (id, version, team) {
            return http.post(releasePath(id) + "/teams",
                { releaseVersion: version, teamId: team.id, teamVersion: team.version });
        },
        deleteTeam: function (id, version, team) {
            return http.post(releasePath(id) + "/teams/" + encodeURIComponent(team.id) + "/delete",
                { releaseVersion: version, expectedVersion: team.version });
        },
        checklist: function (id, version, page, search, completed) {
            return http.get(releasePath(id) + "/checklist-items" + versionQuery(version)
                + "&page=" + encodeURIComponent(page) + "&pageSize=20" + listFilters(search, "completed", completed));
        },
        saveChecklist: function (id, item, draft) {
            return http.post(releasePath(id) + "/checklist-items" + (item ? "/" + encodeURIComponent(item.id) : ""),
                draft);
        },
        deleteChecklist: function (id, version, item) {
            return http.post(releasePath(id) + "/checklist-items/" + encodeURIComponent(item.id) + "/delete",
                { releaseVersion: version, expectedVersion: item.version });
        },
        submit: function (id, version, teamId) {
            return http.post(releasePath(id) + "/submit", { releaseVersion: version, submitterTeamId: teamId });
        },
        complete: function (id, version, teamId) {
            return http.post(releasePath(id) + "/complete", { releaseVersion: version, submitterTeamId: teamId });
        },
        submissions: function (page, filters) {
            var path = "/fansub/manage/release-submissions?page=" + encodeURIComponent(page) + "&pageSize=20";
            filters = filters || { status: "" };
            if (filters.status !== "") {
                path += "&status=" + encodeURIComponent(filters.status);
            }
            if (filters.search) {
                path += "&search=" + encodeURIComponent(filters.search);
            }
            if (filters.locale) {
                path += "&locale=" + encodeURIComponent(filters.locale);
            }
            return http.get(path);
        },
        reviewCredits: function (id, version, page) {
            return http.get("/fansub/moderation/releases/" + encodeURIComponent(id) + "/credits"
                + versionQuery(version) + "&page=" + encodeURIComponent(page) + "&pageSize=20");
        },
        review: function (id, version, decision, note) {
            return http.post("/fansub/manage/release-submissions/" + encodeURIComponent(id) + "/review",
                { expectedVersion: version, decision: decision, note: note || null });
        }
    };
});
