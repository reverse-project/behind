define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/editor",
    "text!modules/fansub/components/releasereview.html"],
function (ko, i18n, session, contentLocale, editor, template) {
    function ReleaseReview() {
        var self = this;
        var generation = 0;
        var disposed = false;
        var appliedFilters = { search: "", status: "", locale: "" };
        self.t = i18n.t;
        self.loading = ko.observable(false);
        self.busy = ko.observable(false);
        self.error = ko.observable("");
        self.submissions = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.selected = ko.observable(null);
        self.credits = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.deliveries = ko.observableArray([]);
        self.note = ko.observable("");
        self.search = ko.observable("");
        self.status = ko.observable("");
        self.locale = ko.observable("");
        self.find = function () {
            appliedFilters = { search: self.search().trim(), status: self.status(), locale: self.locale().trim() };
            return self.load(1);
        };
        self.clear = function () {
            self.search("");
            self.status("");
            self.locale("");
            return self.find();
        };
        self.scopeName = function (scope) {
            return i18n.t(["fansub.editor.ip", "fansub.editor.work",
                "fansub.editor.unit", "fansub.editor.release"][scope]);
        };
        self.statusName = function (status) {
            return i18n.t(["fansub.review.pending", "fansub.review.changesRequested",
                "fansub.review.approved", "fansub.review.rejected"][status]);
        };
        function check(response) {
            if (!response.ok || response.stale) {
                var error = new Error(i18n.t(response.status === 409
                    ? "fansub.editor.conflict" : response.status === 403
                        ? "fansub.editor.denied" : "fansub.editor.error"));
                error.stale = response.stale;
                throw error;
            }
            return response.data;
        }
        function report(error, ticket) {
            if (!disposed && generation === ticket && !error.stale) {
                self.error(error.message || i18n.t("fansub.editor.error"));
            }
        }
        function loadCredits(submission, page, ticket) {
            return editor.reviewCredits(submission.releaseId, submission.releaseVersion, page).then(check)
                .then(function (data) {
                    if (!disposed && generation === ticket) {
                        self.credits(data.credits);
                    }
                });
        }
        self.load = function (page, afterReview) {
            var ticket = ++generation;
            self.selected(null);
            self.submissions({ items: [], page: 1, pageCount: 0 });
            self.credits({ items: [], page: 1, pageCount: 0 });
            self.deliveries([]);
            self.note("");
            self.error("");
            self.busy(false);
            self.loading(true);
            return editor.submissions(page, appliedFilters).then(check).then(function (data) {
                if (!disposed && generation === ticket) {
                    if (data.submissions.pageCount > 0 && page > data.submissions.pageCount) {
                        return self.load(data.submissions.pageCount, afterReview);
                    }
                    self.submissions(data.submissions);
                }
            }).catch(function (error) {
                report(afterReview && !error.stale
                    ? new Error(i18n.t("fansub.editor.refreshFailed")) : error, ticket);
            })
                .finally(function () {
                    if (!disposed && generation === ticket) {
                        self.loading(false);
                    }
                });
        };
        self.select = function (submission) {
            if (self.busy() || self.loading()) {
                return;
            }
            var ticket = ++generation;
            self.selected(submission);
            self.credits({ items: [], page: 1, pageCount: 0 });
            self.deliveries([]);
            self.note("");
            self.error("");
            self.loading(true);
            var credits = submission.isCurrentDraft ? loadCredits(submission, 1, ticket) : Promise.resolve();
            var deliveries = editor.reviewDeliveries(submission.id).then(check).then(function (data) {
                if (!disposed && generation === ticket) { self.deliveries(data.items); }
            });
            return Promise.all([credits, deliveries]).catch(function (error) { report(error, ticket); })
                .finally(function () {
                    if (!disposed && generation === ticket) {
                        self.loading(false);
                    }
                });
        };
        self.creditPage = function (page) {
            if (self.busy() || self.loading()) {
                return;
            }
            var ticket = generation;
            self.loading(true);
            return loadCredits(self.selected(), page, ticket).catch(function (error) { report(error, ticket); })
                .finally(function () {
                    if (!disposed && generation === ticket) {
                        self.loading(false);
                    }
                });
        };
        self.review = function (decision) {
            var submission = self.selected();
            if (!submission || !submission.isCurrentDraft || submission.status !== 0
                || self.busy() || self.loading() || self.error()) {
                return Promise.resolve();
            }
            var ticket = generation;
            self.busy(true);
            self.error("");
            return editor.review(submission.id, submission.version, decision, self.note().trim())
                .then(check).then(function () {
                    if (!disposed && generation === ticket) {
                        return self.load(self.submissions().page, true);
                    }
                }).catch(function (error) { report(error, ticket); })
                .finally(function () {
                    if (!disposed && generation === ticket) {
                        self.busy(false);
                    }
                });
        };
        var subscription = session.generation.subscribe(function () { self.load(1); });
        var grantsSubscription = session.grants.subscribe(function () { self.load(1); });
        var localeSubscription = contentLocale.current.subscribe(function () { self.load(1); });
        self.dispose = function () {
            disposed = true;
            generation++;
            subscription.dispose();
            grantsSubscription.dispose();
            localeSubscription.dispose();
        };
        self.load(1);
    }

    return { viewModel: ReleaseReview, template: template };
});
