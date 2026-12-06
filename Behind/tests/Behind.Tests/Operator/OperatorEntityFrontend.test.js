const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { webcrypto } = require("node:crypto");
const core = process.argv[2];
const operator = process.argv[3];
const ko = require(path.join(core, "libraries/knockout.min.js"));
const window = { crypto: webcrypto, confirm: () => true, addEventListener: () => {}, removeEventListener: () => {} };

function load(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(operator, file), "utf8"), {
        define: (names, factory) => {
            if (typeof names === "function") { factory = names; names = []; }
            result = factory(...names.map(name => dependencies[name]));
        }, window, Uint8Array, Map, Set, Promise, JSON, Object, Array, Number
    }, { filename: file });
    return result;
}

async function main() {
    const components = {};
    load("models/managementcomponents.js", {
        ko: { unwrap: ko.unwrap, components: { isRegistered: name => !!components[name],
            register: (name, definition) => { components[name] = definition; } } },
        "text!modules/operator/views/entities.html": "<div></div>",
        "text!modules/operator/views/reports.html": "<div></div>"
    });
    for (const name of ["operator-entities-tab", "operator-reports-tab"]) {
        let disposed = false;
        const model = { dispose: () => { disposed = true; } };
        const parameter = ko.pureComputed(() => model);
        const component = components[name].viewModel.createViewModel({ model: parameter });
        assert.equal(component.model, model);
        component.dispose();
        assert.equal(disposed, true);
        parameter.dispose();
    }

    const numbers = load("models/numbers.js", {});
    let url;
    let body;
    const transport = {
        getJsonText: value => {
            url = value;
            return Promise.resolve({ ok: true, data: '{"entities":{"page":1,"pageCount":1,"pageSize":10,"total":1,"items":[{"id":"id","version":9007199254740993}]}}' });
        },
        postJsonText: (value, data) => {
            url = value;
            body = data;
            return Promise.resolve({ ok: true, data: '{"version":9007199254740994}' });
        },
        post: value => { url = value; return Promise.resolve({ ok: true }); }
    };
    let responseStatus = 200;
    transport.post = value => {
        url = value;
        return Promise.resolve(responseStatus === 200 ? { ok: true } : { ok: false, status: responseStatus });
    };
    const results = load(path.relative(operator, path.join(core, "models/results.js")), {
        "models/i18n": { tOr: key => key }
    });
    const api = load("models/entities.js", {
        "models/http": transport,
        "models/results": results,
        "models/i18n": { t: key => key },
        "modules/operator/models/numbers": numbers
    });
    const page = await api.list({ page: 1, deleted: true });
    assert.match(url, /deleted=true/);
    assert.equal(String(page.data.entities.items[0].version), "9007199254740993");
    await api.save({ definition: { value: numbers.raw("79228162514264337593543950335") } }, numbers.raw("9007199254740993"));
    assert.match(body, /"expectedVersion":9007199254740993/);
    assert.match(body, /79228162514264337593543950335/);
    await api.activate("a/b", numbers.raw("9007199254740993"));
    assert.equal(url, "/operator/entities/a%2Fb/versions/9007199254740993/activate");
    await api.hardDelete("a/b");
    assert.equal(url, "/operator/entities/a%2Fb/hard/delete");
    responseStatus = 409;
    assert.equal((await api.hardDelete("a/b")).message, "operator.entityManager.referenced");
    responseStatus = 200;

    const grants = ko.observable(["Operator.Read", "Operator.Write", "Operator.Delete", "RawDatabase.Manage"]);
    const session = {
        isSignedIn: ko.observable(true), grants, generation: ko.observable(1),
        hasGrant: grant => grants().includes(grant)
    };
    const saved = [];
    let active = 1;
    let conflict = false;
    const doc = { schemaVersion: "1.0.0", id: { key: "key", version: 2 }, name: "Latest",
        definition: { definitionType: "port", type: "text", required: true } };
    let hardDeletes = 0, hardDeleteConflict = false;
    const service = {
        list: () => Promise.resolve({ ok: true, data: { entities: { items: [], page: 1, pageCount: 0, pageSize: 10, total: 0 } } }),
        history: () => Promise.resolve({ ok: true, data: { latestVersion: 2, activeVersion: active,
            versions: [{ id: "key", version: 2, name: "Latest" }, { id: "key", version: 1, name: "Older" }] } }),
        version: (id, version) => Promise.resolve({ ok: true, data: { ...doc, id: { key: id, version },
            name: String(version) === "1" ? "Older" : "Latest" } }),
        save: (value, expected) => {
            saved.push({ value, expected });
            return Promise.resolve(conflict ? { ok: false, message: "conflict" } : { ok: true, data: {} });
        },
        activate: (id, version) => { active = version; return Promise.resolve({ ok: true }); },
        remove: () => Promise.resolve({ ok: true }),
        restore: () => Promise.resolve({ ok: true }),
        hardDelete: () => {
            hardDeletes++;
            return Promise.resolve(hardDeleteConflict
                ? { ok: false, message: "referenced" } : { ok: true, message: "deleted" });
        }
    };
    const i18n = { t: key => key, tOr: (key, fallback) => fallback };
    const pager = load(path.relative(operator, path.join(core, "models/pager.js")), { ko, "models/i18n": i18n });
    const form = load("models/entityform.js", { ko, "modules/operator/models/numbers": numbers });
    const binaryHashForm = form(ko.observable("{}"));
    for (const key of ["operator.transform.hash-base64", "operator.transform.hash-base64.execution"]) {
        binaryHashForm.setCapability({ key, inputs: [{ name: "encoding", type: "text", required: false }] });
        assert.deepEqual(Array.from(binaryHashForm.ports()[0].choices), ["hex", "hex-upper", "base64", "base64url"]);
    }
    binaryHashForm.dispose();
    for (const [family, port, value] of [
        ["json", "function", "beautify"], ["xml", "function", "validate-standalone-dtd"],
        ["compression", "format", "tar-gz"], ["decompression", "format", "xz"]
    ]) {
        for (const suffix of ["", ".execution"]) {
            const payload = ko.observable("{}");
            const utilityForm = form(payload);
            utilityForm.setCapability({ key: "operator.transform." + family + suffix, inputs: [{ name: port, type: "text" }] });
            const entry = utilityForm.ports()[0];
            assert.ok(entry.choices.includes(value));
            entry.add();
            entry.text(value);
            assert.equal(JSON.parse(payload())[port].value, value);
            utilityForm.dispose();
        }
    }
    const capabilities = [{ key: "operator.generator.random-text", version: "1.0.0", nameKey: "generator", kind: "generator",
        inputs: [{ name: "length", type: "number", required: false }, { name: "alphabet", type: "text", required: false },
            { name: "items", type: "textList", required: false }, { name: "enabled", type: "boolean", required: false },
            { name: "credentials", type: "secret", required: false }] }];
    const operatorService = { capabilities: () => Promise.resolve({ ok: true, data: capabilities }) };
    const ViewModel = load("viewmodels/entities.js", {
        ko, "models/session": session, "models/i18n": i18n, "models/pager": pager,
        "modules/operator/models/entities": service, "modules/operator/models/numbers": numbers,
        "modules/operator/models/operator": operatorService, "modules/operator/models/entityform": form
    });
    const model = new ViewModel();
    await model.activate();
    window.confirm = () => false;
    assert.equal(await model.hardDelete({ id: "key", name: "Entity" }), false);
    assert.equal(hardDeletes, 0);
    window.confirm = () => true;
    grants(["Operator.Read"]);
    assert.equal(await model.hardDelete({ id: "key", name: "Entity" }), false);
    assert.equal(hardDeletes, 0);
    grants(["Operator.Read", "Operator.Write", "Operator.Delete", "RawDatabase.Manage"]);
    hardDeleteConflict = true;
    assert.equal(await model.hardDelete({ id: "key", name: "Entity" }), false);
    assert.equal(model.message(), "referenced");
    hardDeleteConflict = false;
    assert.equal(await model.hardDelete({ id: "key", name: "Entity" }), true);
    assert.equal(model.message(), "deleted");
    assert.equal(model.capabilityOptions().length, 1);
    await model.edit({ id: "key" });
    assert.equal(model.latestVersion(), 2);
    assert.equal(model.activeVersion(), 1);
    assert.equal(model.displayedVersion(), 2);
    model.selectedVersion(1);
    await model.loadVersion();
    assert.equal(model.canEdit(), false);
    assert.equal(model.name(), "Older");
    model.selectedVersion(2);
    await model.loadVersion();
    assert.equal(model.canEdit(), true);
    await model.activateVersion();
    assert.equal(model.activeVersion(), 2);
    model.name("Unsaved");
    conflict = true;
    await model.save();
    assert.equal(model.name(), "Unsaved");
    assert.equal(model.message(), "conflict");
    assert.equal(String(saved[0].expected), "2");
    assert.equal(String(saved[0].value.id.version), "3");
    conflict = false;
    model.newEntity();
    model.name("Node");
    model.selectedCapability(JSON.stringify(["operator.generator.random-text", "1.0.0"]));
    const [length, alphabet, items, enabled, credentials] = model.form.ports();
    length.add();
    length.text("79228162514264337593543950335");
    alphabet.add();
    alphabet.text("digits");
    items.add();
    items.addItem();
    items.items()[0]("first\nline");
    items.addItem();
    items.items()[1]("second");
    enabled.add();
    enabled.checked(true);
    credentials.add();
    credentials.provider("vault");
    credentials.key("secret");
    length.text("-");
    alphabet.remove();
    assert.equal(await model.save(), false);
    alphabet.add();
    alphabet.text("digits");
    assert.equal(await model.save(), false);
    assert.equal(model.leave(), true);
    length.text("79228162514264337593543950335");
    await model.save();
    assert.equal(saved[1].value.definition.definitionType, "node");
    assert.match(numbers.stringify(saved[1].value), /79228162514264337593543950335/);
    assert.equal(saved[1].value.definition.configuration.alphabet.value, "digits");
    assert.deepEqual(Array.from(saved[1].value.definition.configuration.items.values), ["first\nline", "second"]);
    assert.equal(saved[1].value.definition.configuration.enabled.value, true);
    assert.equal(saved[1].value.definition.configuration.credentials.provider, "vault");
    model.newEntity();
    model.name("Fixture");
    model.kind("fixture");
    model.form.fixtureText("hello");
    model.form.fixtureMode("list");
    assert.equal(model.form.fixtureList.items()[0](), "hello");
    model.form.fixtureList.add();
    model.form.fixtureList.items()[1]("world\nagain");
    await model.save();
    assert.deepEqual(Array.from(saved[2].value.definition.value.values), ["hello", "world\nagain"]);
    model.form.fixtureMode("text");
    assert.equal(model.form.fixtureText(), "hello\nworld\nagain");
    model.newEntity();
    model.kind("fixture");
    model.payload('{"kind":"object","values":{"x":{"kind":"number","value":79228162514264337593543950335}}}');
    assert.equal(model.form.fixtureMode(), "advanced");
    await model.save();
    assert.match(numbers.stringify(saved[3].value), /79228162514264337593543950335/);
    model.newEntity();
    model.name("Trigger");
    model.kind("trigger");
    model.triggerKind("schedule");
    model.payload('{"parameter":{"kind":"boolean","value":true}}');
    await model.save();
    assert.equal(saved[4].value.definition.kind, "schedule");
    assert.equal(saved[4].value.definition.parameters.parameter.value, true);
    model.newEntity();
    model.name("Port");
    model.kind("port");
    model.dataType("textList");
    model.required(true);
    await model.save();
    assert.equal(saved[5].value.definition.type, "textList");
    assert.equal(saved[5].value.definition.required, true);
    model.newEntity();
    assert.equal(await model.save(), false);
    const normalVersion = service.version;
    service.version = (id, version) => Promise.resolve({ ok: true, data: {
        schemaVersion: "1.0.0", id: { key: id, version }, name: "Unavailable",
        definition: { definitionType: "node", capability: { key: "operator.unavailable", version: "2.0.0" },
            configuration: { unknown: { kind: "list", values: [{ kind: "text", value: "keep" }] } } }
    } });
    await model.edit({ id: "key" });
    assert.match(model.capabilityOptions()[0].label, /operator.unavailable/);
    await model.save();
    assert.equal(saved[6].value.definition.configuration.unknown.values[0].value, "keep");
    model.newEntity();
    model.name("Dataset");
    model.kind("dataModel");
    model.addDataField();
    assert.equal(await model.save(), false);
    assert.equal(model.message(), "operator.entityManager.invalidDataFields");
    model.dataFields()[1].name("id");
    assert.equal(await model.save(), false);
    assert.equal(model.message(), "operator.entityManager.invalidDataFields");
    model.dataFields()[1].name("amount");
    model.dataFields()[1].type("number");
    assert.equal(await model.save(), true, model.message());
    assert.equal(saved[7].value.schemaVersion, "1.0.0");
    assert.equal(saved[7].value.definition.fields[0].identifier, true);
    assert.equal(saved[7].value.definition.fields[1].type, "number");
    service.version = normalVersion;
    await model.edit({ id: "key" });
    assert.equal(model.isDirty(), false);
    model.name("Unsaved schema");
    assert.equal(model.isDirty(), true);
    model.name("Latest");
    assert.equal(model.isDirty(), false);
    model.recordsEditing(true);
    assert.equal(model.canEdit(), false);
    model.recordsEditing(false);
    assert.equal(model.canEdit(), true);
    let finish;
    let delayed = true;
    const normalList = service.list;
    service.list = () => {
        if (delayed) {
            delayed = false;
            return new Promise(resolve => { finish = resolve; });
        }
        return normalList();
    };
    const pending = model.refresh();
    await Promise.resolve();
    session.generation(2);
    finish({ ok: true, data: { entities: { items: [{ id: "stale" }], page: 1, pageCount: 1, pageSize: 10, total: 1 } } });
    await pending;
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(model.items().length, 0);
    assert.equal(model.busy(), false);
    grants([]);
    assert.equal(model.opened(), false);
    assert.equal(model.busy(), false);
    model.dispose();
}

main().catch(error => { console.error(error); process.exitCode = 1; });
