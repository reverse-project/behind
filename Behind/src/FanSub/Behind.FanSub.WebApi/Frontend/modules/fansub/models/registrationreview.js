define(["models/http"], function (http) {
    var path = "/fansub/manage/team-registration-requests";
    var statuses = ["Pending", "Approved", "Rejected"];

    function validItem(item) {
        if (!item || typeof item.id !== "string" || !Number.isSafeInteger(item.version) || item.version < 1
            || typeof item.teamId !== "string" || !Number.isSafeInteger(item.teamVersion) || item.teamVersion < 1
            || typeof item.teamFullName !== "string" || typeof item.teamShortCode !== "string"
            || !Array.isArray(item.teamMembers) || item.teamMembers.some(function (member) { return typeof member !== "string"; })
            || !(item.teamMemberStatuses === undefined || item.teamMemberStatuses === null
                || (Array.isArray(item.teamMemberStatuses)
                    && item.teamMemberStatuses.length === item.teamMembers.length
                    && item.teamMemberStatuses.every(function (status) {
                        return status === "Active" || status === "Inactive" || status === 0 || status === 1;
                    })))
            || typeof item.teamDescription !== "string" || typeof item.submittedBy !== "string"
            || !(item.teamWebsiteUrl === null || typeof item.teamWebsiteUrl === "string")) {
            return false;
        }
        if (Number.isInteger(item.status)) {
            item.status = statuses[item.status];
        }
        return statuses.indexOf(item.status) >= 0;
    }

    function validate(response, page) {
        if (!response.ok || response.stale) {
            return response;
        }
        var data = page ? response.data && response.data.requests : response.data;
        if (page ? !data || !Array.isArray(data.items) || !Number.isInteger(data.page)
            || !Number.isInteger(data.pageCount) || data.items.some(function (item) { return !validItem(item); })
            : !validItem(data)) {
            throw new Error("Invalid team registration moderation response.");
        }
        return response;
    }

    return {
        list: function (page, status, search) {
            var query = "?page=" + encodeURIComponent(page) + "&search=" + encodeURIComponent(search || "");
            if (status) {
                query += "&status=" + encodeURIComponent(status);
            }
            return http.get(path + query).then(function (response) { return validate(response, true); });
        },
        find: function (id) {
            return http.get(path + "/" + encodeURIComponent(id)).then(function (response) {
                return validate(response, false);
            });
        },
        review: function (id, version, decision, note) {
            return http.post(path + "/" + encodeURIComponent(id) + "/review",
                { expectedVersion: version, decision: decision, note: note || null });
        },
        requestCurrentProfileReview: function (id, version) {
            return http.post(path + "/" + encodeURIComponent(id) + "/current-profile-review",
                { expectedVersion: version });
        }
    };
});
