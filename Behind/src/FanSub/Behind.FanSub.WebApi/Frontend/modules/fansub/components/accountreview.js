define(["ko", "models/http", "models/i18n", "models/session", "models/contentlocale",
    "text!modules/fansub/components/accountreview.html"],
function (ko, http, i18n, session, contentLocale, template) {
    function AccountReview() {
        var self = this, generation = 0, disposed = false, appliedSearch = "", appliedStatus = "";
        var path = "/fansub/manage/team-member-account-links";
        var statuses = ["Pending", "Approved", "Rejected", "RemovalPending", "Removed"];
        function emptyPage() { return { items: [], page: 1, pageCount: 0 }; }
        self.t = i18n.t;
        self.canModerate = ko.pureComputed(function () {
            return session.hasGrant("FanSubTeamMemberAccountModeration.Manage");
        });
        self.items = ko.observable(emptyPage());
        self.selected = ko.observable(null);
        self.status = ko.observable("");
        self.search = ko.observable("");
        self.note = ko.observable("");
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.loading = ko.observable(false);
        self.busy = ko.observable(false);
        function current(ticket) { return !disposed && ticket === generation && self.canModerate(); }
        function check(response) {
            if (!response.ok || response.stale) {
                var error = new Error(i18n.t(response.status === 409
                    ? "fansub.registrationReview.conflict" : response.status === 401 || response.status === 403
                        ? "fansub.accountReview.denied" : "fansub.registrationReview.error"));
                error.status = response.status;
                throw error;
            }
            return response.data;
        }
        self.statusName = function (status) { return i18n.t("fansub.accountReview.status" + status); };
        self.find = function () {
            appliedSearch = self.search().trim();
            appliedStatus = self.status();
            return self.load(1);
        };
        self.load = function (page, afterReview) {
            var ticket = ++generation;
            self.items(emptyPage()); self.selected(null); self.note(""); self.error("");
            self.loading(false); self.busy(false);
            if (!afterReview) { self.notice(""); }
            if (!self.canModerate()) { self.notice(""); return Promise.resolve(); }
            self.loading(true);
            var query = "?page=" + encodeURIComponent(page) + "&search=" + encodeURIComponent(appliedSearch);
            if (appliedStatus) { query += "&status=" + encodeURIComponent(appliedStatus); }
            return http.get(path + query).then(check).then(function (data) {
                if (!current(ticket)) { return; }
                var result = data && data.links;
                if (!result || !Array.isArray(result.items) || !Number.isInteger(result.page)
                    || !Number.isInteger(result.pageCount) || result.items.some(function (item) {
                        if (!item || typeof item.id !== "string" || typeof item.teamId !== "string"
                            || typeof item.memberName !== "string" || typeof item.accountId !== "string"
                            || !Number.isSafeInteger(item.version) || item.version < 1) { return true; }
                        if (Number.isInteger(item.status)) { item.status = statuses[item.status]; }
                        return statuses.indexOf(item.status) < 0;
                    })) { throw new Error(i18n.t("fansub.registrationReview.error")); }
                if (result.pageCount > 0 && page > result.pageCount) {
                    return self.load(result.pageCount, afterReview);
                }
                self.items(result);
            }).catch(function (error) {
                if (current(ticket)) {
                    self.error(afterReview ? i18n.t("fansub.registrationReview.refreshFailed") : error.message);
                }
            }).finally(function () { if (current(ticket)) { self.loading(false); } });
        };
        self.select = function (item) {
            if (!self.loading() && !self.busy() && self.canModerate()) {
                self.selected(item); self.note(""); self.error(""); self.notice("");
            }
        };
        self.review = function (decision) {
            var item = self.selected();
            if (!item || !self.canModerate() || self.loading() || self.busy() || self.error()
                || !["Pending", "RemovalPending"].includes(item.status) || ![0, 1].includes(decision)
                || self.note().length > 2000) { return Promise.resolve(); }
            var ticket = generation;
            self.busy(true);
            return http.post(path + "/" + encodeURIComponent(item.id) + "/review",
                { expectedVersion: item.version, decision: decision, note: self.note().trim() || null })
                .then(check).then(function () {
                    if (current(ticket)) {
                        self.notice(i18n.t("fansub.registrationReview.saved"));
                        return self.load(self.items().page, true);
                    }
                }).catch(function (error) {
                    if (current(ticket)) {
                        self.error([401, 403, 404, 409].includes(error.status)
                            ? error.message : i18n.t("fansub.registrationReview.uncertain"));
                    }
                }).finally(function () { if (current(ticket)) { self.busy(false); } });
        };
        var identity = session.generation.subscribe(function () { self.load(1); });
        var grants = session.grants.subscribe(function () { self.load(1); });
        var locale = contentLocale.current.subscribe(function () { self.load(1); });
        self.dispose = function () {
            disposed = true; generation++;
            identity.dispose(); grants.dispose(); locale.dispose(); self.canModerate.dispose();
        };
        self.load(1);
    }
    return { viewModel: AccountReview, template: template };
});
