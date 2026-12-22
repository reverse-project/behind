define(["ko", "models/session", "models/contentlocale", "modules/fansub/models/catalogmanager", "modules/fansub/models/unitmanager",
    "text!modules/fansub/components/unitmanager.html"],
function (ko, session, contentLocale, CatalogManager, api, template) {
    function UnitManager(params) {
        var self = this;
        var propertyId = params.propertyId;
        var workId = params.workId;
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        var appliedUnitGroup = null;
        var appliedFiller = null;
        this.unitGroupFilter = ko.observable(null);
        this.unitFillerFilter = ko.observable(null);
        this.backUrl = "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId) + "/works";
        CatalogManager(this, {
            journey: true,
            useSavedResult: true,
            hasDescription: false,
            invalidMessage: "fansub.units.invalid",
            initialize: function (self) { self.position = ko.observable("0"); self.isFiller = ko.observable(false); },
            clear: function (self) { self.position("0"); self.isFiller(false); },
            unchanged: function (self, item) {
                return self.position() === (item ? String(item.position) : "0")
                    && self.isFiller() === !!(item && item.isFiller);
            },
            select: function (self, item) { self.position(String(item.position)); self.isFiller(!!item.isFiller); },
            loadError: function () { return guid.test(propertyId) && guid.test(workId) ? null : "fansub.units.invalidWork"; },
            addFields: function (self, draft) {
                var position = self.position();
                if (!/^\d+$/.test(position) || Number(position) > 2147483647) { return false; }
                draft.position = Number(position);
                if (self.workKind() === 1) { draft.isFiller = self.isFiller(); }
                return true;
            },
            list: function (page, search) { return api.list(workId, page, search, appliedUnitGroup, appliedFiller); },
            create: function (draft) { return api.create(workId, draft); },
            update: function (id, draft) { return api.update(workId, id, draft); }
        });
        this.canUpload = ko.pureComputed(function () {
            return session.hasGrant("FanSubTranslationManagement.Write");
        });
        var groupGeneration = 0;
        var appliedGroupSearch = "";
        var disposed = false;
        var groupChildGuard = null;
        function emptyGroups() { return { items: [], page: 1, pageCount: 0, total: 0 }; }
        this.workKind = ko.observable(null);
        this.groups = ko.observable(emptyGroups());
        this.groupSearch = ko.observable("");
        this.groupsBusy = ko.observable(false);
        this.groupParentBusy = ko.pureComputed(function () { return self.groupsBusy() || self.busy(); });
        this.registerGroupChildGuard = function (guard) {
            groupChildGuard = guard;
            return function () { if (groupChildGuard === guard) { groupChildGuard = null; } };
        };
        this.groupsReady = ko.observable(false);
        this.groupsError = ko.observable("");
        this.groupsNotice = ko.observable("");
        this.groupFormOpen = ko.observable(false);
        this.selectedGroup = ko.observable(null);
        this.groupName = ko.observable("");
        this.groupPosition = ko.observable("0");
        this.groupTotalUnits = ko.observable("");
        this.groupCoverFile = ko.observable(null);
        this.chosenGroupId = ko.observable("");
        this.chosenGroupName = ko.observable("");
        this.groupAvailable = ko.pureComputed(function () { return self.workKind() === 0 || self.workKind() === 1 || self.workKind() === 4 || self.workKind() === 5; });
        this.groupDirty = ko.pureComputed(function () {
            var group = self.selectedGroup();
            return self.groupFormOpen() && (self.groupName() !== (group ? group.name : "")
                || self.groupPosition() !== (group ? String(group.position) : "0")
                || self.groupTotalUnits() !== (group && group.totalUnits != null ? String(group.totalUnits) : ""));
        });
        this.groupAssignmentDirty = ko.pureComputed(function () {
            var unit = self.selected();
            return !!unit && (self.chosenGroupId() || null) !== (unit.groupId || null);
        });
        function clearGroupForm() {
            self.groupFormOpen(false);
            self.selectedGroup(null);
            self.groupName("");
            self.groupPosition("0");
            self.groupTotalUnits("");
            self.groupCoverFile(null);
        }
        function mayDiscardGroup() {
            return (!groupChildGuard || groupChildGuard())
                && (!(self.groupDirty() || self.groupCoverFile()) || window.confirm(self.t("fansub.properties.confirmDiscard")));
        }
        function mayDiscardPending() {
            return (!groupChildGuard || groupChildGuard())
                && (!(self.groupDirty() || self.groupAssignmentDirty() || self.groupCoverFile())
                    || window.confirm(self.t("fansub.properties.confirmDiscard")));
        }
        function invalidateGroups() {
            groupGeneration++;
            self.workKind(null);
            self.groups(emptyGroups());
            self.groupsBusy(false);
            self.groupsReady(false);
            self.groupsError("");
            self.groupsNotice("");
            self.chosenGroupId("");
            self.chosenGroupName("");
            appliedUnitGroup = null;
            self.unitGroupFilter(null);
            appliedFiller = null;
            self.unitFillerFilter(null);
            clearGroupForm();
        }
        function groupFailure(response) {
            return self.t(response.status === 409
                ? response.data && response.data.reason === "version-conflict" ? "fansub.properties.conflict" : "fansub.properties.rejected"
                : response.status === 403 ? "fansub.properties.denied"
                    : response.status === 400 ? "fansub.units.invalid" : "fansub.properties.error");
        }
        function refreshGroups(page, ticket, afterMutation) {
            return Promise.resolve().then(function () { return api.listGroups(workId, page, appliedGroupSearch); }).then(function (response) {
                if (disposed || ticket !== groupGeneration) { return; }
                if (response.stale || !response.ok) {
                    self.groupsReady(false);
                    self.groups(emptyGroups());
                    self.groupsError(afterMutation ? self.t("fansub.properties.refreshFailed")
                        : response.stale ? self.t("fansub.properties.error") : groupFailure(response));
                    return;
                }
                self.workKind(response.data.workKind);
                self.groups(response.data.items);
                self.groupsReady(true);
            }).catch(function () {
                if (!disposed && ticket === groupGeneration) {
                    self.groupsReady(false);
                    self.groups(emptyGroups());
                    self.groupsError(self.t(afterMutation ? "fansub.properties.refreshFailed" : "fansub.properties.error"));
                }
            });
        }
        this.loadGroups = function (page, applySearch) {
            if (self.groupsBusy() || self.busy() || !mayDiscardGroup()) { return Promise.resolve(); }
            if (applySearch) { appliedGroupSearch = self.groupSearch().trim(); }
            var ticket = ++groupGeneration;
            clearGroupForm();
            self.groupsReady(false);
            self.groups(emptyGroups());
            self.groupsError("");
            self.groupsNotice("");
            if (!self.canWrite() || !guid.test(propertyId) || !guid.test(workId)) {
                self.groupsError(self.t(!self.canWrite() ? "fansub.properties.denied" : "fansub.units.invalidWork"));
                return Promise.resolve();
            }
            self.groupsBusy(true);
            return refreshGroups(page, ticket, false).finally(function () {
                if (!disposed && ticket === groupGeneration) { self.groupsBusy(false); }
            });
        };
        this.findGroups = function () { return self.loadGroups(1, true); };
        this.newGroup = function () {
            if (self.groupsBusy() || self.busy() || !self.groupsReady() || !self.groupAvailable() || !mayDiscardGroup()) { return; }
            clearGroupForm();
            self.groupFormOpen(true);
            self.groupsError("");
            self.groupsNotice("");
        };
        this.editGroup = function (group) {
            if (self.groupsBusy() || self.busy() || !self.groupsReady() || !self.groupAvailable() || !mayDiscardGroup()) { return; }
            self.selectedGroup(group);
            self.groupName(group.name);
            self.groupPosition(String(group.position));
            self.groupTotalUnits(group.totalUnits == null ? "" : String(group.totalUnits));
            self.groupCoverFile(null);
            self.groupFormOpen(true);
            self.groupsError("");
            self.groupsNotice("");
        };
        this.saveGroup = function () {
            if (self.groupsBusy() || self.busy() || !self.groupsReady() || !self.groupAvailable()
                || !self.canWrite() || !self.groupFormOpen() || self.groupCoverFile()
                || (groupChildGuard && !groupChildGuard())) { return Promise.resolve(); }
            var group = self.selectedGroup();
            var name = self.groupName().trim();
            var position = self.groupPosition();
            var total = self.groupTotalUnits();
            if (!name || name.length > 200 || !/^\d+$/.test(position) || Number(position) > 2147483647
                || (total !== "" && (!/^\d+$/.test(total) || Number(total) > 2147483647))) {
                self.groupsError(self.t("fansub.units.invalid"));
                return Promise.resolve();
            }
            var draft = { name: name, position: Number(position), totalUnits: total === "" ? null : Number(total) };
            if (group) { draft.expectedVersion = group.version; }
            var ticket = groupGeneration;
            var page = self.groups().page;
            self.groupsBusy(true);
            self.groupsError("");
            self.groupsNotice("");
            return Promise.resolve().then(function () {
                return group ? api.updateGroup(workId, group.id, draft) : api.createGroup(workId, draft);
            }).then(function (response) {
                if (disposed || ticket !== groupGeneration) { return; }
                if (response.stale || !response.ok) {
                    if (response.stale || response.status === 0 || response.status >= 500) {
                        self.groupsReady(false);
                        self.groupsError(self.t("fansub.properties.uncertain"));
                    } else {
                        if (response.status === 409 || response.status === 403 || response.status === 404) { self.groupsReady(false); }
                        self.groupsError(groupFailure(response));
                    }
                    return;
                }
                if (group) {
                    self.items().items.forEach(function (item) { if (item.groupId === group.id) { item.groupName = name; } });
                    if (self.selected() && self.selected().groupId === group.id) { self.selected().groupName = name; }
                    if (self.chosenGroupId() === group.id) { self.chosenGroupName(name); }
                    if (appliedUnitGroup && appliedUnitGroup.id === group.id) {
                        appliedUnitGroup = { id: group.id, name: name };
                        self.unitGroupFilter(appliedUnitGroup);
                    }
                    self.items.valueHasMutated();
                }
                clearGroupForm();
                self.groupsReady(false);
                self.groupsNotice(self.t("fansub.properties.saved"));
                return refreshGroups(page, ticket, true);
            }).catch(function () {
                if (!disposed && ticket === groupGeneration) {
                    self.groupsReady(false);
                    self.groupsError(self.t("fansub.properties.uncertain"));
                }
            }).finally(function () {
                if (!disposed && ticket === groupGeneration) { self.groupsBusy(false); }
            });
        };
        this.selectGroupCover = function (_, event) {
            var input = event.target;
            self.groupCoverFile(input.files && input.files.length ? input.files[0] : null);
            input.value = "";
        };
        this.clearGroupCover = function () { self.groupCoverFile(null); };
        function changeGroupCover(upload) {
            var group = self.selectedGroup();
            if (!group || self.groupsBusy() || self.busy() || !self.groupsReady() || !self.canWrite()
                || self.groupDirty() || (groupChildGuard && !groupChildGuard())
                || (upload ? !self.groupCoverFile() : !!self.groupCoverFile() || !group.coverImageUrl)) {
                return Promise.resolve();
            }
            if (!upload && !window.confirm(self.t("fansub.covers.removeConfirm"))) { return Promise.resolve(); }
            var ticket = groupGeneration;
            var page = self.groups().page;
            var file = self.groupCoverFile();
            self.groupsBusy(true);
            self.groupsError("");
            self.groupsNotice("");
            return Promise.resolve().then(function () {
                return upload ? api.uploadGroupCover(workId, group.id, group.version, file)
                    : api.removeGroupCover(workId, group.id, group.version);
            }).then(function (response) {
                if (disposed || ticket !== groupGeneration) { return; }
                if (response.stale || !response.ok) {
                    if (response.stale || response.status === 0 || response.status >= 500) {
                        self.groupsReady(false);
                        self.groupsError(self.t("fansub.properties.uncertain"));
                    } else {
                        if (response.status === 409 || response.status === 403 || response.status === 404) { self.groupsReady(false); }
                        self.groupsError(response.status === 413 ? self.t("fansub.covers.tooLarge")
                            : response.status === 415 ? self.t("fansub.covers.unsupported") : groupFailure(response));
                    }
                    return;
                }
                self.groupCoverFile(null);
                self.groupsReady(false);
                return refreshGroups(page, ticket, true).then(function () {
                    if (disposed || ticket !== groupGeneration || !self.groupsReady()) { return; }
                    var refreshed = self.groups().items.find(function (item) { return item.id === group.id; });
                    if (refreshed) { self.selectedGroup(refreshed); }
                    else { clearGroupForm(); }
                    self.groupsNotice(self.t("fansub.properties.saved"));
                });
            }).catch(function () {
                if (!disposed && ticket === groupGeneration) {
                    self.groupsReady(false);
                    self.groupsError(self.t("fansub.properties.uncertain"));
                }
            }).finally(function () {
                if (!disposed && ticket === groupGeneration) { self.groupsBusy(false); }
            });
        }
        this.uploadGroupCover = function () { return changeGroupCover(true); };
        this.removeGroupCover = function () { return changeGroupCover(false); };
        this.chooseGroup = function (group) {
            self.chosenGroupId(group ? group.id : "");
            self.chosenGroupName(group ? group.name : "");
        };
        this.assignGroup = function () {
            if (self.groupsBusy() || !self.groupsReady() || !self.groupAvailable() || self.groupDirty() || !self.canProceed()) {
                return Promise.resolve();
            }
            var unit = self.selected();
            var groupId = self.chosenGroupId() || null;
            var draft = { name: unit.name, position: unit.position, groupId: groupId,
                groupName: groupId ? self.chosenGroupName() : null };
            return self.runMutation(function () {
                return api.assignGroup(workId, unit.id, { expectedVersion: unit.version, groupId: groupId });
            }, null, unit.id, unit.name, draft, unit);
        };
        var selection = this.selected.subscribe(function (unit) {
            self.chosenGroupId(unit && unit.groupId || "");
            self.chosenGroupName(unit && unit.groupName || "");
        });
        var identity = session.generation.subscribe(invalidateGroups);
        var grants = session.grants.subscribe(invalidateGroups);
        var locale = contentLocale.current.subscribe(invalidateGroups);
        ["findWith", "go", "select", "newItem", "save"].forEach(function (name) {
            var action = self[name];
            self[name] = function () {
                if (self.groupsBusy() || !mayDiscardPending()) { return Promise.resolve(); }
                clearGroupForm();
                return action.apply(self, arguments);
            };
        });
        this.filterUnits = function (group) {
            return self.findWith(function () {
                appliedUnitGroup = group ? { id: group.id || null, name: group.name || "" } : null;
                self.unitGroupFilter(appliedUnitGroup);
            });
        };
        this.filterFiller = function (value) {
            return self.findWith(function () {
                appliedFiller = value;
                self.unitFillerFilter(value);
            });
        };
        var canLeave = this.canLeave;
        this.canLeave = function () { return !self.groupsBusy() && mayDiscardPending() && canLeave(); };
        var dispose = this.dispose;
        var canUpload = this.canUpload;
        this.dispose = function () {
            disposed = true;
            groupGeneration++;
            selection.dispose(); identity.dispose(); grants.dispose(); locale.dispose();
            self.groupAssignmentDirty.dispose(); self.groupDirty.dispose(); self.groupAvailable.dispose();
            self.groupParentBusy.dispose(); canUpload.dispose(); dispose();
        };
        this.newUnit = this.newItem;
        if (guid.test(propertyId) && guid.test(workId) && this.canWrite()) {
            var ticket = ++groupGeneration;
            this.groupsBusy(true);
            refreshGroups(1, ticket, false).finally(function () {
                if (!disposed && ticket === groupGeneration) { self.groupsBusy(false); }
            });
        }
    }
    return { viewModel: UnitManager, template: template };
});
