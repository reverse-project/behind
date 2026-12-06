define(["ko", "models/session", "models/i18n", "models/pager", "modules/operator/models/entities",
    "modules/operator/models/numbers", "modules/operator/models/operator", "modules/operator/models/entityform"],
    function (ko, session, i18n, createPager, api, numbers, operatorApi, createEntityForm) {
    function uuid() {
        var bytes = new Uint8Array(16);
        window.crypto.getRandomValues(bytes);
        bytes[6] = (bytes[6] & 15) | 64;
        bytes[8] = (bytes[8] & 63) | 128;
        var hex = Array.from(bytes, function (byte) { return byte.toString(16).padStart(2, "0"); }).join("");
        return hex.slice(0, 8) + "-" + hex.slice(8, 12) + "-" + hex.slice(12, 16) + "-" + hex.slice(16, 20) + "-" + hex.slice(20);
    }

    return function EntityViewModel(options) {
        options = options || {};
        var self = this;
        var generation = 0;
        var disposed = false;
        var resetting = false;
        var original = "";
        var originalRevision = ko.observable(0);
        var openedId = null;
        var originalCapability = null;
        var draftChanged = null;
        self.isSignedIn = session.isSignedIn;
        self.canRead = ko.pureComputed(function () { return session.hasGrant("Operator.Read"); });
        self.canWrite = ko.pureComputed(function () { return session.hasGrant("Operator.Write"); });
        self.canDelete = ko.pureComputed(function () { return session.hasGrant("Operator.Delete"); });
        self.canManageDeleted = ko.pureComputed(function () { return session.hasGrant("RawDatabase.Manage"); });
        self.isDenied = ko.pureComputed(function () { return session.isSignedIn() && session.grants() !== null && !self.canRead(); });
        self.busy = ko.observable(false);
        self.message = ko.observable("");
        self.previewFailed = ko.observable(false);
        self.items = ko.observableArray([]);
        self.showDeleted = ko.observable(false);
        self.opened = ko.observable(false);
        self.isDraft = ko.observable(false);
        self.entityId = ko.observable(null);
        self.recordsGuard = null;
        self.recordsEditing = ko.observable(false);
        self.name = ko.observable("");
        self.kind = ko.observable("node");
        self.capabilityKey = ko.observable("");
        self.capabilityVersion = ko.observable("1.0.0");
        self.dataType = ko.observable("text");
        self.required = ko.observable(false);
        self.triggerKind = ko.observable("manual");
        self.payload = ko.observable("{}");
        self.dataFields = ko.observableArray([]);
        function dataField(field) {
            var result = { name: ko.observable(field.name), type: ko.observable(field.type),
                required: ko.observable(field.required), identifier: ko.observable(field.identifier) };
            result.identifier.subscribe(function (selected) { if (selected) { result.required(true); } });
            return result;
        }
        self.addDataField = function () {
            self.dataFields.push(dataField({ name: "", type: "text", required: false, identifier: false }));
        };
        self.removeDataField = function (field) { self.dataFields.remove(field); };
        function dataFieldValues() {
            return self.dataFields().map(function (field) {
                return { name: field.name(), type: field.type(), required: field.required(), identifier: field.identifier() };
            });
        }
        self.form = createEntityForm(self.payload);
        self.capabilities = ko.observableArray([]);
        self.capabilityOptions = ko.pureComputed(function () {
            var options = self.capabilities().map(function (item) {
                return { value: JSON.stringify([item.key, item.version]),
                    label: i18n.tOr(item.nameKey, item.key) + " (" + i18n.tOr("operator.option." + item.kind, item.kind) + ", " + item.version + ")" };
            });
            var key = self.capabilityKey();
            var value = JSON.stringify([key, self.capabilityVersion()]);
            if (key && !options.some(function (item) { return item.value === value; })) {
                options.unshift({ value: value, label: key + " (" + self.capabilityVersion() + " — " +
                    i18n.tOr("operator.entityManager.capabilityUnavailable", "Unavailable or unauthorized") + ")" });
            }
            return options;
        });
        self.selectedCapability = ko.pureComputed({
            read: function () { return self.capabilityKey() ? JSON.stringify([self.capabilityKey(), self.capabilityVersion()]) : undefined; },
            write: function (value) {
                if (!value) { self.capabilityKey(""); return; }
                var pair = JSON.parse(value);
                self.capabilityKey(pair[0]); self.capabilityVersion(pair[1]);
            }
        });
        var currentCapability = ko.pureComputed(function () {
            var key = self.capabilityKey(), version = self.capabilityVersion();
            return self.capabilities().find(function (item) { return item.key === key && item.version === version; }) || null;
        });
        var capabilityChange = currentCapability.subscribe(function (capability) { self.form.setCapability(capability); });
        var loadingDocument = false;
        var kindChange = self.kind.subscribe(function (kind) {
            if (!loadingDocument) {
                self.payload(kind === "fixture" ? '{"kind":"text","value":""}' : "{}");
                if (kind === "dataModel") {
                    self.dataFields([dataField({ name: "id", type: "text", required: true, identifier: true })]);
                }
            }
        });
        self.latestVersion = ko.observable(0);
        self.displayedVersion = ko.observable(null);
        self.activeVersion = ko.observable(null);
        self.selectedVersion = ko.observable(null);
        self.versions = ko.observableArray([]);
        self.kinds = ["node", "fixture", "port", "trigger", "dataModel"];
        self.dataTypes = ["text", "textList", "secret", "number", "boolean", "date", "time", "dateTime", "list", "object"];
        self.triggerKinds = ["manual", "applicationEvent", "schedule", "kubernetes", "dockerCompose", "podmanCompose"];
        self.kindLabel = function (value) { return i18n.t("operator.entityManager.kind." + value); };
        self.optionLabel = function (value) { return i18n.tOr("operator.option." + value, value); };
        self.fieldLabel = function (value) { return i18n.tOr("operator.field." + value, value); };
        self.portLabel = function (value) { return i18n.tOr("operator.port." + value, value); };
        self.choiceLabel = function (value) { return i18n.tOr("operator.choice." + value, value); };
        self.payloadLabel = ko.pureComputed(function () {
            return i18n.t("operator.entityManager.payload." + self.kind());
        });
        self.pager = createPager(function () { return self.refresh(); });
        self.canEdit = ko.pureComputed(function () {
            return self.opened() && self.canRead() && self.canWrite() && !self.busy() &&
                !self.recordsEditing() &&
                (self.displayedVersion() === null || String(self.displayedVersion()) === String(self.latestVersion()));
        });
        function state() {
            return JSON.stringify([self.name(), self.kind(), self.capabilityKey(), self.capabilityVersion(),
                self.dataType(), self.required(), self.triggerKind(), self.payload(), self.kind() === "node" && self.form.invalid(),
                self.kind() === "dataModel" ? dataFieldValues() : null]);
        }
        function changed() { originalRevision(); return self.opened() && state() !== original; }
        self.isDirty = ko.pureComputed(changed);
        function confirmDiscard() {
            return (!changed() || window.confirm(i18n.t("operator.confirm.discard"))) &&
                (!self.recordsGuard || self.recordsGuard.confirm());
        }
        self.leave = function () { return !self.busy() && confirmDiscard(); };
        function beforeUnload(event) {
            if (changed() || self.recordsGuard && self.recordsGuard.changed()) { event.preventDefault(); event.returnValue = ""; }
        }
        window.addEventListener("beforeunload", beforeUnload);
        function current(owner) { return !disposed && owner === generation && self.canRead(); }
        function clear() {
            self.opened(false);
            openedId = null;
            draftChanged = null;
            self.isDraft(false);
            self.entityId(null);
            originalCapability = null;
            original = "";
            self.versions([]);
            self.activeVersion(null);
            self.displayedVersion(null);
            self.selectedVersion(null);
            self.latestVersion(0);
        }
        self.resetInline = function () {
            generation++;
            self.busy(false);
            self.message("");
            self.previewFailed(false);
            clear();
        };
        self.prepareSwitch = function () {
            if ((self.busy() && self.opened()) || !confirmDiscard()) { return false; }
            self.resetInline();
            return true;
        };
        function run(work, success) {
            if (self.busy() || !self.canRead()) { return Promise.resolve(false); }
            var owner = generation;
            self.busy(true);
            self.message("");
            return Promise.resolve().then(work).then(function (result) {
                if (!current(owner)) { return false; }
                if (!result.ok) { self.message(result.message); return false; }
                if (success) { success(result); }
                if (result.message) { self.message(result.message); }
                return true;
            }).catch(function () {
                if (current(owner)) { self.message(i18n.t("common.error.generic")); }
                return false;
            }).finally(function () {
                if (current(owner)) { self.busy(false); }
            });
        }
        function setDocument(document, latest) {
            openedId = document.id.key;
            self.entityId(openedId);
            self.name(document.name);
            loadingDocument = true;
            self.kind(document.definition.definitionType);
            self.capabilityKey(document.definition.capability ? document.definition.capability.key : "");
            self.capabilityVersion(document.definition.capability ? document.definition.capability.version : "1.0.0");
            originalCapability = String(latest) !== "0" && document.definition.capability
                ? JSON.stringify([document.definition.capability.key, document.definition.capability.version]) : null;
            self.dataType(document.definition.type || "text");
            self.required(document.definition.required || false);
            self.triggerKind(document.definition.kind || "manual");
            self.dataFields(document.definition.definitionType === "dataModel"
                ? document.definition.fields.map(dataField) : []);
            self.payload(numbers.stringify(document.definition.definitionType === "node" ? document.definition.configuration :
                document.definition.definitionType === "fixture" ? document.definition.value :
                    document.definition.definitionType === "trigger" ? document.definition.parameters : {}));
            loadingDocument = false;
            self.latestVersion(latest);
            self.displayedVersion(String(latest) === "0" ? null : document.id.version);
            self.selectedVersion(self.displayedVersion() === null ? null : String(self.displayedVersion()));
            self.opened(true);
            original = state();
            originalRevision(originalRevision() + 1);
        }
        function history(value) {
            self.latestVersion(value.latestVersion);
            self.activeVersion(value.activeVersion);
            self.versions(value.versions);
        }
        function document() {
            var definition;
            var payload = self.kind() === "port" ? null : numbers.parse(self.payload());
            if (self.kind() === "node") {
                definition = { definitionType: "node", capability: { key: self.capabilityKey(), version: self.capabilityVersion() }, configuration: payload };
            } else if (self.kind() === "fixture") {
                definition = { definitionType: "fixture", value: payload };
            } else if (self.kind() === "port") {
                definition = { definitionType: "port", type: self.dataType(), required: self.required() };
            } else if (self.kind() === "trigger") {
                definition = { definitionType: "trigger", kind: self.triggerKind(), parameters: payload };
            } else {
                definition = { definitionType: "dataModel", fields: dataFieldValues() };
            }
            return { schemaVersion: "1.0.0", id: { key: openedId, version: numbers.next(self.latestVersion()) },
                name: self.name(), definition: definition };
        }
        self.refresh = function () {
            var retry = false;
            return run(function () { return api.list({ page: self.pager.page(), deleted: self.showDeleted() }); }, function (result) {
                var page = result.data.entities;
                self.items(page.items);
                if (self.pager.isOutOfRange(page)) { self.pager.clampIfOutOfRange(page); retry = true; }
                else { self.pager.update(page); }
            }).then(function (loaded) { return retry ? self.refresh() : loaded; });
        };
        self.newEntity = function () {
            if (!self.canWrite() || self.busy() || !confirmDiscard()) { return; }
            clear();
            setDocument({ id: { key: uuid(), version: 1 }, name: "", definition: {
                definitionType: "node", capability: { key: "", version: "1.0.0" }, configuration: {}
            } }, 0);
        };
        self.edit = function (item) {
            if (!confirmDiscard()) { return Promise.resolve(false); }
            return run(function () {
                return api.history(item.id).then(function (result) {
                    if (!result.ok) { return result; }
                    return api.version(item.id, result.data.latestVersion).then(function (revision) {
                        return revision.ok ? { ok: true, data: { history: result.data, document: revision.data } } : revision;
                    });
                });
            }, function (result) {
                history(result.data.history);
                setDocument(result.data.document, result.data.history.latestVersion);
            });
        };
        self.editDraft = function (value, changed) {
            setDocument(value, 0);
            draftChanged = changed;
            self.isDraft(true);
        };
        self.loadVersion = function () {
            if (!openedId || self.selectedVersion() === null || !confirmDiscard()) { return Promise.resolve(false); }
            return run(function () { return api.version(openedId, self.selectedVersion()); }, function (result) {
                setDocument(result.data, self.latestVersion());
            });
        };
        function updateActivePreview() {
            if (!options.onActiveChanged) { return Promise.resolve(true); }
            var owner = generation;
            return run(function () { return api.version(openedId, self.activeVersion()); }, function (result) {
                options.onActiveChanged(result.data);
            }).then(function (updated) {
                if (current(owner) && self.opened()) { self.previewFailed(!updated); }
                return updated;
            });
        }
        self.retryActivePreview = function () {
            if (!self.busy() && self.opened()) { return updateActivePreview(); }
            return Promise.resolve(false);
        };
        self.activateVersion = function () {
            if (!self.canWrite() || !openedId || self.displayedVersion() === null || changed() ||
                String(self.selectedVersion()) !== String(self.displayedVersion()) ||
                String(self.activeVersion()) === String(self.displayedVersion()) ||
                !window.confirm(i18n.t("operator.entityManager.confirmActivate", [String(self.displayedVersion())]))) {
                return Promise.resolve(false);
            }
            return run(function () { return api.activate(openedId, self.displayedVersion()); }, function () {
                self.activeVersion(self.displayedVersion());
            }).then(function (activated) { return activated ? updateActivePreview() : false; });
        };
        function prepareDocument() {
            if (!self.canEdit()) { return null; }
            if (self.kind() === "node" && !currentCapability() && self.selectedCapability() !== originalCapability) {
                self.message(i18n.tOr("operator.entityManager.capabilityUnavailable", "Unavailable or unauthorized"));
                return null;
            }
            if (self.kind() === "dataModel") {
                var fields = dataFieldValues();
                if (!fields.length || !fields.some(function (field) { return field.identifier; }) ||
                    fields.some(function (field) { return !field.name.trim() || field.identifier && !field.required; }) ||
                    new Set(fields.map(function (field) { return field.name; })).size !== fields.length) {
                    self.message(i18n.t("operator.entityManager.invalidDataFields"));
                    return null;
                }
            }
            var value;
            try {
                if (self.kind() === "node" && self.form.invalid()) { throw new Error("invalid-number"); }
                value = document();
            }
            catch (error) { self.message(i18n.t("operator.entityManager.invalidJson")); return null; }
            return value;
        }
        self.commitDraft = function () {
            if (!draftChanged || !changed()) { return true; }
            var value = prepareDocument();
            if (!value) { return false; }
            draftChanged(value);
            setDocument(value, 0);
            return true;
        };
        self.save = function () {
            if (draftChanged) {
                return Promise.resolve(self.commitDraft());
            }
            var value = prepareDocument();
            if (!value) { return Promise.resolve(false); }
            return run(function () { return api.save(value, self.latestVersion()); }, function () {
                setDocument(value, value.id.version);
            }).then(function (saved) {
                if (!saved) { return false; }
                return run(function () { return api.history(openedId); }, function (result) { history(result.data); })
                    .then(function (loaded) {
                        if (!loaded) { return false; }
                        return updateActivePreview().then(function (updated) {
                            return updated && !options.inline ? self.refresh() : updated;
                        });
                    });
            });
        };
        self.cancel = function () { if (!self.busy() && confirmDiscard()) { clear(); } };
        function lifecycle(item, action, confirm, permitted) {
            if (self.busy() || !permitted() || !confirmDiscard() ||
                !window.confirm(i18n.t(confirm, [item.name]))) {
                return Promise.resolve(false);
            }
            return run(function () { return action(item.id); }, function () {
                if (openedId === item.id) { clear(); }
            }).then(function (saved) {
                if (!saved) { return false; }
                var message = self.message();
                return self.refresh().then(function (refreshed) {
                    if (refreshed) { self.message(message); }
                    return refreshed;
                });
            });
        }
        self.remove = function (item) { return lifecycle(item, api.remove, "operator.entityManager.confirmDelete", self.canDelete); };
        self.restore = function (item) { return lifecycle(item, api.restore, "operator.entityManager.confirmRestore", self.canManageDeleted); };
        self.hardDelete = function (item) { return lifecycle(item, api.hardDelete, "operator.entityManager.confirmHardDelete", self.canManageDeleted); };
        self.activate = function () {
            var retry = false;
            return run(function () {
                return Promise.all([api.list({ page: self.pager.page(), deleted: self.showDeleted() }), operatorApi.capabilities()])
                    .then(function (results) {
                        return !results[0].ok ? results[0] : !results[1].ok ? results[1] :
                            { ok: true, data: { page: results[0].data.entities, capabilities: results[1].data } };
                    });
            }, function (result) {
                var page = result.data.page;
                self.capabilities(result.data.capabilities);
                self.items(page.items);
                if (self.pager.isOutOfRange(page)) { self.pager.clampIfOutOfRange(page); retry = true; }
                else { self.pager.update(page); }
            }).then(function (loaded) { return retry ? self.refresh() : loaded; });
        };
        function reset() {
            generation++;
            self.busy(false);
            self.items([]);
            self.capabilities([]);
            self.message("");
            self.pager.page(1);
            resetting = true;
            self.showDeleted(false);
            resetting = false;
            clear();
        }
        var sessionChange = session.generation.subscribe(function () { reset(); if (!options.inline && self.canRead()) { self.activate(); } });
        var readChange = self.canRead.subscribe(function (allowed) { reset(); if (!options.inline && allowed) { self.activate(); } });
        var deletedAccessChange = self.canManageDeleted.subscribe(function (allowed) {
            if (!allowed && self.showDeleted()) { reset(); if (!options.inline && self.canRead()) { self.activate(); } }
        });
        var deletedChange = self.showDeleted.subscribe(function () {
            if (!resetting) { self.pager.page(1); self.refresh(); }
        });
        self.dispose = function () {
            disposed = true;
            reset();
            sessionChange.dispose();
            readChange.dispose();
            deletedAccessChange.dispose();
            deletedChange.dispose();
            kindChange.dispose();
            capabilityChange.dispose();
            currentCapability.dispose();
            self.selectedCapability.dispose();
            self.capabilityOptions.dispose();
            self.form.dispose();
            self.canEdit.dispose();
            self.isDirty.dispose();
            self.payloadLabel.dispose();
            window.removeEventListener("beforeunload", beforeUnload);
        };
    };
});
