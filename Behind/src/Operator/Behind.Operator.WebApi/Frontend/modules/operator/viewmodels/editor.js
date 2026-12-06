define(["ko", "models/session", "models/i18n", "models/pager", "modules/operator/models/operator",
    "modules/operator/models/graphform", "modules/operator/models/numbers", "modules/operator/models/entities",
    "modules/operator/models/graphmap", "modules/operator/models/canvas", "modules/operator/viewmodels/entities",
    "modules/operator/viewmodels/reports"], function (ko, session, i18n, createPager, api, graphform, numbers, entityApi, graphmap, canvas, EntityViewModel, ReportsViewModel) {
    function copy(value) {
        return numbers.parse(numbers.stringify(value));
    }

    function stable(value) {
        if (Array.isArray(value)) {
            return "[" + value.map(stable).join(",") + "]";
        }
        if (numbers.isRaw(value)) {
            return value.text;
        }
        if (value && typeof value === "object") {
            return "{" + Object.keys(value).sort().map(function (key) {
                return JSON.stringify(key) + ":" + stable(value[key]);
            }).join(",") + "}";
        }
        return JSON.stringify(value);
    }

    return function OperatorEditorViewModel() {
        var self = this;
        var ticket = 0;
        var disposed = false;
        var original = "";
        var children = [];
        var openedId = null;
        var inlineEntityId = null;
        var secretFileTicket = 0;
        var drafts = new Map();
        var resetting = false;

        self.isSignedIn = session.isSignedIn;
        self.canRead = ko.pureComputed(function () { return session.hasGrant("Operator.Read"); });
        self.canWrite = ko.pureComputed(function () { return session.hasGrant("Operator.Write"); });
        self.canDelete = ko.pureComputed(function () { return session.hasGrant("Operator.Delete"); });
        self.canRevealSecret = ko.pureComputed(function () {
            return self.canRead() && session.hasGrant("OperatorFixtureSecrets.Read");
        });
        self.canManageDeleted = ko.pureComputed(function () { return session.hasGrant("RawDatabase.Manage"); });
        self.isDenied = ko.pureComputed(function () {
            return session.isSignedIn() && session.grants() !== null && !self.canRead();
        });
        self.busy = ko.observable(false);
        self.message = ko.observable("");
        self.errors = ko.observableArray([]);
        self.items = ko.observableArray([]);
        self.showDeleted = ko.observable(false);
        self.form = ko.observable(null);
        self.expectedVersion = ko.observable(0);
        self.graphVersions = ko.observableArray([]);
        self.activeVersion = ko.observable(null);
        self.displayedVersion = ko.observable(null);
        self.selectedVersion = ko.observable(null);
        self.capabilities = ko.observableArray([]);
        self.connections = ko.observableArray([]);
        self.secrets = ko.observableArray([]);
        self.secretName = ko.observable("");
        self.secretValue = ko.observable("");
        self.secretKind = ko.observable("secret");
        self.secretGenerate = ko.observable(false);
        self.secretPassphrase = ko.observable("");
        self.secretOwnerSearch = ko.observable("");
        self.secretOwnerChoices = ko.observableArray([]);
        self.secretOwner = ko.observable();
        self.secretOwners = ko.observableArray([]);
        self.editingSecret = ko.observable(null);
        self.secretToRead = ko.observable();
        self.revealedSecret = ko.observable(null);
        self.selectedSecret = ko.pureComputed(function () {
            return self.secrets().find(function (secret) { return secret.id === self.secretToRead(); }) || null;
        });
        var secretSelectionChange = self.secretToRead.subscribe(function () { self.revealedSecret(null); });
        self.connectionEditing = ko.observable(false);
        self.connectionType = ko.observable("");
        self.connectionId = ko.observable(null);
        self.connectionName = ko.observable("");
        self.connectionAccount = ko.observable("");
        self.connectionUser = ko.observable("");
        self.connectionWarehouse = ko.observable("");
        self.connectionDatabase = ko.observable("");
        self.connectionSchema = ko.observable("");
        self.connectionRole = ko.observable("");
        self.connectionAuthentication = ko.observable("PersonalAccessToken");
        self.connectionSecretId = ko.observable();
        self.connectionPassphraseSecretId = ko.observable();
        self.connectionAuthentications = ["PersonalAccessToken", "Password", "OAuth", "KeyPair", "ExternalBrowser"];
        self.canSaveConnection = ko.pureComputed(function () {
            return self.canWrite() && !self.busy() && self.connectionEditing() && self.connectionType() === "snowflake"
                && !!self.connectionName().trim() && !!self.connectionAccount().trim()
                && !!self.connectionUser().trim() && !!self.connectionRole().trim()
                && (self.connectionAuthentication() === "ExternalBrowser" || !!self.connectionSecretId());
        });
        self.reusableEntities = ko.observableArray([]);
        self.showDeletedDatasets = ko.observable(false);
        self.deletedDatasets = ko.observableArray([]);
        self.entityEditor = new EntityViewModel({
            inline: true,
            onActiveChanged: function (document) {
                self.reusableEntities(self.reusableEntities().map(function (item) {
                    return item.id.key === document.id.key ? document : item;
                }));
                var selected = self.selectedEntity();
                if (selected && selected.entity && selected.entity.id.key === document.id.key) {
                    self.selectedEntity(selection(selected.kind, selected.field));
                }
            }
        });
        var capabilitiesChange = self.capabilities.subscribe(function (capabilities) {
            self.entityEditor.capabilities(capabilities);
        });
        self.unavailableChildren = ko.observableArray([]);
        self.selectedEntity = ko.observable(null);
        self.paletteSearch = ko.observable("");
        self.editorTab = ko.observable("canvas");
        self.workspaceTab = ko.observable("graphs");
        self.managedEntities = ko.observable(null);
        self.managedReports = ko.observable(null);
        function secretManagementActive() {
            return self.workspaceTab() === "secrets" ||
                (self.workspaceTab() === "graphs" && self.hasForm() && self.editorTab() === "secrets");
        }
        function clearSensitiveSecretInput() {
            secretFileTicket++;
            self.secretValue("");
            self.secretPassphrase("");
            self.revealedSecret(null);
        }
        self.selectEditorTab = function (tab) {
            if (self.busy() || self.editorTab() === tab ||
                (["connections", "secrets"].includes(tab) && !self.canWrite())) { return; }
            if (secretManagementActive()) { clearSensitiveSecretInput(); }
            self.editorTab(tab);
        };
        self.openEditorConnections = function () { self.selectEditorTab("connections"); };
        self.openSecrets = function () {
            if (self.workspaceTab() === "graphs" && self.hasForm()) { self.selectEditorTab("secrets"); }
            else { self.selectWorkspace("secrets"); }
        };
        self.selectWorkspace = function (tab) {
            if (self.busy() || self.workspaceTab() === tab) { return; }
            if (secretManagementActive()) { clearSensitiveSecretInput(); }
            if (tab === "entities" && !self.managedEntities()) {
                var entities = new EntityViewModel();
                self.managedEntities(entities);
                entities.activate();
            }
            if (tab === "reports" && !self.managedReports()) {
                var reports = new ReportsViewModel();
                self.managedReports(reports);
                reports.activate();
            } else if (tab === "reports") {
                self.managedReports().refresh();
            }
            if (tab === "graphs") { self.activate(); }
            self.workspaceTab(tab);
        };
        self.executionInputs = ko.observable(null);
        self.executionResult = ko.observable(null);
        var selectedNameSubscription = null;
        var selectedChange = self.selectedEntity.subscribe(function (selected) {
            if (selectedNameSubscription) { selectedNameSubscription.dispose(); selectedNameSubscription = null; }
            if (!selected || (selected.kind !== "inputs" && selected.kind !== "outputs")) { return; }
            var name = graphform.child(selected.field, "name").value;
            var previous = name();
            selectedNameSubscription = name.subscribe(function (value) {
                if (self.form()) {
                    graphform.renamePosition(self.form(), selected.kind + ":" + previous, selected.kind + ":" + value);
                }
                previous = value;
            });
        });
        self.pager = createPager(function () { return self.refresh(); });
        self.hasForm = ko.pureComputed(function () { return self.form() !== null; });
        self.graphName = ko.pureComputed({
            read: function () { return self.form() ? graphform.child(self.form(), "name").value() : ""; },
            write: function (value) {
                if (self.canEdit()) { graphform.child(self.form(), "name").value(value); }
            }
        });
        self.canEdit = ko.pureComputed(function () {
            return self.hasForm() && self.canRead() && self.canWrite() && !self.busy();
        });
        self.hasMessage = ko.pureComputed(function () { return !!self.message(); });
        self.fieldLabel = function (name) {
            return name ? i18n.tOr("operator.field." + name, name) : i18n.t("operator.field.value");
        };
        self.optionLabel = function (name) { return i18n.tOr("operator.option." + name, name); };
        self.choiceLabel = function (name) { return i18n.tOr("operator.choice." + name, name); };
        self.portLabel = function (name) { return i18n.tOr("operator.port." + name, name); };
        self.sourceCaption = function () { return i18n.t("operator.node.chooseSource"); };
        self.nodeValuesLabel = function () { return i18n.t("operator.node.values"); };
        self.localSettingsLabel = function () { return i18n.t("operator.map.localSettings"); };
        self.capabilityLabel = function (capability) {
            return i18n.tOr(capability.nameKey, capability.key);
        };
        self.stageLabel = function (stage) {
            return i18n.tOr("operator.stage." + stage, stage || "");
        };
        self.category = function (kind, capabilityKey) {
            return canvas.category(kind, capabilityKey);
        };
        self.entityCategory = function (kind, item) {
            return canvas.category(kind, item.definition.capability && item.definition.capability.key);
        };
        function matchesPalette(text) {
            return text.toLocaleLowerCase().includes(self.paletteSearch().trim().toLocaleLowerCase());
        }
        self.paletteEntities = ko.pureComputed(function () {
            return ["nodes", "fixtures", "inputs", "outputs", "triggers"].map(function (kind) {
                var type = { nodes: "node", fixtures: "fixture", inputs: "port", outputs: "port", triggers: "trigger" }[kind];
                return { kind: kind, items: self.reusableEntities().filter(function (item) {
                    return item.definition.definitionType === type && matchesPalette(item.name);
                }) };
            }).filter(function (group) { return group.items.length; });
        });
        self.paletteDatasets = ko.pureComputed(function () {
            return self.reusableEntities().filter(function (item) {
                return item.definition.definitionType === "dataModel" && matchesPalette(item.name);
            });
        });
        self.paletteCapabilities = ko.pureComputed(function () {
            var groups = [];
            self.capabilities().forEach(function (capability) {
                var key = capability.key.replace(/\.execution$/, "");
                var suffix = capability.key.endsWith(".execution") ? ".execution" : "";
                var replacement = /^operator\.transform\.(validate|parse|minify|beautify)-json$/.test(key)
                    || key === "operator.transform.validate-json-schema" ? "operator.transform.json"
                    : /^operator\.transform\.(validate|parse|minify|beautify)-xml$/.test(key)
                        || key === "operator.transform.validate-xml-dtd"
                        || key === "operator.transform.validate-xml-standalone-dtd"
                        || key === "operator.transform.validate-xml-schema" ? "operator.transform.xml"
                        : /^operator\.transform\.compress-(zip|tar|gzip|tar-gz|xz|tar-xz)$/.test(key) ? "operator.transform.compression"
                        : /^operator\.transform\.decompress-(zip|tar|gzip|tar-gz|xz|tar-xz)$/.test(key) ? "operator.transform.decompression"
                        : null;
                if (replacement && self.capabilities().some(function (item) { return item.key === replacement + suffix; })) { return; }
                var category = canvas.category("nodes", capability.key);
                if (!matchesPalette(self.capabilityLabel(capability) + " " + capability.key + " " +
                    category.label + " " + self.stageLabel(capability.stage))) { return; }
                var group = groups.find(function (item) { return item.category.name === category.name; });
                if (!group) {
                    group = { category: category, items: [] };
                    groups.push(group);
                }
                group.items.push(capability);
            });
            return groups.sort(function (left, right) { return left.category.order - right.category.order; });
        });
        self.httpUnavailable = ko.pureComputed(function () {
            return !self.capabilities().some(function (capability) { return capability.key === "operator.http.request"; });
        });
        function graphForDisplay() {
            if (!self.form()) {
                return null;
            }
            try {
                return graphmap.project(self.form().read(), self.reusableEntities());
            } catch (error) {
                if (error.message !== "invalid-map-key" && error.message !== "invalid-number") {
                    throw error;
                }
                return null;
            }
        }
        function capabilityOf(node) {
            return self.capabilities().find(function (capability) {
                return capability.key === node.capability.key && capability.version === node.capability.version;
            });
        }
        self.canvasGraph = ko.pureComputed(graphForDisplay);
        self.missingEntities = ko.pureComputed(function () {
            if (!self.form()) {
                return [];
            }
            try {
                return graphmap.missing(self.form().read(), self.reusableEntities());
            } catch (error) {
                if (error.message !== "invalid-map-key" && error.message !== "invalid-number") {
                    throw error;
                }
                return [];
            }
        });
        function selection(kind, field) {
            var reference = graphform.child(field, "entityId");
            var entity = reference && self.reusableEntities().find(function (item) { return item.id.key === reference.read(); });
            var operation = kind === "nodes" && graphform.child(field, "datasetOperation");
            var capability = kind === "nodes" && entity && entity.definition.definitionType === "node"
                ? capabilityOf({ capability: entity.definition.capability })
                : operation && entity && entity.definition.definitionType === "dataModel"
                    ? graphmap.datasetCapability(entity, operation.read()) : null;
            var node = capability ? graphform.nodeEditor(field, capability) : null;
            if (node) {
                var targetId = graphform.child(field, "id").read();
                node.ports.forEach(function (port) {
                    if (capability.key === "operator.query.snowflake" && port.port.name === "connection") {
                        port.connections = self.connections;
                    }
                    port.sourceChoice = ko.observable();
                    port.sources = ko.pureComputed(function () {
                        var graph = canvas.describe(self.canvasGraph(), self.capabilities(), self.childGraph);
                        var target = "nodes:" + targetId;
                        var sources = graph.nodes.flatMap(function (source) {
                            if (canvas.cyclic(graph, source.key, target)) { return []; }
                            return source.outputs.filter(function (output) { return output.type && output.type === port.port.type; })
                                .map(function (output) {
                                    return { label: source.label + " / " + output.name, value: JSON.stringify(output.binding),
                                        binding: output.binding, id: source.id };
                                });
                        });
                        var counts = new Map();
                        sources.forEach(function (source) { counts.set(source.label, (counts.get(source.label) || 0) + 1); });
                        return sources.map(function (source) {
                            if (counts.get(source.label) > 1) {
                                source.label += " (" + source.id + ")";
                            }
                            return source;
                        });
                    });
                    port.canConnect = ko.pureComputed(function () {
                        return self.canEdit() && port.sources().some(function (source) { return source.value === port.sourceChoice(); });
                    });
                    port.connectSource = function () {
                        var source = port.sources().find(function (item) { return item.value === port.sourceChoice(); });
                        if (!source || !self.canEdit()) { return; }
                        if (port.binding() && !window.confirm(i18n.t("operator.confirm.replaceBinding", [port.port.name]))) { return; }
                        graphform.setInput(field, port.port.name, source.binding);
                        port.sourceChoice(undefined);
                    };
                    port.bindingLabel = ko.pureComputed(function () {
                        var binding = port.binding();
                        if (!binding || port.literal()) { return ""; }
                        var value = stable(binding.read());
                        var source = port.sources().find(function (item) { return stable(item.binding) === value; });
                        return source ? source.label : i18n.t("operator.node.bound");
                    });
                });
            }
            return { kind: kind, field: field, entity: entity, node: node };
        }
        self.selectionHeader = ko.pureComputed(function () {
            var selected = self.selectedEntity();
            if (!selected) { return null; }
            var entity = selected.entity, definition = entity && entity.definition;
            var category = definition && definition.definitionType === "dataModel" ? canvas.category("datasets")
                : canvas.category(selected.kind, definition && definition.capability && definition.capability.key);
            var name = selected.kind === "graph" ? self.graphName() : entity ? entity.name
                : (graphform.child(selected.field, "name") || { read: function () { return ""; } }).read();
            var operation = selected.kind === "nodes" && graphform.child(selected.field, "datasetOperation");
            var subtitle = operation ? category.label + " · " + i18n.t("operator.dataset." + operation.read())
                : selected.kind === "graph" ? self.fieldLabel("graph") : category.label;
            return { category: category, title: name || self.fieldLabel(selected.kind), subtitle: subtitle };
        });
        function switchEntity(id) {
            if (inlineEntityId === id) { return true; }
            if (!self.entityEditor.commitDraft()) { return false; }
            if (!self.entityEditor.prepareSwitch()) { return false; }
            inlineEntityId = id;
            if (id && drafts.has(id)) {
                self.entityEditor.editDraft(drafts.get(id), function (document) {
                    drafts.set(id, document);
                    self.reusableEntities(self.reusableEntities().map(function (item) {
                        return item.id.key === id ? document : item;
                    }));
                    var selected = self.selectedEntity();
                    if (selected && selected.entity && selected.entity.id.key === id) {
                        self.selectedEntity(selection(selected.kind, selected.field));
                    }
                });
            } else if (id) { self.entityEditor.edit({ id: id }); }
            return true;
        }
        self.retryEntity = function () {
            if (inlineEntityId && !self.entityEditor.busy()) {
                if (drafts.has(inlineEntityId)) { return; }
                self.entityEditor.edit({ id: inlineEntityId });
            }
        };
        self.closeSelection = function () {
            if (switchEntity(null)) { self.selectedEntity(null); }
        };
        self.childGraph = function (id) {
            return children.find(function (child) {
                return child.id.key === id.key && String(child.id.version) === String(id.version);
            });
        };
        self.selectEntity = function (kind, id) {
            if (!self.form()) { return false; }
            if (kind === "graph") {
                if (!switchEntity(null)) { return false; }
                self.selectedEntity(selection(kind, self.form()));
                return true;
            }
            var collection = graphform.child(self.form(), kind);
            var selected = collection && collection.children().find(function (item) {
                var identity = graphform.child(item, kind === "inputs" || kind === "outputs" ? "name" : "id");
                return identity && identity.read() === id;
            });
            var next = selected ? selection(kind, selected) : null;
            if (!switchEntity(next && next.entity ? next.entity.id.key : null)) { return false; }
            self.selectedEntity(next);
            return true;
        };
        self.entityGroups = ko.pureComputed(function () {
            var graph = self.canvasGraph();
            if (!graph) { return []; }
            return ["nodes", "fixtures", "inputs", "outputs", "subgraphs", "triggers"].map(function (kind) {
                return { kind: kind, items: graph[kind].map(function (item) {
                    return { id: kind === "inputs" || kind === "outputs" ? item.name : item.id,
                        name: item.name || item.kind || item.id };
                }) };
            });
        });
        self.addCanvasItem = function (kind, entityId, position, initialValue) {
            if (!self.canEdit()) {
                return;
            }
            var entity = self.reusableEntities().find(function (item) { return item.id.key === entityId; });
            var expected = { nodes: "node", fixtures: "fixture", inputs: "port", outputs: "port", triggers: "trigger" }[kind];
            if (!entity || entity.definition.definitionType !== expected) {
                return;
            }
            if (!switchEntity(entity.id.key)) { return; }
            var item;
            if (kind === "nodes") {
                item = graphform.newNode(entityId);
                if (entity.definition.definitionType === "node"
                    && entity.definition.capability.key === "operator.query.snowflake") {
                    item.inputs.connection = { kind: "literal", value: { kind: "text", value: "" } };
                    item.inputs.sql = { kind: "literal", value: { kind: "text", value: "" } };
                }
            } else if (kind === "fixtures" || kind === "triggers") {
                item = { id: graphform.uuid(), entityId: entityId };
            } else {
                var existing = graphform.child(self.form(), kind).children().map(function (entry) {
                    return graphform.child(entry, "name").read();
                });
                var name = entity.name, index = 2;
                while (existing.includes(name)) {
                    name = entity.name + " " + index++;
                }
                item = { entityId: entityId, name: name };
                if (kind === "outputs") {
                    item.value = initialValue || { kind: "graphInput", port: name };
                }
            }
            graphform.child(self.form(), kind).append(item);
            var id = item.id || item.name;
            self.selectEntity(kind, id);
            if (position) {
                self.positionEntity(kind + ":" + id, position);
            }
        };
        self.addDataset = function (entity, operation) {
            if (!self.canEdit() || !entity || entity.definition.definitionType !== "dataModel"
                || !["read", "write"].includes(operation)) { return; }
            if (inlineEntityId === entity.id.key && !self.entityEditor.commitDraft()) { return; }
            if (!switchEntity(entity.id.key)) { return; }
            var item = graphform.newNode(entity.id.key);
            item.datasetOperation = operation;
            graphform.child(self.form(), "nodes").append(item);
            self.selectEntity("nodes", item.id);
        };
        function removePlacements(entityId) {
            if (!self.form()) { return; }
            var nodes = graphform.child(self.form(), "nodes");
            nodes.children().filter(function (field) {
                return graphform.child(field, "entityId").read() === entityId;
            }).forEach(function (field) {
                graphform.removePosition(self.form(), "nodes:" + graphform.child(field, "id").read());
                nodes.remove(field);
            });
            var selected = self.selectedEntity();
            if (selected && selected.entity && selected.entity.id.key === entityId) { self.selectedEntity(null); }
        }
        self.canDeleteDataset = function (entity) {
            return drafts.has(entity.id.key) ? self.canEdit() : self.canDelete() && !self.busy();
        };
        self.deleteDataset = function (entity) {
            if (!entity || !self.canDeleteDataset(entity) ||
                !window.confirm(i18n.t("operator.dataset.confirmDelete", [entity.name]))) { return Promise.resolve(); }
            if (inlineEntityId === entity.id.key && !switchEntity(null)) { return Promise.resolve(); }
            var key = entity.id.key;
            var forget = function () {
                removePlacements(key);
                drafts.delete(key);
                self.reusableEntities.remove(function (item) { return item.id.key === key; });
            };
            if (drafts.has(key)) { forget(); return Promise.resolve(); }
            return run(function () { return entityApi.remove(key); }, function (result) {
                forget();
                self.message(result.message);
                if (self.showDeletedDatasets()) { return loadDeletedDatasets(); }
            });
        };
        self.restoreDataset = function (item) {
            if (!item || !self.canManageDeleted()) { return Promise.resolve(); }
            return run(function () {
                return entityApi.restore(item.id).then(function (restored) {
                    if (!restored.ok) { return restored; }
                    return entityApi.history(item.id).then(function (history) {
                        return history.ok ? entityApi.version(item.id, history.data.activeVersion).then(function (version) {
                            if (version.ok) { version.message = restored.message; }
                            return version;
                        }) : history;
                    });
                });
            }, function (result) {
                self.deletedDatasets.remove(item);
                self.reusableEntities.push(result.data);
                self.message(result.message);
            });
        };
        async function deletedDataModels() {
            var items = [], page = 1, pageCount;
            do {
                var result = await entityApi.list({ page: page, deleted: true });
                if (!result.ok) { return result; }
                items.push.apply(items, result.data.entities.items.filter(function (item) {
                    return item.definitionType === "dataModel";
                }));
                pageCount = result.data.entities.pageCount;
                page++;
            } while (page <= pageCount);
            return { ok: true, data: items };
        }
        function loadDeletedDatasets() {
            var owner = ticket;
            return deletedDataModels().then(function (result) {
                if (!current(owner) || !self.showDeletedDatasets()) { return; }
                if (result.ok) { self.deletedDatasets(result.data); } else { self.message(result.message); }
            }).catch(function (error) {
                if (current(owner)) { self.message(i18n.t("common.error.generic")); console.error(error); }
            });
        }
        self.dragPalette = function (kind, key, event) {
            event.dataTransfer.setData("application/operator-item", JSON.stringify({ kind: kind, key: key }));
            event.dataTransfer.effectAllowed = "copy";
            return true;
        };
        self.removeEntity = function () {
            var selected = self.selectedEntity();
            if (!self.canEdit() || !selected || selected.kind === "graph" ||
                !window.confirm(i18n.t("operator.canvas.confirmRemove"))) { return; }
            if (!switchEntity(null)) { return; }
            var identity = graphform.child(selected.field,
                selected.kind === "inputs" || selected.kind === "outputs" ? "name" : "id");
            if (identity) { graphform.removePosition(self.form(), selected.kind + ":" + identity.read()); }
            graphform.child(self.form(), selected.kind).remove(selected.field);
            self.selectedEntity(null);
        };
        self.positionEntity = function (key, position) {
            if (self.canEdit()) { graphform.setPosition(self.form(), key, position); }
        };
        self.bindCanvas = function (source, target) {
            if (!self.canEdit()) { return; }
            var list = graphform.child(self.form(), target.kind);
            var item = list.children().find(function (field) {
                return graphform.child(field, target.kind === "outputs" ? "name" : "id").read() === target.id;
            });
            if (!item) { return; }
            if (target.kind === "outputs") {
                graphform.setField(item, "value", source.binding);
            } else {
                graphform.setInput(item, target.port, source.binding);
            }
        };
        self.disconnectCanvas = function (target) {
            if (!self.canEdit() || target.kind === "outputs") { return; }
            var list = graphform.child(self.form(), target.kind);
            var item = list.children().find(function (field) { return graphform.child(field, "id").read() === target.id; });
            if (!item) { return; }
            var inputs = graphform.child(item, "inputs");
            var entry = inputs.children().find(function (field) { return field.mapKey() === target.port; });
            if (entry) { inputs.remove(entry); }
        };
        function current(owner) {
            return !disposed && owner === ticket && self.canRead();
        }

        function clear() {
            if (secretManagementActive()) { clearSensitiveSecretInput(); }
            self.editorTab("canvas");
            self.entityEditor.resetInline();
            discardDrafts();
            inlineEntityId = null;
            self.form(null);
            self.selectedEntity(null);
            self.executionInputs(null);
            self.executionResult(null);
            self.expectedVersion(0);
            self.graphVersions([]);
            self.activeVersion(null);
            self.displayedVersion(null);
            self.selectedVersion(null);
            self.errors([]);
            children = [];
            self.unavailableChildren([]);
            openedId = null;
            original = "";
        }

        function hasChanges() {
            if (!self.form()) {
                return false;
            }
            try {
                return stable(self.form().read()) !== original;
            } catch (error) {
                if (error.message === "invalid-map-key" || error.message === "invalid-number") {
                    return true;
                }
                throw error;
            }
        }

        var editState = ko.pureComputed(function () {
            if (!self.form()) {
                return "";
            }
            try {
                return stable(self.form().read());
            } catch (error) {
                if (error.message === "invalid-map-key" || error.message === "invalid-number") {
                    return "invalid";
                }
                throw error;
            }
        });
        self.canRun = ko.pureComputed(function () {
            return self.canEdit() && self.missingEntities().length === 0 &&
                self.displayedVersion() !== null && editState() === original;
        });
        self.canActivateVersion = ko.pureComputed(function () {
            return self.canEdit() && self.displayedVersion() !== null && editState() === original &&
                String(self.selectedVersion()) === String(self.displayedVersion()) &&
                String(self.activeVersion()) !== String(self.displayedVersion());
        });
        var editChanges = editState.subscribe(function () {
            self.errors([]);
            if (self.message() === i18n.t("operator.validation.valid") ||
                self.message() === i18n.t("operator.validation.invalid")) {
                self.message("");
            }
        });

        function confirmDiscard() {
            return self.entityEditor.leave() && (!hasChanges() || window.confirm(i18n.t("operator.confirm.discard")));
        }
        self.leave = function () {
            return !self.busy() && (!self.managedEntities() || self.managedEntities().leave()) && confirmDiscard();
        };
        function beforeUnload(event) {
            if (hasChanges()) {
                event.preventDefault();
                event.returnValue = "";
            }
        }
        window.addEventListener("beforeunload", beforeUnload);

        function open(document, expected) {
            var graph = copy(document.graph);
            self.entityEditor.resetInline();
            discardDrafts();
            inlineEntityId = null;
            self.selectedEntity(null);
            self.executionInputs(null);
            self.executionResult(null);
            original = stable(graph);
            self.form(graphform.create(graph));
            self.expectedVersion(expected);
            self.displayedVersion(String(expected) === "0" ? null : graph.id.version);
            var displayed = self.graphVersions().find(function (item) {
                return String(item.version) === String(self.displayedVersion());
            });
            self.selectedVersion(displayed ? displayed.version : self.displayedVersion());
            openedId = graph.id.key;
            self.errors([]);
        }

        function documentForRequest(nextRevision) {
            try {
                var graph = self.form().read();
                if (nextRevision) {
                    graph.id.version = numbers.next(self.expectedVersion());
                }
                return { schemaVersion: "1.0.0", graph: graph };
            } catch (error) {
                var known = ["invalid-map-key", "invalid-number"];
                if (!known.includes(error.message)) {
                    throw error;
                }
                self.message(i18n.t("operator.error." + error.message));
                return null;
            }
        }

        function run(action, complete) {
            if (self.busy()) {
                return Promise.resolve();
            }

            var owner = ticket;
            self.busy(true);
            self.message("");
            return action().then(function (result) {
                if (!current(owner)) {
                    return;
                }
                if (!result.ok) {
                    self.message(result.message);
                    return;
                }
                return complete(result);
            }).catch(function (error) {
                if (current(owner)) {
                    self.message(i18n.t("common.error.generic"));
                    console.error(error);
                }
            }).finally(function () {
                if (current(owner)) {
                    self.busy(false);
                }
            });
        }

        function createEntity(kind, name, definition) {
            if (!self.canEdit()) { return Promise.resolve(); }
            if (!switchEntity(null)) { return Promise.resolve(); }
            self.selectedEntity(null);
            var names = self.reusableEntities().map(function (item) { return item.name; });
            var uniqueName = name, index = 2;
            while (names.includes(uniqueName)) { uniqueName = name + " " + index++; }
            var document = {
                schemaVersion: "1.0.0", id: { key: graphform.uuid(), version: 1 }, name: uniqueName,
                definition: definition
            };
            drafts.set(document.id.key, document);
            self.reusableEntities.push(document);
            var initialValue = kind === "outputs" ? { kind: "literal", value: { kind: "text", value: "" } } : null;
            if (kind === "datasets") { self.addDataset(document, "write"); }
            else { self.addCanvasItem(kind, document.id.key, null, initialValue); }
            return Promise.resolve();
        }
        function discardDrafts() {
            self.reusableEntities.remove(function (item) { return drafts.has(item.id.key); });
            drafts.clear();
        }
        function referencedDrafts(graph) {
            var ids = new Set([].concat(graph.nodes, graph.fixtures, graph.inputs, graph.outputs, graph.triggers)
                .map(function (item) { return item.entityId; }));
            return Array.from(drafts.values()).filter(function (item) { return ids.has(item.id.key); });
        }
        self.chooseCapability = function (capability) {
            if (!capability || !self.capabilities().some(function (item) {
                return item.key === capability.key && item.version === capability.version;
            })) { return Promise.resolve(); }
            return createEntity("nodes", self.capabilityLabel(capability), {
                definitionType: "node", capability: { key: capability.key, version: capability.version },
                configuration: {}
            });
        };
        self.chooseNewEntity = function (kind) {
            var definitions = {
                fixtures: { definitionType: "fixture", value: { kind: "text", value: "" } },
                inputs: { definitionType: "port", type: "text", required: false },
                outputs: { definitionType: "port", type: "text", required: false },
                triggers: { definitionType: "trigger", kind: "manual", parameters: {} },
                datasets: { definitionType: "dataModel", fields: [
                    { name: "id", type: "text", required: true, identifier: true }
                ] }
            };
            if (!Object.prototype.hasOwnProperty.call(definitions, kind)) { return Promise.resolve(); }
            return createEntity(kind, i18n.t("operator.palette.default." + kind), definitions[kind]);
        };
        self.createSecret = function () {
            if (!self.canWrite() || self.busy()) { return Promise.resolve(); }
            var createdId = null;
            var input = {
                name: self.secretName(), kind: self.secretKind(),
                value: self.secretKind() === "rsa" && self.secretGenerate() ? null : self.secretValue(),
                generate: self.secretKind() === "rsa" && self.secretGenerate(),
                passphrase: self.secretKind() === "rsa" && !self.secretGenerate() && self.secretPassphrase() ? self.secretPassphrase() : null,
                owners: self.secretOwners().map(function (owner) { return { kind: owner.kind, id: owner.id }; })
            };
            return run(function () { return api.createSecret(input); }, function (result) {
                createdId = result.data.id;
                self.secretName("");
                self.secretValue("");
                self.secretPassphrase("");
                self.secretGenerate(false);
                self.secretOwners([]);
            }).then(function () {
                if (!createdId) { return; }
                return run(function () {
                    return Promise.all([loadEntities(), api.secrets()]).then(function (results) {
                        return results.find(function (result) { return !result.ok; }) ||
                            { ok: true, data: { entities: results[0].data, secrets: results[1].data } };
                    });
                }, function (result) {
                    self.reusableEntities(result.data.entities.concat(Array.from(drafts.values())));
                    self.secrets(result.data.secrets);
                    if (result.data.secrets.some(function (item) { return item.id === createdId; })) {
                        self.connectionSecretId(createdId);
                        self.secretToRead(createdId);
                    }
                });
            });
        };
        self.findSecretOwners = function () {
            if (!self.canWrite() || self.busy()) { return Promise.resolve(); }
            return run(function () { return api.secretOwners(self.secretOwnerSearch()); }, function (result) {
                self.secretOwnerChoices(result.data);
            });
        };
        self.addSecretOwner = function () {
            var owner = self.secretOwner();
            if (owner && !self.secretOwners().some(function (item) { return item.id === owner.id && item.kind === owner.kind; })) {
                self.secretOwners.push(owner);
            }
        };
        self.removeSecretOwner = function (owner) { self.secretOwners.remove(owner); };
        self.editSecret = function () {
            var secret = self.selectedSecret();
            if (!secret || !self.canWrite() || self.busy()) { return; }
            self.editingSecret(secret);
            self.secretName(secret.name);
            self.secretKind(secret.kind);
            self.secretValue("");
            self.secretPassphrase("");
            self.secretGenerate(false);
            self.secretOwners(secret.owners.map(function (owner) {
                var match = self.secretOwnerChoices().find(function (item) { return item.id === owner.id && item.kind === owner.kind; });
                return match || { id: owner.id, kind: owner.kind, label: owner.kind + ": " + owner.id };
            }));
            self.revealedSecret(null);
        };
        self.cancelSecretEdit = function () {
            self.editingSecret(null);
            self.secretName("");
            self.secretValue("");
            self.secretPassphrase("");
            self.secretGenerate(false);
            self.secretOwners([]);
        };
        self.updateSecret = function () {
            var secret = self.editingSecret();
            if (!secret || !self.canWrite() || self.busy()) { return Promise.resolve(); }
            var input = {
                expectedVersion: secret.version,
                value: self.secretGenerate() || !self.secretValue() ? null : self.secretValue(),
                generate: secret.kind === "rsa" && self.secretGenerate(),
                passphrase: secret.kind === "rsa" && self.secretPassphrase() ? self.secretPassphrase() : null,
                owners: self.secretOwners().map(function (owner) { return { kind: owner.kind, id: owner.id }; })
            };
            var saved = false;
            return run(function () { return api.updateSecret(secret.id, input); }, function () {
                saved = true;
                self.cancelSecretEdit();
            }).then(function () {
                if (!saved) { return; }
                return run(api.secrets, function (result) {
                    self.secrets(result.data);
                    self.secretToRead(result.data.some(function (item) { return item.id === secret.id; }) ? secret.id : undefined);
                });
            });
        };
        self.readSecretFile = function (_, event) {
            var file = event.target.files && event.target.files[0];
            if (!file) { return; }
            if (file.size > 65536) {
                self.message(i18n.t("operator.connections.fileError"));
                event.target.value = "";
                return;
            }
            var fileTicket = ++secretFileTicket;
            return file.text().then(function (value) {
                if (!disposed && self.canRead() && self.canWrite() && secretManagementActive()
                    && secretFileTicket === fileTicket) { self.secretValue(value); }
                event.target.value = "";
            }).catch(function () {
                self.message(i18n.t("operator.connections.fileError"));
                event.target.value = "";
            });
        };
        self.readSecret = function () {
            if (!self.canWrite() || !self.canRevealSecret() || self.busy() || !self.secretToRead()) { return Promise.resolve(); }
            var id = self.secretToRead();
            var secret = self.secrets().find(function (item) { return item.id === id; });
            if (!secret) { return Promise.resolve(); }
            return run(function () { return api.readSecret(id, secret.version); }, function (result) {
                if (self.canWrite() && self.canRevealSecret() && self.secretToRead() === id) { self.revealedSecret(result.data.value); }
            });
        };
        self.hideSecret = function () { self.revealedSecret(null); };
        function clearConnection() {
            self.connectionId(null); self.connectionName(""); self.connectionAccount(""); self.connectionUser("");
            self.connectionWarehouse(""); self.connectionDatabase(""); self.connectionSchema(""); self.connectionRole("");
            self.connectionAuthentication("PersonalAccessToken"); self.connectionSecretId(undefined);
            self.connectionPassphraseSecretId(undefined);
            self.connectionType("");
        }
        self.newConnection = function () {
            if (!self.canWrite() || self.busy()) { return; }
            clearConnection();
            self.connectionEditing(true);
        };
        self.cancelConnection = function () {
            if (self.busy()) { return; }
            clearConnection();
            self.connectionEditing(false);
        };
        self.editConnection = function (item) {
            if (!self.canWrite() || self.busy()) { return; }
            self.connectionId(item.id); self.connectionName(item.name); self.connectionAccount(item.account);
            self.connectionUser(item.user); self.connectionWarehouse(item.warehouse);
            self.connectionDatabase(item.database); self.connectionSchema(item.schema); self.connectionRole(item.role);
            self.connectionAuthentication(item.authentication); self.connectionSecretId(item.secretId);
            self.connectionPassphraseSecretId(item.passphraseSecretId || undefined);
            self.connectionType(item.provider);
            self.connectionEditing(true);
        };
        self.saveConnection = function () {
            if (!self.canSaveConnection()) { return Promise.resolve(); }
            var id = self.connectionId() || graphform.uuid();
            var value = { name: self.connectionName(), account: self.connectionAccount(), user: self.connectionUser(),
                warehouse: self.connectionWarehouse(), database: self.connectionDatabase(), schema: self.connectionSchema(),
                role: self.connectionRole(), authentication: self.connectionAuthentication(),
                secretId: self.connectionAuthentication() === "ExternalBrowser" ? null : self.connectionSecretId(),
                passphraseSecretId: self.connectionAuthentication() === "KeyPair" ? self.connectionPassphraseSecretId() || null : null };
            return run(function () { return api.saveConnection(id, value); }, function (result) {
                self.connections.remove(function (item) { return item.id === id; });
                self.connections.push(result.data);
                clearConnection();
                self.connectionEditing(false);
            });
        };
        self.deleteConnection = function () {
            var id = self.connectionId();
            if (!self.canDelete() || self.busy() || !id ||
                !window.confirm(i18n.t("operator.connections.confirmDelete"))) { return Promise.resolve(); }
            return run(function () { return api.deleteConnection(id); }, function () {
                self.connections.remove(function (item) { return item.id === id; });
                clearConnection();
                self.connectionEditing(false);
            });
        };

        self.refresh = function () {
            if (!self.canRead() || self.busy()) {
                return Promise.resolve();
            }
            var retry = false;
            var loaded = false;
            return run(function () {
                return api.list({ page: self.pager.page(), pageSize: 10, deleted: self.showDeleted() });
            }, function (result) {
                loaded = true;
                var page = result.data.graphs;
                self.items(page.items);
                if (self.pager.isOutOfRange(page)) {
                    self.pager.clampIfOutOfRange(page);
                    retry = true;
                } else {
                    self.pager.update(page);
                }
            }).then(function () { return retry ? self.refresh() : loaded; });
        };
        self.newGraph = function () {
            if (!self.canWrite() || self.busy() || !confirmDiscard()) {
                return;
            }
            children = [];
            self.unavailableChildren([]);
            open({ graph: graphform.newGraph() }, 0);
            self.graphVersions([]);
            self.activeVersion(null);
            self.message("");
        };
        function setHistory(history) {
            self.graphVersions(history.versions);
            self.activeVersion(history.activeVersion);
            var displayed = history.versions.find(function (item) {
                return String(item.version) === String(self.displayedVersion());
            });
            self.selectedVersion(displayed ? displayed.version : null);
        }
        async function loadChildren(document) {
            var found = new Map();
            var unavailable = [];
            var visited = new Set([document.graph.id.key + "@" + document.graph.id.version]);
            async function visit(graph) {
                for (var invocation of graph.subgraphs) {
                    var id = invocation.childGraphId;
                    var key = id.key + "@" + id.version;
                    if (visited.has(key)) {
                        continue;
                    }
                    visited.add(key);
                    var response = await api.version(id.key, id.version);
                    if (!response.ok) {
                        if (response.status === 404) {
                            unavailable.push(key);
                            continue;
                        }
                        return response;
                    }
                    var child = response.data;
                    found.set(key, graphmap.project(child.graph, self.reusableEntities()));
                    var result = await visit(child.graph);
                    if (!result.ok) {
                        return result;
                    }
                }
                return { ok: true };
            }
            var result = await visit(document.graph);
            return result.ok ? { ok: true, data: { children: Array.from(found.values()), unavailable: unavailable } } : result;
        }
        self.edit = function (item) {
            if (self.busy() || !confirmDiscard()) {
                return Promise.resolve();
            }
            return run(function () {
                return api.history(item.id).then(function (history) {
                    if (!history.ok) { return history; }
                    return api.version(item.id, history.data.activeVersion).then(function (version) {
                        if (!version.ok) { return version; }
                        return loadChildren(version.data).then(function (loaded) {
                            return loaded.ok ? { ok: true, data: { history: history.data, document: version.data,
                                children: loaded.data.children, unavailable: loaded.data.unavailable } } : loaded;
                        });
                    });
                });
            }, function (result) {
                children = result.data.children;
                self.unavailableChildren(result.data.unavailable);
                open(result.data.document, result.data.history.latestVersion);
                setHistory(result.data.history);
            });
        };
        self.loadGraphVersion = function () {
            var version = self.selectedVersion();
            if (!openedId || version === null || self.busy()) { return Promise.resolve(); }
            if (!confirmDiscard()) {
                var displayed = self.graphVersions().find(function (item) {
                    return String(item.version) === String(self.displayedVersion());
                });
                self.selectedVersion(displayed ? displayed.version : null);
                return Promise.resolve();
            }
            return run(function () {
                return api.version(openedId, version).then(function (result) {
                    if (!result.ok) {
                        return result;
                    }
                    return loadChildren(result.data).then(function (loaded) {
                        return loaded.ok ? { ok: true, data: { document: result.data, children: loaded.data.children,
                            unavailable: loaded.data.unavailable } } : loaded;
                    });
                });
            }, function (result) {
                children = result.data.children;
                self.unavailableChildren(result.data.unavailable);
                open(result.data.document, self.expectedVersion());
            });
        };
        self.activateGraphVersion = function () {
            if (!self.canActivateVersion()) { return Promise.resolve(); }
            var version = self.displayedVersion();
            if (!window.confirm(i18n.t("operator.version.confirmActivate", [String(version)]))) {
                return Promise.resolve();
            }
            return run(function () { return api.activateVersion(openedId, version); }, function (result) {
                self.activeVersion(version);
                self.message(result.message);
            });
        };
        self.cancel = function () {
            if (!self.busy() && confirmDiscard()) {
                clear();
            }
        };
        self.addChild = function (item) {
            if (!self.canEdit()) {
                return Promise.resolve();
            }
            return run(function () {
                return api.history(item.id).then(function (history) {
                    if (!history.ok) { return history; }
                    return api.version(item.id, history.data.activeVersion).then(function (result) {
                        if (!result.ok) { return result; }
                        return loadChildren(result.data).then(function (loaded) {
                            return loaded.ok ? { ok: true, data: { graph: graphmap.project(result.data.graph, self.reusableEntities()),
                                children: loaded.data.children, unavailable: loaded.data.unavailable } } : loaded;
                        });
                    });
                });
            }, function (result) {
                var incoming = [result.data.graph].concat(result.data.children);
                var merged = children.concat(copy(incoming));
                try {
                    var graph = self.form().read();
                    if (graph.id.key === result.data.graph.id.key) {
                        throw new Error("recursive-child");
                    }
                    graph.subgraphs.push(graphform.newInvocation(result.data.graph));
                } catch (error) {
                    if (!["invalid-map-key", "invalid-number", "recursive-child"].includes(error.message)) {
                        throw error;
                    }
                    self.message(i18n.t("operator.error." + error.message));
                    return;
                }
                children = merged;
                self.unavailableChildren(self.unavailableChildren().concat(result.data.unavailable));
                graphform.child(self.form(), "subgraphs").append(graph.subgraphs[graph.subgraphs.length - 1]);
            });
        };
        self.save = function () {
            if (!self.canEdit() || !self.entityEditor.commitDraft() || !self.entityEditor.leave()) {
                return Promise.resolve();
            }
            var document = documentForRequest(true);
            if (!document) {
                return Promise.resolve();
            }
            var savedMessage = null;
            var entities = referencedDrafts(document.graph);
            return run(function () { return api.saveMap(document, self.expectedVersion(), entities); }, function (result) {
                entities.forEach(function (entity) { drafts.delete(entity.id.key); });
                document.graph.id.version = result.data.version;
                open(document, result.data.version);
                savedMessage = result.message;
            }).then(function () {
                if (savedMessage === null || !self.canRead()) {
                    return;
                }
                var historyLoaded = false;
                return run(function () { return api.history(openedId); }, function (result) {
                    setHistory(result.data);
                    historyLoaded = true;
                }).then(function () { return historyLoaded ? self.refresh() : false; }).then(function (loaded) {
                    if (loaded) { self.message(savedMessage); }
                });
            });
        };
        self.validate = function () {
            if (!self.canEdit() || !self.entityEditor.commitDraft()) {
                return Promise.resolve();
            }
            var document = documentForRequest(false);
            if (!document) {
                return Promise.resolve();
            }
            return run(function () { return api.validateMap(document, referencedDrafts(document.graph)); }, function (result) {
                self.errors(result.data.errors.map(function (error) {
                    var separator = error.indexOf(": ");
                    var key = separator < 0 ? error : error.slice(0, separator);
                    return i18n.tOr(key, key) + (separator < 0 ? "" : error.slice(separator));
                }));
                self.message(i18n.t(result.data.valid ? "operator.validation.valid" : "operator.validation.invalid"));
            });
        };
        self.prepareRun = function () {
            if (!self.canRun()) {
                return;
            }
            self.executionResult(null);
            self.executionInputs(graphform.executionInputs(self.canvasGraph().inputs));
        };
        self.closeRun = function () {
            if (!self.busy()) {
                self.executionInputs(null);
            }
        };
        self.execute = function () {
            if (!self.canRun() || !self.executionInputs()) {
                return Promise.resolve();
            }
            var values;
            try {
                values = self.executionInputs().read();
            } catch (error) {
                if (error.message !== "invalid-map-key" && error.message !== "invalid-number") {
                    throw error;
                }
                self.message(i18n.t("operator.error." + error.message));
                return Promise.resolve();
            }
            return run(function () { return api.execute(openedId, self.displayedVersion(), values); }, function (result) {
                self.executionInputs(null);
                self.executionResult(result.data);
            });
        };
        function change(item, action, confirmKey) {
            if (self.busy() || (confirmKey && !window.confirm(i18n.t(confirmKey, [item.name])))) {
                return Promise.resolve();
            }
            if (openedId === item.id && !confirmDiscard()) {
                return Promise.resolve();
            }
            var changedMessage = null;
            return run(function () { return action(item.id); }, function (result) {
                if (openedId === item.id) {
                    clear();
                }
                changedMessage = result.message;
            }).then(function () {
                if (changedMessage === null || !self.canRead()) { return; }
                return self.refresh().then(function (loaded) {
                    if (loaded) { self.message(changedMessage); }
                });
            });
        }
        self.remove = function (item) {
            return self.canDelete() ? change(item, api.remove, "operator.confirm.delete") : Promise.resolve();
        };
        self.restore = function (item) {
            return self.canManageDeleted() ? change(item, api.restore) : Promise.resolve();
        };
        self.hardDelete = function (item) {
            return self.canManageDeleted() ? change(item, api.hardDelete, "operator.confirm.hardDelete") : Promise.resolve();
        };

        var sessionChange = session.generation.subscribe(function () {
            ticket++;
            secretFileTicket++;
            self.busy(false);
            self.items([]);
            self.capabilities([]);
            self.connections([]);
            clearConnection();
            self.connectionEditing(false);
            self.secrets([]);
            self.secretValue("");
            self.secretPassphrase("");
            self.secretOwners([]);
            self.secretOwnerChoices([]);
            self.editingSecret(null);
            self.secretToRead(undefined);
            self.revealedSecret(null);
            self.reusableEntities([]);
            self.showDeletedDatasets(false);
            self.message("");
            self.pager.page(1);
            resetting = true;
            self.showDeleted(false);
            resetting = false;
            clear();
            if (self.canRead()) { self.activate(); }
        });
        var accessChange = self.canRead.subscribe(function (allowed) {
            if (allowed) {
                self.activate();
            } else {
                ticket++;
                secretFileTicket++;
                self.busy(false);
                self.items([]);
                self.capabilities([]);
                self.connections([]);
                clearConnection();
                self.connectionEditing(false);
                self.secrets([]);
                self.secretValue("");
                self.secretPassphrase("");
                self.secretOwners([]);
                self.secretOwnerChoices([]);
                self.editingSecret(null);
                self.secretToRead(undefined);
                self.revealedSecret(null);
                self.reusableEntities([]);
                self.message("");
                self.pager.page(1);
                clear();
            }
        });
        var deletedAccessChange = self.canManageDeleted.subscribe(function (allowed) {
            if (!allowed) { self.showDeletedDatasets(false); }
            if (!allowed && self.showDeleted()) {
                ticket++;
                self.busy(false);
                self.items([]);
                self.showDeleted(false);
            }
        });
        var writeAccessChange = self.canWrite.subscribe(function (allowed) {
            if (!allowed) {
                ticket++;
                secretFileTicket++;
                self.busy(false);
                self.secretValue("");
                self.secretPassphrase("");
                self.secretOwners([]);
                self.secretOwnerChoices([]);
                self.editingSecret(null);
                self.secretToRead(undefined);
                self.revealedSecret(null);
                self.secrets([]);
                clearConnection();
                self.connectionEditing(false);
                if (self.workspaceTab() === "secrets" || self.workspaceTab() === "connections") {
                    self.workspaceTab("graphs");
                }
                if (self.editorTab() === "secrets" || self.editorTab() === "connections") {
                    self.editorTab("canvas");
                }
            } else if (self.canRead() && !self.busy()) {
                self.activate();
            }
        });
        var secretReadAccessChange = self.canRevealSecret.subscribe(function (allowed) {
            if (!allowed) { self.revealedSecret(null); }
        });
        var deletedChange = self.showDeleted.subscribe(function () {
            if (resetting) {
                return;
            }
            self.pager.page(1);
            self.refresh();
        });
        var deletedDatasetsChange = self.showDeletedDatasets.subscribe(function (visible) {
            self.deletedDatasets([]);
            if (visible) { loadDeletedDatasets(); }
        });
        async function loadEntities() {
            var documents = [], page = 1, pageCount;
            do {
                var result = await entityApi.list({ page: page, deleted: false });
                if (!result.ok) { return result; }
                var versions = await Promise.all(result.data.entities.items.map(async function (item) {
                    var history = await entityApi.history(item.id);
                    return history.ok ? entityApi.version(item.id, history.data.activeVersion) : history;
                }));
                var failure = versions.find(function (version) { return !version.ok; });
                if (failure) {
                    return failure;
                }
                documents.push.apply(documents, versions.map(function (version) { return version.data; }));
                pageCount = result.data.entities.pageCount;
                page++;
            } while (page <= pageCount);
            return { ok: true, data: documents };
        }
        self.activate = function () {
            if (!self.canRead() || self.busy()) {
                return Promise.resolve();
            }
            return run(function () {
                return Promise.all([api.list({ page: self.pager.page(), pageSize: 10, deleted: self.showDeleted() }),
                    api.capabilities(), loadEntities(), api.connections(),
                    self.canWrite() ? api.secrets() : Promise.resolve({ ok: true, data: [] })]).then(function (results) {
                    var failure = results.find(function (result) { return !result.ok; });
                    return failure || { ok: true, data: { page: results[0].data.graphs,
                        capabilities: results[1].data, entities: results[2].data,
                        connections: results[3].data, secrets: results[4].data } };
                });
            }, function (result) {
                self.items(result.data.page.items);
                self.pager.update(result.data.page);
                self.capabilities(result.data.capabilities);
                self.connections(result.data.connections);
                self.secrets(result.data.secrets);
                self.reusableEntities(result.data.entities.concat(Array.from(drafts.values())));
            });
        };
        self.dispose = function () {
            disposed = true;
            ticket++;
            sessionChange.dispose();
            accessChange.dispose();
            writeAccessChange.dispose();
            secretReadAccessChange.dispose();
            deletedAccessChange.dispose();
            deletedChange.dispose();
            deletedDatasetsChange.dispose();
            selectedChange.dispose();
            secretSelectionChange.dispose();
            self.secretValue("");
            self.secretPassphrase("");
            self.revealedSecret(null);
            capabilitiesChange.dispose();
            if (selectedNameSubscription) { selectedNameSubscription.dispose(); }
            editChanges.dispose();
            self.canRun.dispose();
            self.canSaveConnection.dispose();
            self.canRevealSecret.dispose();
            self.selectedSecret.dispose();
            self.graphName.dispose();
            self.paletteEntities.dispose();
            self.paletteCapabilities.dispose();
            self.selectionHeader.dispose();
            self.httpUnavailable.dispose();
            editState.dispose();
            window.removeEventListener("beforeunload", beforeUnload);
            clear();
            self.entityEditor.dispose();
        };
    };
});
