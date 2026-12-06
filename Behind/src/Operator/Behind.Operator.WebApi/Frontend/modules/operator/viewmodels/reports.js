define(["ko", "models/session", "models/i18n", "models/pager", "modules/operator/models/reports", "modules/operator/models/reportexplorer"],
    function (ko, session, i18n, createPager, api, reportExplorer) {
    return function ReportsViewModel() {
        var self = this, generation = 0, listRequest = 0, detailRequest = 0, disposed = false, activated = false;
        self.isSignedIn = session.isSignedIn;
        self.canRead = ko.pureComputed(function () { return session.hasGrant("Operator.Read"); });
        self.isDenied = ko.pureComputed(function () { return session.isSignedIn() && session.grants() !== null && !self.canRead(); });
        self.loading = ko.observable(false);
        self.detailLoading = ko.observable(false);
        self.message = ko.observable("");
        self.detailMessage = ko.observable("");
        self.items = ko.observableArray([]);
        self.scopes = ko.observableArray([]);
        self.selectedScope = ko.observable(null);
        self.explorer = new reportExplorer.Explorer();
        self.pager = createPager(function () { return self.refresh(); });
        self.text = api.text;
        self.json = api.json;
        function reset() {
            generation++; listRequest++; detailRequest++;
            self.loading(false); self.detailLoading(false); self.message(""); self.detailMessage("");
            self.items([]); self.scopes([]); self.selectedScope(null);
            self.pager.update({ page: 1, pageCount: 0, total: 0 });
        }
        function current(owner) { return !disposed && owner === generation && self.canRead(); }
        self.refresh = function () {
            if (!self.canRead() || disposed) { self.loading(false); return Promise.resolve(false); }
            var owner = generation, request = ++listRequest;
            self.loading(true); self.message("");
            return Promise.resolve().then(function () {
                return current(owner) && request === listRequest ? api.list(self.pager.page()) : { ok: false };
            }).then(function (result) {
                if (!current(owner) || request !== listRequest) { return false; }
                if (!result.ok) { self.items([]); self.message(result.message); return false; }
                var page = result.data.reports;
                if (self.pager.isOutOfRange(page)) {
                    self.pager.clampIfOutOfRange(page);
                    return self.refresh();
                }
                self.items(page.items); self.pager.update(page);
                return true;
            }).catch(function () {
                if (current(owner) && request === listRequest) { self.items([]); self.message(i18n.t("common.error.generic")); }
                return false;
            }).finally(function () { if (current(owner) && request === listRequest) { self.loading(false); } });
        };
        self.open = function (item) {
            if (!self.canRead() || disposed) { self.detailLoading(false); return Promise.resolve(false); }
            var owner = generation, request = ++detailRequest;
            self.scopes([]); self.selectedScope(null); self.detailMessage(""); self.detailLoading(true);
            return Promise.resolve().then(function () {
                return current(owner) && request === detailRequest ? api.get(item.id) : { ok: false };
            }).then(function (result) {
                if (!current(owner) || request !== detailRequest) { return false; }
                if (!result.ok) { self.detailMessage(result.message); return false; }
                if (!result.data || !result.data.root || !result.data.root.run || !result.data.root.graph) {
                    self.detailMessage(i18n.t("common.error.generic")); return false;
                }
                var scopes = api.project(result.data);
                self.scopes(scopes); self.selectedScope(scopes[0]);
                return true;
            }).catch(function () {
                if (current(owner) && request === detailRequest) { self.detailMessage(i18n.t("common.error.generic")); }
                return false;
            }).finally(function () { if (current(owner) && request === detailRequest) { self.detailLoading(false); } });
        };
        self.close = function () {
            detailRequest++; self.detailLoading(false); self.detailMessage(""); self.selectedScope(null); self.scopes([]);
        };
        var scopeChange = self.selectedScope.subscribe(function (scope) { self.explorer.load(self.scopes(), scope); });
        function accessChanged() { reset(); if (activated && self.canRead() && !disposed) { self.refresh(); } }
        var sessionChange = session.generation.subscribe(accessChanged);
        var readChange = self.canRead.subscribe(accessChanged);
        self.activate = function () { if (!activated && !disposed) { activated = true; if (self.canRead()) { self.refresh(); } } };
        self.dispose = function () {
            disposed = true; reset(); sessionChange.dispose(); readChange.dispose(); scopeChange.dispose(); self.explorer.dispose();
            self.canRead.dispose(); self.isDenied.dispose();
        };
    };
});
