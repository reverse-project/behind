define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/registrationreview",
    "text!modules/fansub/components/registrationreview.html"],
function (ko, i18n, session, contentLocale, api, template) {
    function RegistrationReview() {
        var self = this, generation = 0, disposed = false, appliedSearch = "", suppressStatusLoad = false;
        function emptyPage() { return { items: [], page: 1, pageCount: 0 }; }
        self.t = i18n.t;
        self.canModerate = ko.pureComputed(function () {
            return session.hasGrant("FanSubTeamRegistrationModeration.Manage");
        });
        self.status = ko.observable("Pending");
        self.search = ko.observable("");
        self.requests = ko.observable(emptyPage());
        self.selected = ko.observable(null);
        self.note = ko.observable("");
        self.loading = ko.observable(false);
        self.busy = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.find = function () {
            appliedSearch = self.search().trim();
            return self.load(1);
        };
        self.statusName = function (status) {
            return i18n.t("fansub.registrationReview.status" + status);
        };
        self.memberStatusAt = function (item, index) {
            if (!item) { return "Active"; }
            var statuses = item.teamMemberStatuses;
            if (!statuses || statuses[index] === undefined) { return "Active"; }
            return statuses[index] === 1 || statuses[index] === "Inactive" ? "Inactive" : "Active";
        };
        self.memberStatusText = function (status) {
            return i18n.tOr(
                status === "Inactive" ? "fansub.teams.memberInactive" : "fansub.teams.memberActive",
                status === "Inactive" ? "Inactive" : "Active");
        };
        self.website = function (value) {
            try {
                var url = new URL(value);
                return url.protocol === "http:" || url.protocol === "https:" ? url.href : "";
            } catch (error) {
                return "";
            }
        };
        function current(ticket) {
            return !disposed && ticket === generation && self.canModerate();
        }
        function check(response) {
            if (!response.ok || response.stale) {
                var error = new Error(i18n.t(response.status === 401 || response.status === 403
                    ? "fansub.registrationReview.denied" : response.status === 409
                        ? "fansub.registrationReview.conflict" : response.status === 404
                            ? "fansub.registrationReview.missing" : "fansub.registrationReview.error"));
                error.status = response.status;
                throw error;
            }
            return response.data;
        }
        function report(error, ticket, fallback) {
            if (current(ticket)) {
                if (error.status === 401 || error.status === 403) {
                    self.requests(emptyPage());
                    self.selected(null);
                    self.note("");
                    self.notice("");
                    fallback = "";
                }
                self.error(fallback ? i18n.t(fallback) : error.message || i18n.t("fansub.registrationReview.error"));
            }
        }
        self.load = function (page, afterReview) {
            var ticket = ++generation;
            self.requests(emptyPage());
            self.selected(null);
            self.note("");
            self.error("");
            self.loading(false);
            self.busy(false);
            if (!afterReview) {
                self.notice("");
            }
            if (!self.canModerate()) {
                self.notice("");
                return Promise.resolve();
            }
            self.loading(true);
            return api.list(page, self.status(), appliedSearch).then(check).then(function (data) {
                if (!current(ticket)) {
                    return;
                }
                if (data.requests.pageCount > 0 && page > data.requests.pageCount) {
                    return self.load(data.requests.pageCount, afterReview);
                }
                self.requests(data.requests);
            }).catch(function (error) {
                report(error, ticket, afterReview ? "fansub.registrationReview.refreshFailed" : "");
            }).finally(function () {
                if (current(ticket)) {
                    self.loading(false);
                }
            });
        };
        self.select = function (item) {
            if (!self.canModerate() || self.loading() || self.busy()) {
                return Promise.resolve();
            }
            var ticket = ++generation;
            self.selected(null);
            self.note("");
            self.error("");
            self.notice("");
            self.loading(true);
            return api.find(item.id).then(check).then(function (data) {
                if (current(ticket)) {
                    self.selected(data);
                }
            }).catch(function (error) { report(error, ticket); }).finally(function () {
                if (current(ticket)) {
                    self.loading(false);
                }
            });
        };
        self.review = function (decision) {
            var item = self.selected();
            if (!self.canModerate() || !item || item.status !== "Pending" || [1, 2].indexOf(decision) < 0
                || self.loading() || self.busy() || self.error() || self.note().length > 2000) {
                return Promise.resolve();
            }
            var ticket = generation;
            self.busy(true);
            return api.review(item.id, item.version, decision, self.note().trim()).then(check).then(function () {
                if (current(ticket)) {
                    self.notice(i18n.t("fansub.registrationReview.saved"));
                    return self.load(self.requests().page, true);
                }
            }).catch(function (error) {
                report(error, ticket, [401, 403, 404, 409].indexOf(error.status) >= 0
                    ? "" : "fansub.registrationReview.uncertain");
            }).finally(function () {
                if (current(ticket)) {
                    self.busy(false);
                }
            });
        };
        self.requestCurrentProfileReview = function () {
            var item = self.selected();
            if (!self.canModerate() || !item || self.loading() || self.busy() || self.error()) {
                return Promise.resolve();
            }
            var ticket = generation;
            self.busy(true);
            return api.requestCurrentProfileReview(item.id, item.version).then(check).then(function () {
                if (current(ticket)) {
                    self.notice(i18n.t("fansub.registrationReview.currentQueued"));
                    self.search("");
                    appliedSearch = "";
                    suppressStatusLoad = true;
                    self.status("Pending");
                    suppressStatusLoad = false;
                    return self.load(1, true);
                }
            }).catch(function (error) {
                report(error, ticket, error.status === 409 ? "fansub.registrationReview.currentConflict"
                    : [401, 403, 404].indexOf(error.status) >= 0
                        ? "" : "fansub.registrationReview.uncertain");
            }).finally(function () {
                if (current(ticket)) {
                    self.busy(false);
                }
            });
        };
        var statusSubscription = self.status.subscribe(function () {
            if (!suppressStatusLoad) { self.load(1); }
        });
        var identitySubscription = session.generation.subscribe(function () { self.load(1); });
        var grantsSubscription = session.grants.subscribe(function () { self.load(1); });
        var localeSubscription = contentLocale.current.subscribe(function () { self.load(1); });
        self.dispose = function () {
            disposed = true;
            generation++;
            statusSubscription.dispose();
            identitySubscription.dispose();
            grantsSubscription.dispose();
            localeSubscription.dispose();
            self.canModerate.dispose();
        };
        self.load(1);
    }

    return { viewModel: RegistrationReview, template: template };
});
