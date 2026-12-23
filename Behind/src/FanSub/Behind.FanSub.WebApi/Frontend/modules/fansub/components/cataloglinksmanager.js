define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/cataloglinks",
    "text!modules/fansub/components/cataloglinksmanager.html"],
function (ko, i18n, session, contentLocale, api, template) {
    function CatalogLinksManager(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        var appliedSearch = "";
        var appliedKind = "";
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        function emptyItems() { return { items: [], page: 1, pageCount: 0, total: 0 }; }
        self.t = i18n.t;
        self.ownerScope = ko.observable(String(ko.unwrap(params.ownerScope)));
        self.ownerId = ko.observable(ko.unwrap(params.ownerId));
        self.deleted = ko.observable(false);
        self.search = ko.observable("");
        self.kindFilter = ko.observable("");
        self.items = ko.observable(emptyItems());
        self.selected = ko.observable(null);
        self.kind = ko.observable("0");
        self.label = ko.observable("");
        self.url = ko.observable("");
        self.busy = ko.observable(false);
        self.parentBusy = params.parentBusy;
        self.ready = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.canWrite = ko.pureComputed(function () { return session.hasGrant("FanSubCatalogManagement.Write"); });
        self.canDelete = ko.pureComputed(function () { return session.hasGrant("FanSubCatalogManagement.Delete"); });
        self.canRestore = ko.pureComputed(function () { return session.hasGrant("RawDatabase.Manage"); });
        self.dirty = ko.pureComputed(function () {
            var selected = self.selected();
            return selected && !selected.isDeleted
                ? self.label() !== selected.label || self.url() !== selected.url || self.kind() !== String(selected.kind)
                : !selected && !!(self.label().trim() || self.url().trim() || self.kind() !== "0");
        });
        self.canLeave = function () {
            return !self.busy() && !self.parentBusy()
                && (!self.dirty() || window.confirm(i18n.t("fansub.properties.confirmDiscard")));
        };
        var unregisterGuard = params.registerChildGuard(self.canLeave);
        function clearForm() {
            self.selected(null);
            self.kind("0");
            self.label("");
            self.url("");
        }
        function reset() {
            generation++;
            self.busy(false);
            self.ready(false);
            self.items(emptyItems());
            self.error("");
            self.notice("");
            clearForm();
        }
        function failure(response) {
            return i18n.t(response.status === 409 ? "fansub.catalogLinks.conflict"
                : response.status === 403 ? "fansub.catalogLinks.denied"
                : response.status === 400 ? "fansub.catalogLinks.invalid" : "fansub.catalogLinks.error");
        }
        function refresh(page, ticket, afterMutation) {
            return api.manage(Number(self.ownerScope()), self.ownerId().trim(), page, self.deleted(), appliedSearch, appliedKind).then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.ready(false);
                    self.items(emptyItems());
                    self.notice("");
                    self.error(afterMutation ? i18n.t("fansub.catalogLinks.refreshFailed") : failure(response));
                    return;
                }
                self.items(response.data.items);
                self.ready(true);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.ready(false);
                    self.items(emptyItems());
                    self.notice("");
                    self.error(i18n.t(afterMutation ? "fansub.catalogLinks.refreshFailed" : "fansub.catalogLinks.error"));
                }
            });
        }
        self.load = function (page, applyFilters) {
            if (!self.canLeave()) {
                return Promise.resolve();
            }
            if (applyFilters === true) {
                appliedSearch = self.search().trim();
                appliedKind = self.kindFilter();
            }
            var ticket = ++generation;
            self.ready(false);
            self.items(emptyItems());
            clearForm();
            self.error("");
            self.notice("");
            if (!self.canWrite()) {
                self.error(i18n.t("fansub.catalogLinks.denied"));
                self.busy(false);
                return Promise.resolve();
            }
            if (!/^[0123]$/.test(self.ownerScope()) || !guid.test(self.ownerId().trim())) {
                self.error(i18n.t("fansub.catalogLinks.invalidOwner"));
                self.busy(false);
                return Promise.resolve();
            }
            self.busy(true);
            return refresh(page, ticket, false).finally(function () {
                if (!disposed && ticket === generation) {
                    self.busy(false);
                }
            });
        };
        self.find = function () { return self.load(1, true); };
        self.select = function (item) {
            if (!self.ready() || !self.canLeave()) {
                return;
            }
            self.selected(item);
            self.kind(String(item.kind));
            self.label(item.label);
            self.url(item.url);
            self.error("");
            self.notice("");
        };
        self.newLink = function () {
            if (self.canLeave()) {
                clearForm();
                self.error("");
                self.notice("");
            }
        };
        self.toggleDeleted = function () {
            if (!self.canLeave()) {
                return Promise.resolve();
            }
            self.deleted(!self.deleted());
            return self.load(1);
        };
        function mutate(action, recoverConflict) {
            var ticket = generation;
            self.busy(true);
            self.error("");
            self.notice("");
            return action().then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(failure(response));
                    if (recoverConflict && (response.status === 409 || response.status === 404)) {
                        clearForm();
                        self.ready(false);
                        return refresh(self.items().page, ticket, true);
                    }
                    return;
                }
                clearForm();
                self.ready(false);
                self.notice(i18n.t("fansub.catalogLinks.saved"));
                return refresh(self.items().page, ticket, true);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.ready(false);
                    self.error(i18n.t("fansub.catalogLinks.error"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.busy(false);
                }
            });
        }
        self.save = function () {
            if (self.busy() || self.parentBusy() || !self.ready() || !self.canWrite() || self.deleted()) {
                return Promise.resolve();
            }
            var selected = self.selected();
            var draft = { ownerScope: Number(self.ownerScope()), ownerId: self.ownerId().trim(),
                kind: Number(self.kind()), label: self.label().trim(), url: self.url().trim() };
            if (!draft.label || !api.validUrl(draft.url) || (draft.kind !== 0 && draft.kind !== 1)) {
                self.error(i18n.t("fansub.catalogLinks.invalid"));
                return Promise.resolve();
            }
            if (selected) {
                draft.expectedVersion = selected.version;
            }
            return mutate(function () { return selected ? api.update(selected.id, draft) : api.create(draft); });
        };
        self.lifecycle = function (action) {
            var selected = self.selected();
            var keys = { "delete": "fansub.catalogLinks.confirmDelete", "restore": "fansub.catalogLinks.confirmRestore",
                "hard/delete": "fansub.catalogLinks.confirmHardDelete" };
            if (!selected || !keys[action] || self.busy() || self.parentBusy() || !self.ready() || !self.canWrite()
                || !Number.isSafeInteger(selected.version) || selected.version < 1
                || !Number.isSafeInteger(selected.lifecycleToken) || selected.lifecycleToken < 0
                || (action === "delete" ? !self.canDelete() || selected.isDeleted : !self.canRestore() || !selected.isDeleted)
                || !window.confirm(i18n.t(keys[action]))) {
                return Promise.resolve();
            }
            return mutate(function () {
                return api.lifecycle(selected.id, action, selected.version, selected.lifecycleToken);
            }, true);
        };
        var ownerScope = self.ownerScope.subscribe(reset);
        var owner = self.ownerId.subscribe(reset);
        var deleted = self.deleted.subscribe(reset);
        function resetAccess() {
            if (!self.canRestore()) {
                self.deleted(false);
            }
            reset();
        }
        var identity = session.generation.subscribe(resetAccess);
        var grants = session.grants.subscribe(resetAccess);
        var locale = contentLocale.current.subscribe(reset);
        var waitingForParent = self.parentBusy();
        var parentSubscription = self.parentBusy.subscribe(function (busy) {
            if (!busy && waitingForParent) {
                waitingForParent = false;
                self.load(1);
            }
        });
        self.dispose = function () {
            disposed = true;
            generation++;
            ownerScope.dispose();
            owner.dispose();
            deleted.dispose();
            identity.dispose();
            grants.dispose();
            locale.dispose();
            parentSubscription.dispose();
            unregisterGuard();
            self.canWrite.dispose();
            self.canDelete.dispose();
            self.canRestore.dispose();
            self.dirty.dispose();
        };
        if (!waitingForParent) {
            self.load(1);
        }
    }
    return { viewModel: CatalogLinksManager, template: template };
});
