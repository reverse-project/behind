define(["models/http", "modules/fansub/models/editorio"], function (http, io) {
    var path = "/fansub/manage/teams";
    var linkStatuses = ["Pending", "Approved", "Rejected", "RemovalPending", "Removed"];
    function logoUrl(id, logoId) {
        return path + "/" + encodeURIComponent(id) + "/logos/" + encodeURIComponent(logoId);
    }
    function accountLinksPath(teamId) {
        return path + "/" + encodeURIComponent(teamId) + "/account-links";
    }
    function optionalString(value) {
        return value === null || typeof value === "undefined" || typeof value === "string";
    }
    function validateVersionedMutation(response) {
        if (response.ok && !response.stale && (!response.data || typeof response.data.id !== "string"
            || !Number.isSafeInteger(response.data.version) || response.data.version < 1)) {
            throw new Error("Invalid team account-link mutation response.");
        }
        return response;
    }
    function validLink(item) {
        if (!item || typeof item.id !== "string" || !Number.isSafeInteger(item.version)
            || item.version < 1 || typeof item.teamId !== "string"
            || !Number.isSafeInteger(item.teamVersion) || item.teamVersion < 1
            || !Number.isSafeInteger(item.memberIndex) || item.memberIndex < 0
            || typeof item.memberName !== "string" || typeof item.accountId !== "string"
            || !optionalString(item.accountLabel) || typeof item.requestedBy !== "string"
            || !optionalString(item.reviewedBy) || !optionalString(item.reviewedAt)
            || !optionalString(item.decisionNote) || !optionalString(item.removalRequestedBy)
            || !optionalString(item.removalRequestedAt)) {
            return false;
        }
        if (Number.isInteger(item.status) && item.status >= 0 && item.status < linkStatuses.length) {
            item.status = linkStatuses[item.status];
        }
        return typeof item.status === "string" && linkStatuses.indexOf(item.status) >= 0;
    }
    function validateLinks(response) {
        if (!response.ok || response.stale) { return response; }
        var page = response.data && response.data.links;
        if (!page || !Array.isArray(page.items) || !Number.isInteger(page.page)
            || !Number.isInteger(page.pageCount) || page.items.some(function (item) {
                return !validLink(item);
            })) {
            throw new Error("Invalid team account-link response.");
        }
        return response;
    }
    return {
        list: function (page, search, deleted) {
            return http.get(path + "?page=" + encodeURIComponent(page) + "&search=" + encodeURIComponent(search)
                + (deleted ? "&deleted=true" : ""))
                .then(function (response) {
                    if (!response.ok || response.stale) { return response; }
                    var page = response.data && response.data.items;
                    if (!page || !Array.isArray(page.items) || !Number.isInteger(page.page)
                        || !Number.isInteger(page.pageCount) || page.items.some(function (item) {
                            return !item || typeof item.id !== "string" || !Number.isSafeInteger(item.version)
                                || item.version < 1 || typeof item.fullName !== "string"
                                || typeof item.shortCode !== "string" || !Array.isArray(item.members)
                                || item.members.some(function (member) {
                                    return typeof member === "string"
                                        ? false
                                        : !member || typeof member.name !== "string"
                                            || !["Active", "Inactive", 0, 1].includes(member.status);
                                })
                                || typeof item.description !== "string"
                                || !(item.websiteUrl === null || typeof item.websiteUrl === "string")
                                || !(item.logoId === null || typeof item.logoId === "string")
                                || item.isDeleted !== !!deleted
                                || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0;
                        })) {
                        throw new Error("Invalid team list response.");
                    }
                    return response;
                });
        },
        create: function (draft) { return http.post(path, draft); },
        update: function (id, draft) { return http.post(path + "/" + encodeURIComponent(id), draft); },
        lifecycle: function (id, action, version, lifecycleToken) {
            return http.post(path + "/" + encodeURIComponent(id) + "/" + action + "/observed",
                { expectedVersion: version, expectedLifecycleToken: lifecycleToken });
        },
        uploadLogo: function (id, version, file) {
            var url = path + "/" + encodeURIComponent(id) + "/logo?expectedVersion="
                + encodeURIComponent(version) + "&fileName=" + encodeURIComponent(file.name);
            return io.upload(url, file).then(function (response) {
                var data = response.data;
                if (response.ok && (!data || data.id !== id || !Number.isSafeInteger(data.version)
                    || data.version < 1 || typeof data.logoId !== "string"
                    || data.url !== logoUrl(id, data.logoId))) {
                    throw new Error("Invalid team logo upload response.");
                }
                return response;
            });
        },
        removeLogo: function (id, version) {
            return http.post(path + "/" + encodeURIComponent(id) + "/logo/remove?expectedVersion="
                + encodeURIComponent(version));
        },
        searchAccounts: function (query) {
            return http.get("/fansub/manage/team-accounts?query=" + encodeURIComponent(query))
                .then(function (response) {
                    if (!response.ok || response.stale) { return response; }
                    var accounts = response.data && response.data.accounts;
                    if (!Array.isArray(accounts) || accounts.some(function (account) {
                        return !account || typeof account.id !== "string" || typeof account.label !== "string";
                    })) {
                        throw new Error("Invalid team account search response.");
                    }
                    return response;
                });
        },
        listAccountLinks: function (teamId, page, search, status) {
            var url = accountLinksPath(teamId) + "?page=" + encodeURIComponent(page);
            if (search) { url += "&search=" + encodeURIComponent(search); }
            if (status !== "" && status !== undefined && status !== null) {
                url += "&status=" + encodeURIComponent(status);
            }
            return http.get(url).then(validateLinks);
        },
        assignAccount: function (teamId, assignment) {
            return http.post(accountLinksPath(teamId) + "/assign", assignment)
                .then(validateVersionedMutation);
        },
        removeAccount: function (teamId, linkId, removal) {
            return http.post(accountLinksPath(teamId) + "/" + encodeURIComponent(linkId) + "/remove", removal)
                .then(validateVersionedMutation);
        },
        logoUrl: logoUrl
    };
});
