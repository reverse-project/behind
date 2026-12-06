const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const core = process.argv[2], operator = process.argv[3];
const ko = require(path.join(core, "libraries/knockout.min.js"));
const window = { confirm: () => true };
function load(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define: (names, factory) => {
            if (typeof names === "function") { factory = names; names = []; }
            result = factory(...names.map(name => dependencies[name]));
        },
        window, Promise, JSON, Object, Array, Number
    }, { filename: file });
    return result;
}
async function main() {
    const numbers = load(path.join(operator, "models/numbers.js"), {});
    const i18n = { t: key => key, tOr: key => key };
    const results = load(path.join(core, "models/results.js"), { "models/i18n": i18n });
    let url, sent;
    const transport = {
        getJsonText: value => { url = value; return Promise.resolve({ ok: true, data: '{"records":{"page":1,"pageCount":1,"pageSize":10,"total":1,"items":[{"id":"id","version":9007199254740993}]}}' }); },
        postJsonText: (value, body) => { url = value; sent = body; return Promise.resolve({ ok: true, data: '{"id":"id","version":9007199254740994,"changed":true}' }); },
        post: value => { url = value; return Promise.resolve({ ok: true }); }
    };
    const api = load(path.join(operator, "models/datarecords.js"), { "models/http": transport, "models/results": results,
        "models/i18n": i18n, "modules/operator/models/numbers": numbers });
    const page = await api.list("a/b", 1, true);
    assert.match(url, /a%2Fb\/records\?page=1&deleted=true/);
    assert.equal(String(page.data.records.items[0].version), "9007199254740993");
    await api.save("a/b", 2, { amount: { kind: "number", value: numbers.raw("79228162514264337593543950335") } }, numbers.raw("9007199254740993"), "id");
    assert.match(sent, /"expectedVersion":9007199254740993/);
    assert.match(sent, /79228162514264337593543950335/);
    await api.hardDelete("a/b", "x/y");
    assert.match(url, /a%2Fb\/records\/x%2Fy\/hard\/delete/);

    const form = load(path.join(operator, "models/entityform.js"), { ko, "modules/operator/models/numbers": numbers });
    const pager = load(path.join(core, "models/pager.js"), { ko, "models/i18n": i18n });
    const session = { generation: ko.observable(1) };
    const editor = { entityId: ko.observable("model"), displayedVersion: ko.observable(1), isDirty: ko.observable(false),
        canRead: ko.observable(true), canWrite: ko.observable(true), canDelete: ko.observable(true),
        canManageDeleted: ko.observable(true), recordsEditing: ko.observable(false),
        dataFields: ko.observableArray([{ name: ko.observable("id"), type: ko.observable("text"), required: ko.observable(true) },
            { name: ko.observable("amount"), type: ko.observable("number"), required: ko.observable(false) }]) };
    let saves = [], readCalls = 0, resolveHistory;
    const service = {
        list: () => Promise.resolve({ ok: true, data: { records: { page: 1, pageCount: 1, pageSize: 10, total: 1,
            items: [{ id: "record", version: 2, modelVersion: 1 }] } } }),
        history: () => Promise.resolve({ ok: true, data: { versions: [{ id: "record", version: 2, modelVersion: 1 }, { id: "record", version: 1, modelVersion: 1 }] } }),
        get: (model, id, version) => { readCalls++; return Promise.resolve({ ok: true, data: { id, version, modelVersion: 1,
            values: { id: { kind: "text", value: "private" }, amount: { kind: "number", value: numbers.raw("9007199254740993") } } } }); },
        save: (...args) => { saves.push(args); return Promise.resolve({ ok: true, data: { id: "record", version: 3, changed: true } }); },
        remove: () => Promise.resolve({ ok: true }), restore: () => Promise.resolve({ ok: true }),
        hardDelete: () => Promise.resolve({ ok: true })
    };
    const ViewModel = load(path.join(operator, "viewmodels/datarecords.js"), { ko, "models/session": session, "models/i18n": i18n,
        "models/pager": pager, "modules/operator/models/datarecords": service, "modules/operator/models/numbers": numbers,
        "modules/operator/models/entityform": form });
    const model = new ViewModel(editor);
    await new Promise(resolve => setImmediate(resolve));
    model.newRecord();
    assert.equal(editor.recordsEditing(), true);
    model.form.ports()[0].text("new");
    await model.save();
    assert.equal(saves[0][3], 0);
    assert.equal(saves[0][4], null);
    assert.equal(String(model.recordVersion()), "3");
    model.cancel();
    await model.open({ id: "record", version: 2 });
    model.form.ports()[1].text("79228162514264337593543950335");
    window.confirm = () => false;
    assert.equal(editor.recordsGuard.confirm(), false);
    model.showDeleted(true);
    assert.equal(model.showDeleted(), false);
    window.confirm = () => true;
    await model.save();
    assert.equal(String(saves[1][3]), "2");
    assert.equal(saves[1][4], "record");
    editor.displayedVersion(2);
    assert.equal(model.canEdit(), false);
    model.cancel();
    service.history = () => new Promise(resolve => { resolveHistory = resolve; });
    const pending = model.open({ id: "record", version: 2 });
    await new Promise(resolve => setImmediate(resolve));
    session.generation(2);
    resolveHistory({ ok: true, data: { versions: [] } });
    await pending;
    assert.equal(readCalls, 1);
    assert.equal(model.payload(), "{}");
    assert.equal(model.opened(), false);
    model.dispose();
    assert.equal(editor.recordsGuard, null);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
