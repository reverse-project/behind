define(["ko", "models/session", "models/i18n", "models/pager", "modules/operator/models/datarecords",
    "modules/operator/models/numbers", "modules/operator/models/entityform"], function (ko, session, i18n, createPager, api, numbers, createForm) {
    return function DataRecordsViewModel(editor) {
        var self = this, generation = 0, disposed = false, original = "", openedId = null, resetting = false;
        self.editor = editor;
        self.busy = ko.observable(false);
        self.message = ko.observable("");
        self.items = ko.observableArray([]);
        self.showDeleted = ko.observable(false);
        self.opened = ko.observable(false);
        self.recordVersion = ko.observable(null);
        self.recordModelVersion = ko.observable(null);
        self.history = ko.observableArray([]);
        self.selectedVersion = ko.observable(null);
        self.payload = ko.observable("{}");
        self.form = createForm(self.payload);
        self.pager = createPager(function () { return self.refresh(); });
        self.canEdit = ko.pureComputed(function () {
            return editor.canWrite() && editor.canRead() && !editor.isDirty() && !self.busy() &&
                self.opened() && (self.recordModelVersion() === null ||
                    String(self.recordModelVersion()) === String(editor.displayedVersion()));
        });
        self.schemaMismatch = ko.pureComputed(function () {
            return self.opened() && self.recordModelVersion() !== null &&
                String(self.recordModelVersion()) !== String(editor.displayedVersion());
        });
        self.optionLabel = editor.optionLabel;
        self.portLabel = editor.portLabel;
        self.choiceLabel = editor.choiceLabel;
        function changed() { return self.opened() && (self.payload() !== original || self.form.invalid()); }
        function confirmDiscard() { return !changed() || window.confirm(i18n.t("operator.confirm.discard")); }
        editor.recordsGuard = { changed: changed, confirm: function () { return !self.busy() && confirmDiscard(); } };
        var openedChange = self.opened.subscribe(function (opened) { editor.recordsEditing(opened); });
        function clear() {
            self.opened(false); openedId = null; original = ""; self.payload("{}");
            self.recordVersion(null); self.recordModelVersion(null); self.history([]); self.selectedVersion(null);
        }
        function reset() {
            generation++; self.busy(false); self.message(""); self.items([]); clear();
            resetting = true; self.showDeleted(false); resetting = false;
            self.pager.update({ page: 1, pageCount: 0, total: 0 });
        }
        function current(owner) { return !disposed && generation === owner && editor.canRead(); }
        function run(work, success) {
            if (self.busy() || !editor.canRead()) { return Promise.resolve(false); }
            var owner = generation;
            self.busy(true); self.message("");
            return Promise.resolve().then(function () { return work(owner); }).then(function (result) {
                if (!current(owner)) { return false; }
                if (!result.ok) { self.message(result.message); return false; }
                if (success) { success(result); }
                if (result.message) { self.message(result.message); }
                return true;
            }).catch(function () {
                if (current(owner)) { self.message(i18n.t("common.error.generic")); }
                return false;
            }).finally(function () { if (current(owner)) { self.busy(false); } });
        }
        function ports() {
            return editor.dataFields().map(function (field) {
                return { name: field.name(), type: field.type(), required: field.required() };
            });
        }
        function prepareForm(values) {
            self.payload(numbers.stringify(values));
            self.form.setCapability({ key: "", inputs: ports() });
        }
        self.refresh = function () {
            if (!editor.entityId()) { return Promise.resolve(false); }
            var retry = false;
            return run(function () { return api.list(editor.entityId(), self.pager.page(), self.showDeleted()); }, function (result) {
                var page = result.data.records;
                self.items(page.items);
                if (self.pager.isOutOfRange(page)) { self.pager.clampIfOutOfRange(page); retry = true; }
                else { self.pager.update(page); }
            }).then(function (loaded) { return retry ? self.refresh() : loaded; });
        };
        self.newRecord = function () {
            if (!editor.canWrite() || editor.isDirty() || self.busy() || !confirmDiscard()) { return; }
            clear(); prepareForm({});
            self.form.ports().forEach(function (port) { if (port.port.required) { port.add(); } });
            original = self.payload(); self.opened(true);
        };
        function setRecord(value, versions) {
            openedId = value.id; self.recordVersion(value.version); self.recordModelVersion(value.modelVersion);
            self.selectedVersion(String(value.version)); self.history(versions);
            prepareForm(value.values); original = self.payload(); self.opened(true);
        }
        self.open = function (item) {
            if (!confirmDiscard()) { return Promise.resolve(false); }
            return run(function (owner) {
                return api.history(editor.entityId(), item.id).then(function (history) {
                    if (!current(owner)) { return { ok: false }; }
                    if (!history.ok) { return history; }
                    return api.get(editor.entityId(), item.id, item.version).then(function (record) {
                        return record.ok ? { ok: true, data: { record: record.data, versions: history.data.versions } } : record;
                    });
                });
            }, function (result) { setRecord(result.data.record, result.data.versions); });
        };
        self.loadVersion = function () {
            if (!openedId || !self.selectedVersion() || !confirmDiscard()) { return Promise.resolve(false); }
            return run(function () { return api.get(editor.entityId(), openedId, self.selectedVersion()); }, function (result) {
                setRecord(result.data, self.history());
            });
        };
        self.save = function () {
            if (!self.canEdit() || self.form.invalid()) { return Promise.resolve(false); }
            var values;
            try {
                values = numbers.parse(self.payload());
                if (!values || Array.isArray(values) || typeof values !== "object") { throw new Error("invalid"); }
            } catch (_) { self.message(i18n.t("operator.entityManager.invalidJson")); return Promise.resolve(false); }
            return run(function () {
                return api.save(editor.entityId(), editor.displayedVersion(), values, self.recordVersion() || 0, openedId);
            }, function (result) {
                openedId = result.data.id; self.recordVersion(result.data.version);
                self.recordModelVersion(editor.displayedVersion()); self.selectedVersion(String(result.data.version));
                if (!self.history().some(function (item) { return String(item.version) === String(result.data.version); })) {
                    self.history.unshift({ id: result.data.id, version: result.data.version, modelVersion: editor.displayedVersion() });
                }
                original = self.payload();
                self.message(i18n.t(result.data.changed ? "operator.records.saved" : "operator.records.unchanged"));
            }).then(function (saved) {
                if (!saved) { return false; }
                var message = self.message();
                return self.refresh().then(function (refreshed) { if (refreshed) { self.message(message); } return refreshed; });
            });
        };
        self.cancel = function () { if (!self.busy() && confirmDiscard()) { clear(); } };
        function lifecycle(item, action, permission, prompt) {
            if (self.busy() || !permission() || !confirmDiscard() || !window.confirm(i18n.t(prompt))) {
                return Promise.resolve(false);
            }
            return run(function () { return action(editor.entityId(), item.id); }, function () { clear(); })
                .then(function (done) {
                    if (!done) { return false; }
                    var message = self.message();
                    return self.refresh().then(function (refreshed) { if (refreshed) { self.message(message); } return refreshed; });
                });
        }
        self.remove = function (item) { return lifecycle(item, api.remove, editor.canDelete, "operator.records.confirmDelete"); };
        self.restore = function (item) { return lifecycle(item, api.restore, editor.canManageDeleted, "operator.records.confirmRestore"); };
        self.hardDelete = function (item) { return lifecycle(item, api.hardDelete, editor.canManageDeleted, "operator.records.confirmHardDelete"); };
        var modelChange = editor.entityId.subscribe(function () { reset(); if (editor.entityId() && editor.canRead()) { self.refresh(); } });
        var sessionChange = session.generation.subscribe(function () { reset(); if (editor.entityId() && editor.canRead()) { self.refresh(); } });
        var readChange = editor.canRead.subscribe(function (allowed) { reset(); if (allowed && editor.entityId()) { self.refresh(); } });
        var deletedAccess = editor.canManageDeleted.subscribe(function (allowed) {
            if (!allowed && self.showDeleted()) { reset(); if (editor.canRead() && editor.entityId()) { self.refresh(); } }
        });
        var deletedChange = self.showDeleted.subscribe(function (value) {
            if (!resetting) {
                if (!confirmDiscard()) { resetting = true; self.showDeleted(!value); resetting = false; return; }
                self.pager.page(1); clear(); self.refresh();
            }
        });
        self.dispose = function () {
            disposed = true; reset();
            if (editor.recordsGuard && editor.recordsGuard.changed === changed) { editor.recordsGuard = null; }
            modelChange.dispose(); sessionChange.dispose(); readChange.dispose(); deletedAccess.dispose(); deletedChange.dispose(); openedChange.dispose();
            self.canEdit.dispose(); self.schemaMismatch.dispose(); self.form.dispose();
        };
        self.refresh();
    };
});
