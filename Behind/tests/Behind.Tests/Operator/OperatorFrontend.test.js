const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { webcrypto } = require("node:crypto");

const core = process.argv[2];
const operator = process.argv[3];
const schema = fs.readFileSync(process.argv[4], "utf8");
const ko = require(path.join(core, "libraries/knockout.min.js"));
const window = { crypto: webcrypto, confirm: () => true, addEventListener: () => {}, removeEventListener: () => {} };

function load(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(operator, file), "utf8"), {
        define: (names, factory) => {
            if (typeof names === "function") { factory = names; names = []; }
            result = factory(...names.map(name => dependencies[name]));
        },
        window, console, Uint8Array, Map, Set, Promise, JSON, Object, Array, Number
    }, { filename: file });
    return result;
}

async function main() {
    const numbers = load("models/numbers.js", {});
    const plain = value => JSON.parse(numbers.stringify(value));
    const raw = numbers.parse('{"revision":9007199254740993,"value":79228162514264337593543950335}');
    assert.equal(String(numbers.next(raw.revision)), "9007199254740994");
    assert.match(numbers.stringify(raw), /79228162514264337593543950335/);
    const graphform = load("models/graphform.js", {
        ko, "text!modules/operator/operator-graph-map-1.0.0.schema.json": schema,
        "modules/operator/models/numbers": numbers
    });
    const graphmap = load("models/graphmap.js", {});
    const nodeId = webcrypto.randomUUID(), fixtureId = webcrypto.randomUUID(), portId = webcrypto.randomUUID();
    const capability = { key: "operator.test.echo", version: "1.0.0", nameKey: "operator.test.echo", kind: "transformer", stage: "dataCollection",
        inputs: [{ name: "value", type: "text", required: true }], outputs: [
            { name: "result", type: "text" }, { name: "count", type: "number" }
        ] };
    const node = { id: { key: nodeId, version: 1 }, name: "Echo", definition: {
        definitionType: "node", capability: { key: capability.key, version: capability.version },
        configuration: { value: { kind: "text", value: "shared default" } }
    } };
    const fixture = { id: { key: fixtureId, version: 1 }, name: "Fixture", definition: {
        definitionType: "fixture", value: { kind: "text", value: "shared value" }
    } };
    const port = { id: { key: portId, version: 1 }, name: "Message", definition: {
        definitionType: "port", type: "text", required: true
    } };
    const catalog = [node, fixture, port];
    const graph = graphform.newGraph();
    graph.name = "Map";
    const placement = graphform.newNode(nodeId);
    graph.nodes.push(placement);
    graph.fixtures.push({ id: webcrypto.randomUUID(), entityId: fixtureId });
    graph.inputs.push({ entityId: portId, name: "message" });
    const form = graphform.create(graph);
    assert.deepEqual(plain(form.read()), plain(graph));
    const nodeForm = graphform.child(form, "nodes").children()[0];
    const nodeEditor = graphform.nodeEditor(nodeForm, capability);
    for (const key of ["operator.transform.hash-base64", "operator.transform.hash-base64.execution"]) {
        const binaryHash = { key, inputs: [{ name: "encoding", type: "text", required: false }] };
        assert.deepEqual(Array.from(graphform.nodeEditor(nodeForm, binaryHash).ports[0].choices),
            ["hex", "hex-upper", "base64", "base64url"]);
    }
    for (const [family, port, values] of [
        ["json", "function", ["validate", "validate-schema", "parse", "minify", "beautify"]],
        ["xml", "function", ["validate", "validate-schema", "validate-dtd", "validate-standalone-dtd", "parse", "minify", "beautify"]],
        ["compression", "format", ["zip", "tar", "gzip", "tar-gz", "xz", "tar-xz"]],
        ["decompression", "format", ["zip", "tar", "gzip", "tar-gz", "xz", "tar-xz"]]
    ]) {
        for (const suffix of ["", ".execution"]) {
            const utility = { key: "operator.transform." + family + suffix, inputs: [{ name: port, type: "text", required: true }] };
            const editor = graphform.nodeEditor(nodeForm, utility).ports[0];
            assert.deepEqual(Array.from(editor.choices), values);
            editor.addLiteral();
            editor.textValue()(values[values.length - 1]);
            assert.equal(nodeForm.read().inputs[port].value.value, values[values.length - 1]);
            editor.remove();
        }
    }
    nodeEditor.ports[0].addLiteral();
    nodeEditor.ports[0].textValue()("override");
    assert.deepEqual(plain(nodeForm.read().inputs.value), { kind: "literal", value: { kind: "text", value: "override" } });
    graphform.setPosition(form, "nodes:" + placement.id, { x: 16, y: 32 });
    const projected = graphmap.project(form.read(), catalog);
    assert.equal(projected.nodes[0].name, "Echo");
    assert.equal(projected.fixtures[0].value.value, "shared value");
    assert.equal(projected.inputs[0].type, "text");
    assert.deepEqual(Array.from(graphmap.missing(form.read(), [node])), [fixtureId, portId]);
    const canvas = load("models/canvas.js", { ko, "models/i18n": { t: key => key, tOr: (key, fallback) => fallback } });
    assert.equal(canvas.describe(projected, [capability], () => null).nodes.length, 3);
    const dataset = { id: { key: webcrypto.randomUUID(), version: 2 }, name: "Dataset",
        definition: { definitionType: "dataModel", fields: [
            { name: "id", type: "text", required: true, identifier: true },
            { name: "amount", type: "number", required: false, identifier: false }
        ] } };
    const datasetGraph = graphform.newGraph();
    const datasetNode = { ...graphform.newNode(dataset.id.key), datasetOperation: "read" };
    datasetGraph.nodes.push(datasetNode);
    const datasetForm = graphform.create(datasetGraph);
    const datasetProjection = graphmap.project(datasetForm.read(), [dataset]);
    assert.deepEqual(Array.from(graphmap.missing(datasetForm.read(), [dataset])), []);
    const datasetCanvas = canvas.describe(datasetProjection, [], () => null).nodes[0];
    assert.deepEqual(Array.from(datasetCanvas.inputs, item => item.name), ["id"]);
    assert.deepEqual(Array.from(datasetCanvas.outputs, item => item.name), ["id", "amount"]);
    assert.equal(datasetProjection.nodes[0].capability.key, "operator.dataset." + dataset.id.key + ".2.read");

    let submitted, validation, execution, activation, savedSecret, updatedSecret, savedConnection, deletedConnection, revealedVersion;
    let saved = { ok: false, message: "conflict" };
    const child = graphform.newGraph();
    child.name = "Child";
    const page = { items: [{ id: child.id.key, version: 1, name: child.name }], page: 1, pageCount: 1, total: 1 };
    let storedSecrets = [];
    const api = {
        list: () => Promise.resolve({ ok: true, data: { graphs: page } }),
        capabilities: () => Promise.resolve({ ok: true, data: [capability] }),
        connections: () => Promise.resolve({ ok: true, data: [] }),
        secrets: () => Promise.resolve({ ok: true, data: storedSecrets.slice() }),
        secretOwners: () => Promise.resolve({ ok: true, data: [{ id: nodeId, kind: "user", label: "Owner" }] }),
        readSecret: (_, version) => { revealedVersion = version; return Promise.resolve({ ok: true, data: { value: "private value" } }); },
        createSecret: input => {
            savedSecret = input;
            const item = { id: fixtureId, name: input.name, version: 1, kind: input.kind, publicKey: null, owners: input.owners };
            storedSecrets.push(item);
            return Promise.resolve({ ok: true, data: item });
        },
        updateSecret: (id, input) => {
            updatedSecret = input;
            storedSecrets = storedSecrets.map(item => item.id === id ? { ...item, version: 2, owners: input.owners } : item);
            return Promise.resolve({ ok: true, data: storedSecrets.find(item => item.id === id) });
        },
        saveConnection: (id, value) => {
            savedConnection = { id, provider: "snowflake", ...value };
            return Promise.resolve({ ok: true, data: savedConnection });
        },
        deleteConnection: id => { deletedConnection = id; return Promise.resolve({ ok: true }); },
        history: id => Promise.resolve({ ok: true, data: {
            id, latestVersion: 1, activeVersion: 1, versions: [{ id, version: 1, name: "Map" }]
        } }),
        version: () => Promise.resolve({ ok: true, data: { schemaVersion: "1.0.0", graph: child } }),
        activateVersion: (id, version) => { activation = { id, version }; return Promise.resolve({ ok: true }); },
        saveMap: (document, expected, entities) => { submitted = { document: plain(document), expected, entities: plain(entities) }; return Promise.resolve(saved); },
        validateMap: (document, entities) => { validation = plain(document); validation.entities = plain(entities); return Promise.resolve({ ok: true, data: { valid: true, errors: [] } }); },
        execute: (id, version, values) => {
            execution = { id, version, values: plain(values) };
            return Promise.resolve({ ok: true, data: { runId: "run", status: "succeeded", outcomes: [] } });
        }
    };
    const entityApi = {
        list: ({ page }) => Promise.resolve({ ok: true, data: { entities: {
            items: page === 1 ? [{ id: nodeId }, { id: fixtureId }] : [{ id: portId }], pageCount: 2
        } } }),
        history: id => Promise.resolve({ ok: true, data: { latestVersion: id === nodeId ? 2 : 1,
            activeVersion: id === nodeId ? 2 : 1, versions: [] } }),
        version: (id, version) => Promise.resolve({ ok: true, data: id === nodeId
            ? { ...node, id: { key: nodeId, version }, name: "Active echo" }
            : catalog.find(item => item.id.key === id) })
    };
    const grants = ko.observable(["Operator.Read", "Operator.Write", "Operator.Delete", "OperatorFixtureSecrets.Read", "RawDatabase.Manage"]);
    const session = { isSignedIn: ko.observable(true), grants, generation: ko.observable(0),
        hasGrant: name => grants().includes(name) };
    const i18n = { t: key => key, tOr: (key, fallback) => fallback };
    const pager = () => ({ page: ko.observable(1), update: () => {}, isOutOfRange: () => false, clampIfOutOfRange: () => {} });
    const entityform = load("models/entityform.js", { ko, "modules/operator/models/numbers": numbers });
    const EntityViewModel = load("viewmodels/entities.js", {
        ko, "models/session": session, "models/i18n": i18n, "models/pager": pager,
        "modules/operator/models/operator": api, "modules/operator/models/entities": entityApi,
        "modules/operator/models/numbers": numbers, "modules/operator/models/entityform": entityform
    });
    const Editor = load("viewmodels/editor.js", {
        ko, "models/session": session, "models/i18n": i18n, "models/pager": pager,
        "modules/operator/models/operator": api, "modules/operator/models/graphform": graphform,
        "modules/operator/models/numbers": numbers, "modules/operator/models/entities": entityApi,
        "modules/operator/models/graphmap": graphmap, "modules/operator/models/canvas": canvas,
        "modules/operator/viewmodels/entities": EntityViewModel,
        "modules/operator/viewmodels/reports": function () { this.activate = () => {}; this.refresh = () => {}; this.dispose = () => {}; }
    });
    const editor = new Editor();
    await editor.activate();
    assert.equal(editor.reusableEntities().length, 3);
    assert.equal(editor.reusableEntities()[0].name, "Active echo");
    editor.selectWorkspace("connections");
    assert.equal(editor.workspaceTab(), "connections");
    editor.selectWorkspace("secrets");
    assert.equal(editor.workspaceTab(), "secrets");
    editor.secretValue("temporary");
    editor.revealedSecret("revealed");
    editor.selectWorkspace("entities");
    assert.equal(editor.secretValue(), "");
    assert.equal(editor.revealedSecret(), null);
    assert.ok(editor.managedEntities());
    await new Promise(resolve => setTimeout(resolve, 0));
    editor.selectWorkspace("reports");
    assert.equal(editor.workspaceTab(), "reports");
    editor.selectWorkspace("graphs");
    await new Promise(resolve => setTimeout(resolve, 0));
    editor.selectWorkspace("secrets");
    let finishFile;
    const pendingFile = editor.readSecretFile(null, { target: { files: [{ text: () => new Promise(resolve => { finishFile = resolve; }) }], value: "key.pem" } });
    editor.selectWorkspace("connections");
    editor.selectWorkspace("secrets");
    finishFile("stale credential");
    await pendingFile;
    assert.equal(editor.secretValue(), "");
    editor.secretName("Private key");
    await editor.readSecretFile(null, { target: { files: [{ text: () => Promise.resolve("first\nsecond") }], value: "key.pem" } });
    await editor.createSecret();
    assert.equal(savedSecret.value, "first\nsecond");
    assert.equal(editor.secretValue(), "");
    editor.secretToRead(fixtureId);
    await editor.readSecret();
    assert.equal(editor.revealedSecret(), "private value");
    assert.equal(revealedVersion, 1);
    grants(grants().filter(grant => grant !== "OperatorFixtureSecrets.Read"));
    assert.equal(editor.revealedSecret(), null);
    revealedVersion = undefined;
    await editor.readSecret();
    assert.equal(revealedVersion, undefined);
    grants(grants().concat("OperatorFixtureSecrets.Read"));
    editor.hideSecret();
    await editor.findSecretOwners();
    editor.secretOwner(editor.secretOwnerChoices()[0]);
    editor.editSecret();
    editor.addSecretOwner();
    editor.secretValue("rotated");
    await editor.updateSecret();
    assert.equal(updatedSecret.expectedVersion, 1);
    assert.equal(updatedSecret.value, "rotated");
    assert.equal(updatedSecret.owners[0].id, nodeId);
    assert.equal(editor.secretValue(), "");
    await editor.readSecret();
    assert.equal(revealedVersion, 2);
    editor.selectWorkspace("connections");
    assert.equal(editor.revealedSecret(), null);
    assert.equal(editor.connectionEditing(), false);
    editor.newConnection();
    assert.equal(editor.connectionEditing(), true);
    assert.equal(editor.connectionType(), "");
    await editor.saveConnection();
    assert.equal(savedConnection, undefined);
    editor.connectionType("snowflake");
    editor.connectionName("Snowflake");
    editor.connectionAccount("account");
    editor.connectionUser("user");
    editor.connectionRole("REPORTING_READ");
    editor.connectionAuthentication("KeyPair");
    assert.equal(editor.canSaveConnection(), false);
    editor.connectionSecretId(fixtureId);
    editor.connectionPassphraseSecretId(fixtureId);
    editor.selectWorkspace("secrets");
    editor.selectWorkspace("connections");
    assert.equal(editor.connectionName(), "Snowflake");
    assert.equal(editor.canSaveConnection(), true);
    await editor.saveConnection();
    assert.equal(editor.connectionEditing(), false);
    assert.equal(savedConnection.secretId, fixtureId);
    assert.equal(savedConnection.passphraseSecretId, fixtureId);
    editor.editConnection(savedConnection);
    assert.equal(editor.connectionType(), "snowflake");
    assert.equal(editor.connectionName(), "Snowflake");
    editor.cancelConnection();
    assert.equal(editor.connectionEditing(), false);
    editor.editConnection(savedConnection);
    await editor.deleteConnection();
    assert.equal(deletedConnection, savedConnection.id);
    assert.equal(editor.connections().length, 0);
    editor.newConnection();
    editor.connectionType("snowflake");
    editor.connectionName("Interactive");
    editor.connectionAccount("account");
    editor.connectionUser("user");
    editor.connectionRole("REPORTING_READ");
    editor.connectionAuthentication("ExternalBrowser");
    assert.equal(editor.canSaveConnection(), true);
    await editor.saveConnection();
    assert.equal(savedConnection.authentication, "ExternalBrowser");
    assert.equal(savedConnection.secretId, null);
    assert.equal(savedConnection.passphraseSecretId, null);
    editor.editConnection(savedConnection);
    await editor.deleteConnection();
    editor.selectWorkspace("secrets");
    editor.secretToRead(fixtureId);
    editor.editSecret();
    editor.secretValue("keep after conflict");
    const updateSecret = api.updateSecret;
    api.updateSecret = () => Promise.resolve({ ok: false, message: "conflict" });
    await editor.updateSecret();
    assert.equal(editor.message(), "conflict");
    assert.equal(editor.secretValue(), "keep after conflict");
    editor.cancelSecretEdit();
    api.updateSecret = updateSecret;
    let finishCreate;
    const createSecret = api.createSecret;
    api.createSecret = input => {
        savedSecret = input;
        return Promise.resolve({ ok: true, data: { id: nodeId } });
    };
    editor.secretName("Generated RSA");
    editor.secretKind("rsa");
    editor.secretGenerate(true);
    await editor.createSecret();
    assert.equal(savedSecret.kind, "rsa");
    assert.equal(savedSecret.generate, true);
    assert.equal(savedSecret.value, null);
    api.createSecret = () => new Promise(resolve => { finishCreate = resolve; });
    editor.secretName("Pending");
    editor.secretValue("pending credential");
    const pendingCreate = editor.createSecret();
    grants(grants().filter(grant => grant !== "Operator.Write"));
    finishCreate({ ok: true, data: { id: fixtureId } });
    await pendingCreate;
    assert.equal(editor.secretValue(), "");
    assert.equal(editor.secrets().length, 0);
    assert.equal(editor.workspaceTab(), "graphs");
    api.createSecret = createSecret;
    grants(grants().concat("Operator.Write"));
    await new Promise(resolve => setTimeout(resolve, 0));
    editor.selectWorkspace("graphs");
    await new Promise(resolve => setTimeout(resolve, 0));
    editor.newGraph();
    graphform.child(editor.form(), "name").value("Root");
    editor.selectWorkspace("reports");
    editor.selectWorkspace("graphs");
    await new Promise(resolve => setTimeout(resolve, 0));
    assert.equal(editor.form().read().name, "Root");
    editor.openEditorConnections();
    assert.equal(editor.editorTab(), "connections");
    editor.newConnection();
    editor.connectionName("Draft connection");
    editor.openSecrets();
    assert.equal(editor.editorTab(), "secrets");
    assert.equal(editor.workspaceTab(), "graphs");
    editor.secretValue("temporary");
    editor.revealedSecret("revealed");
    let finishInlineFile;
    const inlineFile = editor.readSecretFile(null, { target: { files: [{ text: () => new Promise(resolve => { finishInlineFile = resolve; }) }], value: "key.pem" } });
    editor.selectEditorTab("connections");
    finishInlineFile("stale");
    await inlineFile;
    assert.equal(editor.secretValue(), "");
    assert.equal(editor.revealedSecret(), null);
    assert.equal(editor.connectionName(), "Draft connection");
    editor.openSecrets();
    editor.secretName("Inline credential");
    editor.secretKind("secret");
    editor.secretValue("inline credential value");
    await editor.createSecret();
    assert.equal(savedSecret.name, "Inline credential");
    editor.selectEditorTab("connections");
    assert.equal(editor.connectionSecretId(), fixtureId);
    editor.connectionType("snowflake");
    editor.connectionAccount("account");
    editor.connectionUser("user");
    editor.connectionRole("READ_ROLE");
    await editor.saveConnection();
    assert.equal(savedConnection.name, "Draft connection");
    assert.equal(savedConnection.secretId, fixtureId);
    assert.ok(editor.connections().some(item => item.id === savedConnection.id));
    editor.selectEditorTab("canvas");
    assert.equal(editor.form().read().name, "Root");
    editor.selectEditorTab("secrets");
    editor.secretValue("must clear on access loss");
    grants(grants().filter(grant => grant !== "Operator.Write"));
    assert.equal(editor.editorTab(), "canvas");
    assert.equal(editor.secretValue(), "");
    grants(grants().concat("Operator.Write"));
    await new Promise(resolve => setTimeout(resolve, 0));
    editor.reusableEntities.push(dataset);
    assert.equal(editor.paletteDatasets().length, 1);
    editor.addDataset(dataset, "read");
    assert.equal(editor.selectedEntity().node.ports.length, 1);
    await editor.validate();
    assert.equal(validation.schemaVersion, "1.0.0");
    assert.equal(validation.graph.nodes[0].datasetOperation, "read");
    editor.removeEntity();
    editor.addCanvasItem("nodes", nodeId, { x: 64, y: 80 });
    editor.addCanvasItem("fixtures", fixtureId);
    editor.addCanvasItem("inputs", portId);
    editor.addCanvasItem("outputs", portId);
    assert.equal(editor.canvasGraph().nodes[0].name, "Active echo");
    const rawGraph = editor.form().read();
    assert.equal(rawGraph.nodes[0].entityId, nodeId);
    assert.equal(rawGraph.nodes[0].name, undefined);
    assert.equal(rawGraph.fixtures[0].value, undefined);
    editor.selectEntity("nodes", rawGraph.nodes[0].id);
    let input = editor.selectedEntity().node.ports[0];
    let fixtureSource = input.sources().find(source => source.binding.kind === "fixture");
    assert.ok(fixtureSource);
    input.sourceChoice(fixtureSource.value);
    assert.equal(input.canConnect(), true);
    input.connectSource();
    assert.equal(editor.form().read().nodes[0].inputs.value.kind, "fixture");
    assert.match(input.bindingLabel(), /Fixture/);
    const graphInputSource = input.sources().find(source => source.binding.kind === "graphInput");
    input.sourceChoice(graphInputSource.value);
    window.confirm = () => false;
    input.connectSource();
    assert.equal(editor.form().read().nodes[0].inputs.value.kind, "fixture");
    window.confirm = () => true;
    editor.addCanvasItem("nodes", nodeId);
    const secondId = editor.form().read().nodes[1].id;
    input = editor.selectedEntity().node.ports[0];
    assert.equal(input.sources().some(source => source.binding.nodeId === secondId), false);
    const firstOutput = input.sources().find(source => source.binding.nodeId === rawGraph.nodes[0].id);
    assert.ok(firstOutput);
    assert.equal(input.sources().some(source => source.binding.port === "count"), false);
    input.sourceChoice(firstOutput.value);
    input.connectSource();
    assert.equal(editor.form().read().nodes[1].inputs.value.nodeId, rawGraph.nodes[0].id);
    editor.selectEntity("nodes", rawGraph.nodes[0].id);
    assert.equal(editor.selectedEntity().node.ports[0].sources().some(source => source.binding.nodeId === secondId), false);
    editor.selectEntity("nodes", secondId);
    window.confirm = () => false;
    editor.removeEntity();
    assert.equal(editor.form().read().nodes.length, 2);
    assert.equal(editor.selectedEntity().kind, "nodes");
    window.confirm = () => true;
    editor.removeEntity();
    assert.equal(editor.form().read().nodes.length, 1);
    assert.equal(editor.selectedEntity(), null);
    assert.equal(editor.httpUnavailable(), true);
    editor.capabilities.push({ key: "operator.http.request" });
    assert.equal(editor.httpUnavailable(), false);
    editor.capabilities.pop();
    await editor.addChild(page.items[0]);
    assert.equal(editor.form().read().subgraphs[0].childGraphId.key, child.id.key);
    await editor.validate();
    assert.equal(validation.graph.nodes[0].entityId, nodeId);
    assert.equal(validation.childGraphs, undefined);
    await editor.save();
    assert.equal(editor.message(), "conflict");
    assert.equal(submitted.expected, 0);
    assert.equal(submitted.document.graph.nodes[0].entityId, nodeId);
    assert.equal(submitted.document.graph.nodes[0].inputs.value.fixtureId, rawGraph.fixtures[0].id);
    assert.equal(submitted.document.graph.nodes[0].capability, undefined);
    assert.equal(submitted.document.childGraphs, undefined);
    saved = { ok: true, data: { version: 1 }, message: "saved" };
    await editor.save();
    assert.equal(editor.canRun(), true);
    editor.prepareRun();
    graphform.child(editor.form(), "name").value("Unsaved");
    await editor.execute();
    assert.equal(execution, undefined);
    graphform.child(editor.form(), "name").value("Root");
    editor.executionInputs().editor.ports[0].addLiteral();
    editor.executionInputs().editor.ports[0].textValue()("input");
    await editor.execute();
    assert.equal(String(execution.version), "1");
    assert.equal(execution.values.Message.value, "input");
    editor.reusableEntities([port]);
    assert.ok(editor.missingEntities().includes(nodeId));
    assert.equal(editor.canRun(), false);
    editor.selectEntity("nodes", rawGraph.nodes[0].id);
    editor.removeEntity();
    assert.equal(editor.form().read().nodes.length, 0);
    editor.dispose();

    let entitySaves = 0;
    entityApi.save = () => { entitySaves++; throw new Error("Unexpected entity save"); };
    const palette = new Editor();
    await palette.activate();
    palette.newGraph();
    palette.graphName("Workflow");
    assert.equal(palette.form().read().name, "Workflow");
    assert.equal(palette.paletteCapabilities()[0].category.name, "other");
    const extraCapabilities = [
        { key: "operator.transform.convert.execution", version: "1.0.0", nameKey: "operator.transform.convert", kind: "transformer", stage: "execution", inputs: [], outputs: [] },
        { key: "operator.generator.uuid", version: "1.0.0", nameKey: "operator.generator.uuid", kind: "generator", stage: "dataCollection", inputs: [], outputs: [] }
    ];
    palette.capabilities.push(...extraCapabilities);
    assert.equal(palette.paletteCapabilities().map(group => group.category.name).join(","), "generator,encoding,other");
    palette.capabilities.removeAll(extraCapabilities);
    const utilities = [
        { ...capability, key: "operator.transform.json" },
        { ...capability, key: "operator.transform.minify-json" },
        { ...capability, key: "operator.transform.minify-json.execution", stage: "execution" },
        { ...capability, key: "operator.transform.compress-zip" },
        { ...capability, key: "operator.transform.compression" }
    ];
    palette.capabilities.push(...utilities);
    const visibleUtilities = palette.paletteCapabilities().flatMap(group => group.items.map(item => item.key));
    assert.ok(visibleUtilities.includes("operator.transform.json"));
    assert.ok(!visibleUtilities.includes("operator.transform.minify-json"));
    assert.ok(visibleUtilities.includes("operator.transform.minify-json.execution"));
    assert.ok(!visibleUtilities.includes("operator.transform.compress-zip"));
    palette.capabilities.removeAll(utilities);
    assert.equal(palette.category("datasets").name, "dataModel");
    assert.equal(palette.category("nodes", "operator.dataset.model.1.write").icon, palette.category("datasets").icon);
    assert.equal(palette.category("fixtures").name, "fixture");
    assert.equal(palette.category("nodes", "operator.transform.parse-html.execution").name, "html");
    palette.paletteSearch("ECHO");
    assert.equal(palette.paletteCapabilities()[0].items[0].key, capability.key);
    palette.paletteSearch("missing");
    assert.equal(palette.paletteCapabilities().length, 0);
    palette.paletteSearch("");
    await palette.chooseCapability(capability);
    const first = palette.reusableEntities().find(item => item.id.key === palette.form().read().nodes[0].entityId);
    assert.equal(first.definition.capability.key, capability.key);
    assert.deepEqual(plain(first.definition.configuration), {});
    assert.equal(palette.form().read().nodes[0].capability, undefined);
    const firstName = first.name;
    await palette.chooseCapability(capability);
    const second = palette.reusableEntities().find(item => item.id.key === palette.form().read().nodes[1].entityId);
    assert.notEqual(second.name, firstName);
    assert.notEqual(palette.form().read().nodes[1].entityId, palette.form().read().nodes[0].entityId);
    await palette.chooseNewEntity("fixtures");
    const fixtureDraft = palette.reusableEntities().find(item => item.id.key === palette.form().read().fixtures[0].entityId);
    assert.deepEqual(plain(fixtureDraft.definition.value), { kind: "text", value: "" });
    palette.entityEditor.form.fixtureText("fixture value");
    await palette.chooseNewEntity("inputs");
    assert.equal(palette.reusableEntities().find(item => item.id.key === fixtureDraft.id.key).definition.value.value, "fixture value");
    const inputDraft = palette.reusableEntities().find(item => item.id.key === palette.form().read().inputs[0].entityId);
    assert.deepEqual(plain(inputDraft.definition), { definitionType: "port", type: "text", required: false });
    await palette.chooseNewEntity("outputs");
    assert.deepEqual(plain(palette.form().read().outputs[0].value), { kind: "literal", value: { kind: "text", value: "" } });
    await palette.chooseNewEntity("triggers");
    const triggerDraft = palette.reusableEntities().find(item => item.id.key === palette.form().read().triggers[0].entityId);
    assert.deepEqual(plain(triggerDraft.definition), { definitionType: "trigger", kind: "manual", parameters: {} });
    assert.ok(canvas.describe(palette.canvasGraph(), palette.capabilities(), () => null).nodes.some(item => item.kind === "triggers"));
    assert.ok(palette.paletteEntities().some(group => group.kind === "triggers"));
    const count = palette.reusableEntities().length;
    await palette.chooseCapability({ ...capability, key: "unknown" });
    assert.equal(palette.reusableEntities().length, count);
    palette.removeEntity();
    assert.equal(palette.form().read().triggers.length, 0);
    assert.equal(entitySaves, 0);
    await palette.validate();
    assert.equal(validation.entities.length, 5);
    saved = { ok: false, message: "conflict" };
    await palette.save();
    assert.equal(submitted.entities.length, 5);
    assert.equal(palette.form().read().nodes.length, 2);
    saved = { ok: true, data: { version: 1 }, message: "saved" };
    await palette.save();
    assert.equal(submitted.entities.length, 5);
    assert.ok(!palette.reusableEntities().some(item => item.id.key === triggerDraft.id.key));
    assert.ok(palette.reusableEntities().some(item => item.id.key === fixtureDraft.id.key));
    assert.equal(entitySaves, 0);
    palette.dispose();

    const datasetEditor = new Editor();
    await datasetEditor.activate();
    datasetEditor.newGraph();
    datasetEditor.graphName("Store messages");
    await datasetEditor.chooseNewEntity("datasets");
    const datasetPlacement = datasetEditor.form().read().nodes[0];
    assert.equal(datasetPlacement.datasetOperation, "write");
    assert.equal(datasetEditor.selectedEntity().entity.definition.definitionType, "dataModel");
    assert.equal(datasetEditor.entityEditor.isDraft(), true);
    datasetEditor.entityEditor.name("Messages");
    datasetEditor.entityEditor.addDataField();
    const messageField = datasetEditor.entityEditor.dataFields()[1];
    messageField.name("message");
    messageField.required(true);
    assert.equal(await datasetEditor.entityEditor.save(), true);
    assert.deepEqual(Array.from(datasetEditor.selectedEntity().node.ports, port => port.port.name), ["id", "message"]);
    const messagePort = datasetEditor.selectedEntity().node.ports[1];
    messagePort.addLiteral();
    messagePort.textValue()("hello");
    datasetEditor.entityEditor.addDataField();
    const extraField = datasetEditor.entityEditor.dataFields()[2];
    extraField.name("category");
    datasetEditor.addDataset(datasetEditor.selectedEntity().entity, "read");
    assert.equal(datasetEditor.form().read().nodes.length, 2);
    assert.equal(datasetEditor.selectedEntity().node.ports.length, 1);
    assert.equal(datasetEditor.reusableEntities().find(item => item.id.key === datasetPlacement.entityId).definition.fields.length, 3);
    await datasetEditor.validate();
    assert.equal(validation.entities.length, 1);
    assert.equal(validation.entities[0].name, "Messages");
    assert.equal(validation.graph.nodes[0].inputs.message.value.value, "hello");
    assert.equal(entitySaves, 0);
    saved = { ok: true, data: { version: 1 }, message: "saved" };
    await datasetEditor.save();
    assert.equal(submitted.entities.length, 1);
    assert.equal(submitted.entities[0].definition.fields[1].name, "message");
    assert.equal(submitted.document.graph.nodes[0].datasetOperation, "write");
    assert.equal(submitted.document.graph.nodes[1].datasetOperation, "read");
    datasetEditor.dispose();

    const discardedDataset = new Editor();
    await discardedDataset.activate();
    discardedDataset.newGraph();
    await discardedDataset.chooseNewEntity("datasets");
    const discardedModelId = discardedDataset.form().read().nodes[0].entityId;
    discardedDataset.removeEntity();
    await discardedDataset.save();
    assert.equal(submitted.entities.length, 0);
    assert.ok(!discardedDataset.reusableEntities().some(item => item.id.key === discardedModelId));
    discardedDataset.dispose();

    const old = graphform.newGraph();
    old.name = "Active";
    const draft = plain(old);
    draft.id.version = 2;
    draft.name = "Draft";
    api.history = id => Promise.resolve({ ok: true, data: {
        id, latestVersion: 2, activeVersion: 1,
        versions: [{ id, version: 2, name: "Draft" }, { id, version: 1, name: "Active" }]
    } });
    api.version = (id, version) => Promise.resolve({ ok: true, data: {
        schemaVersion: "1.0.0", graph: Number(version) === 1 ? old : draft
    } });
    const versions = new Editor();
    await versions.activate();
    await versions.edit({ id: old.id.key });
    assert.equal(versions.form().read().name, "Active");
    assert.equal(String(versions.expectedVersion()), "2");
    versions.selectedVersion(2);
    await versions.loadGraphVersion();
    assert.equal(versions.form().read().name, "Draft");
    await versions.activateGraphVersion();
    assert.equal(String(activation.version), "2");
    assert.equal(String(versions.activeVersion()), "2");
    versions.dispose();

    const broken = graphform.newGraph();
    broken.name = "Repairable";
    broken.subgraphs.push(graphform.newInvocation(child));
    api.history = id => Promise.resolve({ ok: true, data: {
        id, latestVersion: 1, activeVersion: 1, versions: [{ id, version: 1, name: broken.name }]
    } });
    api.version = id => Promise.resolve(id === broken.id.key
        ? { ok: true, data: { schemaVersion: "1.0.0", graph: broken } }
        : { ok: false, status: 404, message: "not found" });
    const repair = new Editor();
    await repair.activate();
    await repair.edit({ id: broken.id.key });
    assert.equal(repair.form().read().name, "Repairable");
    assert.equal(repair.unavailableChildren().length, 1);
    repair.selectEntity("subgraphs", broken.subgraphs[0].id);
    repair.removeEntity();
    assert.equal(repair.form().read().subgraphs.length, 0);
    repair.dispose();

    const revisions = new Map(catalog.map(item => [item.id.key, [plain(item)]]));
    const activeVersions = new Map(catalog.map(item => [item.id.key, 1]));
    let conflict = false, failPreview = false, finishHistory;
    entityApi.history = id => Promise.resolve({ ok: true, data: {
        latestVersion: revisions.get(id).length, activeVersion: activeVersions.get(id),
        versions: revisions.get(id).map(item => ({ version: item.id.version, name: item.name }))
    } });
    entityApi.version = (id, version) => Promise.resolve(failPreview
        ? { ok: false, message: "preview failed" }
        : { ok: true, data: revisions.get(id)[Number(version) - 1] });
    entityApi.save = (document, expected) => {
        if (conflict) { return Promise.resolve({ ok: false, message: "revision conflict" }); }
        assert.equal(expected, revisions.get(document.id.key).length);
        revisions.get(document.id.key).push(plain(document));
        return Promise.resolve({ ok: true });
    };
    entityApi.activate = (id, version) => {
        activeVersions.set(id, Number(version));
        return Promise.resolve({ ok: true });
    };
    const inline = new Editor();
    await inline.activate();
    inline.newGraph();
    inline.addCanvasItem("nodes", nodeId);
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(inline.entityEditor.name(), "Echo");
    inline.entityEditor.name("Updated echo");
    inline.entityEditor.form.ports()[0].text("changed default");
    window.confirm = () => false;
    inline.addCanvasItem("fixtures", fixtureId);
    assert.equal(inline.form().read().fixtures.length, 0);
    assert.equal(inline.entityEditor.form.ports()[0].text(), "changed default");
    window.confirm = () => true;
    conflict = true;
    assert.equal(await inline.entityEditor.save(), false);
    assert.equal(inline.entityEditor.message(), "revision conflict");
    assert.equal(inline.entityEditor.form.ports()[0].text(), "changed default");
    conflict = false;
    assert.equal(await inline.entityEditor.save(), true);
    assert.equal(inline.canvasGraph().nodes[0].name, "Echo");
    assert.equal(inline.reusableEntities()[0].definition.configuration.value.value, "shared default");
    failPreview = true;
    assert.equal(await inline.entityEditor.activateVersion(), false);
    assert.equal(inline.entityEditor.message(), "preview failed");
    assert.equal(inline.entityEditor.previewFailed(), true);
    failPreview = false;
    assert.equal(await inline.entityEditor.retryActivePreview(), true);
    assert.equal(inline.entityEditor.previewFailed(), false);
    assert.equal(inline.canvasGraph().nodes[0].name, "Updated echo");
    assert.equal(inline.reusableEntities()[0].definition.configuration.value.value, "changed default");
    inline.addCanvasItem("fixtures", fixtureId);
    await new Promise(resolve => setImmediate(resolve));
    inline.entityEditor.form.fixtureText("edited fixture");
    assert.equal(await inline.entityEditor.save(), true);
    assert.equal(revisions.get(fixtureId)[1].definition.value.value, "edited fixture");
    inline.addCanvasItem("inputs", portId);
    await new Promise(resolve => setImmediate(resolve));
    inline.entityEditor.required(false);
    assert.equal(await inline.entityEditor.save(), true);
    assert.equal(revisions.get(portId)[1].definition.required, false);

    const history = entityApi.history;
    entityApi.history = id => id === fixtureId
        ? new Promise(resolve => { finishHistory = resolve; })
        : history(id);
    inline.selectEntity("fixtures", inline.form().read().fixtures[0].id);
    await new Promise(resolve => setImmediate(resolve));
    inline.selectEntity("nodes", inline.form().read().nodes[0].id);
    await new Promise(resolve => setImmediate(resolve));
    finishHistory({ ok: true, data: { latestVersion: 1, activeVersion: 1, versions: [] } });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(inline.entityEditor.kind(), "node");
    assert.equal(inline.selectedEntity().entity.id.key, nodeId);
    inline.dispose();
}

main().catch(error => { console.error(error); process.exitCode = 1; });
