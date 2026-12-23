define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/relationshipmanager",
    "text!modules/fansub/components/relationshipmanager.html"],
function (ko, i18n, session, contentLocale, api, template) {
    function RelationshipManager(params) {
        var self = this;
        var propertyId = params.propertyId;
        var workId = params.workId;
        self.workId = workId;
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        var generation = 0;
        var disposed = false;
        var appliedSearch = "";
        var appliedRelationshipSearch = "";
        var appliedRelationshipKind = "";
        function emptyPage() { return { items: [], page: 1, pageCount: 0, total: 0 }; }
        self.t = i18n.t;
        self.propertyName = params.propertyName || "";
        self.workName = params.workName || "";
        self.backUrl = "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId) + "/works"
            + (self.propertyName ? "?propertyName=" + encodeURIComponent(self.propertyName) : "");
        self.items = ko.observable(emptyPage());
        self.choices = ko.observable(emptyPage());
        self.sourceName = ko.observable("");
        self.showDeleted = ko.observable(false);
        self.lifecycleEnabled = true;
        self.search = ko.observable("");
        self.relationshipSearch = ko.observable("");
        self.relationshipKind = ko.observable("");
        self.searched = ko.observable(false);
        self.selected = ko.observable(null);
        self.target = ko.observable(null);
        self.kind = ko.observable("0");
        self.busy = ko.observable(false);
        self.ready = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.canWrite = ko.pureComputed(function () { return session.hasGrant("FanSubCatalogManagement.Write"); });
        self.canDelete = ko.pureComputed(function () { return session.hasGrant("FanSubCatalogManagement.Delete"); });
        self.canRestore = ko.pureComputed(function () { return session.hasGrant("RawDatabase.Manage"); });
        self.kindLabel = function (kind) {
            var keys = ["adaptation", "prequel", "sequel", "spinOff", "sourceWork", "related"];
            return keys[kind] ? i18n.t("fansub.relationships." + keys[kind]) : String(kind);
        };
        function clearForm() { self.selected(null); self.target(null); self.kind("0"); }
        function mayDiscard() {
            var selected = self.selected();
            return (selected ? self.kind() === String(selected.kind) : !self.target() && self.kind() === "0")
                || window.confirm(i18n.t("fansub.properties.confirmDiscard"));
        }
        function reset() {
            generation++;
            self.busy(false);
            self.ready(false);
            self.items(emptyPage());
            self.choices(emptyPage());
            self.sourceName("");
            self.searched(false);
            self.error("");
            self.notice("");
            clearForm();
        }
        function failure(response) {
            return i18n.t(response.status === 409 ? response.data && response.data.reason === "version-conflict"
                ? "fansub.properties.conflict" : "fansub.properties.rejected"
                : response.status === 403 ? "fansub.properties.denied"
                    : response.status === 400 ? "fansub.relationships.invalid" : "fansub.properties.error");
        }
        function refresh(page, ticket, afterMutation) {
            return api.list(workId, page, appliedRelationshipSearch, appliedRelationshipKind, self.showDeleted()).then(function (response) {
                if (disposed || ticket !== generation) { return; }
                if (response.stale) {
                    if (afterMutation) {
                        self.ready(false);
                        self.error(i18n.t("fansub.properties.refreshFailed"));
                    }
                    return;
                }
                if (!response.ok) {
                    self.ready(false);
                    self.items(emptyPage());
                    self.notice("");
                    self.error(afterMutation ? i18n.t("fansub.properties.refreshFailed") : failure(response));
                    return;
                }
                var resultItems = response.data && response.data.items;
                if (!resultItems || !Array.isArray(resultItems.items)
                    || resultItems.items.some(function (item) {
                        return !item || item.isDeleted !== self.showDeleted()
                            || !Number.isSafeInteger(item.version) || item.version < 1
                            || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0;
                    })) {
                    throw new Error("Invalid relationship management list response.");
                }
                self.items(resultItems);
                var match = resultItems.items.find(function (item) {
                    return item.sourceWorkId.toLowerCase() === workId.toLowerCase()
                        || item.targetWorkId.toLowerCase() === workId.toLowerCase();
                });
                if (match) {
                    self.sourceName(match.sourceWorkId.toLowerCase() === workId.toLowerCase()
                        ? match.sourceWorkName : match.targetWorkName);
                }
                self.ready(true);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.ready(false);
                    self.items(emptyPage());
                    self.notice("");
                    self.error(i18n.t(afterMutation ? "fansub.properties.refreshFailed" : "fansub.properties.error"));
                }
            });
        }
        function load(page) {
            var ticket = ++generation;
            self.ready(false);
            self.items(emptyPage());
            self.choices(emptyPage());
            self.sourceName("");
            self.searched(false);
            clearForm();
            self.error("");
            self.notice("");
            if (!self.canWrite() || !guid.test(propertyId) || !guid.test(workId)) {
                self.busy(false);
                self.error(i18n.t(!self.canWrite() ? "fansub.properties.denied" : "fansub.units.invalidWork"));
                return Promise.resolve();
            }
            self.busy(true);
            return refresh(page, ticket, false).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        }
        self.reload = function () {
            if (self.busy() || !mayDiscard()) { return Promise.resolve(); }
            return load(1);
        };
        self.toggleDeleted = function () {
            if (self.busy() || !self.canRestore() || !mayDiscard()) { return Promise.resolve(); }
            self.showDeleted(!self.showDeleted());
            return load(1);
        };
        self.findRelationships = function () {
            if (self.busy() || !mayDiscard()) { return Promise.resolve(); }
            appliedRelationshipSearch = self.relationshipSearch().trim();
            appliedRelationshipKind = self.relationshipKind();
            return load(1);
        };
        self.go = function (page) {
            if (self.busy() || !mayDiscard()) { return Promise.resolve(); }
            return load(page);
        };
        self.canLeave = function () { return !self.busy() && mayDiscard(); };
        self.select = function (item) {
            if (self.busy() || !self.ready() || self.showDeleted() || !mayDiscard()) { return; }
            self.selected(item);
            self.target(null);
            self.kind(String(item.kind));
            self.error("");
            self.notice("");
        };
        self.newRelationship = function () {
            if (self.busy() || self.showDeleted() || !mayDiscard()) { return; }
            clearForm();
            self.error("");
            self.notice("");
        };
        self.findTargets = function (page, newSearch) {
            if (self.busy() || !self.ready() || self.showDeleted() || !self.canWrite() || self.selected()) {
                return Promise.resolve();
            }
            if (newSearch) { appliedSearch = self.search().trim(); }
            var ticket = generation;
            self.busy(true);
            self.choices(emptyPage());
            self.searched(false);
            self.error("");
            return api.works(page, appliedSearch).then(function (response) {
                if (disposed || ticket !== generation || response.stale) { return; }
                if (!response.ok) { self.error(failure(response)); return; }
                var results = response.data.items;
                var source = results.items.find(function (item) { return item.id.toLowerCase() === workId.toLowerCase(); });
                if (source) { self.sourceName(source.name); }
                self.choices({
                    items: results.items.filter(function (item) { return item.id.toLowerCase() !== workId.toLowerCase(); }),
                    page: results.page, pageCount: results.pageCount, total: results.total
                });
                self.searched(true);
            }).catch(function () {
                if (!disposed && ticket === generation) { self.error(i18n.t("fansub.properties.error")); }
            }).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        };
        self.chooseTarget = function (item) {
            if (self.busy() || !self.ready() || self.selected() || item.id.toLowerCase() === workId.toLowerCase()) { return; }
            self.target(item);
            self.error("");
            self.notice("");
        };
        self.save = function () {
            if (self.busy() || !self.ready() || self.showDeleted() || !self.canWrite()) { return Promise.resolve(); }
            var selected = self.selected();
            var target = self.target();
            if (!/^[0-5]$/.test(self.kind()) || (!selected && (!target || target.id.toLowerCase() === workId.toLowerCase()))) {
                self.error(i18n.t("fansub.relationships.invalid"));
                return Promise.resolve();
            }
            var draft = { kind: Number(self.kind()) };
            if (selected) { draft.expectedVersion = selected.version; }
            var ticket = generation;
            self.busy(true);
            self.error("");
            self.notice("");
            return (selected
                ? api.update(selected.sourceWorkId, selected.targetWorkId, selected.id, draft)
                : api.create(workId, target.id, draft)).then(function (response) {
                if (disposed || ticket !== generation || response.stale) { return; }
                if (!response.ok) {
                    if (response.status === 0 || response.status >= 500) {
                        self.ready(false);
                        self.error(i18n.t("fansub.properties.uncertain"));
                    } else {
                        self.error(failure(response));
                    }
                    return;
                }
                clearForm();
                self.choices(emptyPage());
                self.ready(false);
                self.notice(i18n.t("fansub.properties.saved"));
                return refresh(self.items().page, ticket, true);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.ready(false);
                    self.error(i18n.t("fansub.properties.uncertain"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        };
        self.lifecycle = function (item, action) {
            var isDelete = action === "delete";
            var isRestore = action === "restore";
            var isHardDelete = action === "hard/delete";
            var confirmationKey = isDelete ? "fansub.properties.confirmDelete"
                : isRestore ? "fansub.properties.confirmRestore"
                    : isHardDelete ? "fansub.properties.confirmHardDelete" : null;
            if (!self.lifecycleEnabled || !item || !confirmationKey || self.busy() || !self.ready()
                || !self.canWrite() || (isDelete && (!self.canDelete() || self.showDeleted() || item.isDeleted))
                || ((isRestore || isHardDelete) && (!self.canRestore() || !self.showDeleted() || !item.isDeleted))
                || !Number.isSafeInteger(item.version) || item.version < 1
                || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0
                || !mayDiscard() || !window.confirm(i18n.t(confirmationKey))) {
                return Promise.resolve();
            }
            var ticket = generation;
            var page = self.items().page;
            self.busy(true);
            self.error("");
            self.notice("");
            return Promise.resolve().then(function () {
                return api.lifecycle(item.id, action, item.version, item.lifecycleToken);
            }).then(function (response) {
                if (disposed || ticket !== generation || response.stale) { return; }
                if (!response.ok) {
                    var message = response.status === 409
                        ? isHardDelete ? "fansub.properties.lifecycleRejected" : "fansub.properties.lifecycleConflict"
                        : response.status === 403 ? "fansub.properties.denied"
                            : response.status === 404 ? "fansub.properties.lifecycleMissing"
                                : response.status === 0 || response.status >= 500
                                    ? "fansub.properties.lifecycleUncertain"
                                    : "fansub.properties.lifecycleError";
                    self.error(i18n.t(message));
                    if (response.status === 409 || response.status === 404) { clearForm(); }
                    self.ready(false);
                    return refresh(page, ticket, true);
                }
                clearForm();
                self.choices(emptyPage());
                self.ready(false);
                self.notice(i18n.t("fansub.properties.lifecycleSaved"));
                return refresh(page, ticket, true);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.ready(false);
                    self.error(i18n.t("fansub.properties.lifecycleUncertain"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        };
        function resetAccess() {
            if (!self.canRestore()) { self.showDeleted(false); }
            reset();
        }
        var identity = session.generation.subscribe(reset);
        var grants = session.grants.subscribe(resetAccess);
        var locale = contentLocale.current.subscribe(reset);
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose(); grants.dispose(); locale.dispose();
            self.canWrite.dispose();
            self.canDelete.dispose();
            self.canRestore.dispose();
        };
        load(1);
    }
    return { viewModel: RelationshipManager, template: template };
});
