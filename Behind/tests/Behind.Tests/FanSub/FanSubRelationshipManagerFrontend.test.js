const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));
let confirm = true;
function moduleOf(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => dependencies[name])); },
        Promise, encodeURIComponent, window: { confirm: () => confirm }
    });
    return result;
}
async function main() {
    const calls = [];
    const http = {
        get: url => { calls.push(["get", url]); return Promise.resolve({ ok: true }); },
        post: (url, body) => { calls.push(["post", url, body]); return Promise.resolve({ ok: true }); }
    };
    const api = moduleOf("models/relationshipmanager.js", { "models/http": http });
    const propertyId = "72659bbf-fadd-4af4-9bcb-55a8ce2bf94b";
    const workId = "30a6dd8c-71b6-4463-8de6-9344e38969d3";
    const otherId = "bfde43d4-3343-4f89-9f32-987c0e0fc788";
    const base = "/fansub/manage/works/" + workId + "/relationships";
    await api.list(workId, 2);
    await api.works(3, "a & b");
    await api.create(workId, otherId, { kind: 1 });
    await api.update(otherId, workId, "relation-id", { kind: 2, expectedVersion: 4 });
    assert.equal(calls[0][1], base + "?page=2&search=");
    assert.equal(calls[1][1], "/fansub/manage/works?page=3&search=a%20%26%20b");
    assert.equal(calls[2][1], base + "/" + otherId);
    assert.equal(calls[3][1], "/fansub/manage/works/" + otherId + "/relationships/" + workId + "/relation-id");
    assert.equal(calls[3][2].expectedVersion, 4);
    await api.list(workId, 3, "other & one", "0");
    assert.equal(calls[4][1], base + "?page=3&search=other%20%26%20one&kind=0");

    const session = { generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => grant === "FanSubCatalogManagement.Write" && session.grants().includes("write") };
    const locale = { current: ko.observable(null) };
    const item = { id: "relation-id", sourceWorkId: otherId, sourceWorkName: "Other",
        targetWorkId: workId, targetWorkName: "Current", kind: 1, version: 4 };
    const target = { id: otherId, intellectualPropertyName: "Property", name: "Other" };
    let pending = null;
    let refreshFails = false;
    let result = { ok: true };
    const page = (items, number = 1) => ({ items, page: number, pageCount: 2, total: 3 });
    let listSearch, listKind;
    api.list = (owner, number, search, kind) => {
        listSearch = search;
        listKind = kind;
        calls.push(["list", owner, number]);
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } :
            { ok: true, data: { items: page([item], number) } });
    };
    api.works = (number, search) => {
        calls.push(["works", number, search]);
        if (pending) { return new Promise(resolve => { pending.resolve = resolve; }); }
        return Promise.resolve({ ok: true, data: { items: page([{ id: workId, name: "Current" }, target], number) } });
    };
    api.create = (source, targetId, draft) => {
        calls.push(["create", source, targetId, draft]); return Promise.resolve(result);
    };
    api.update = (source, targetId, id, draft) => {
        calls.push(["update", source, targetId, id, draft]); return Promise.resolve(result);
    };
    const Manager = moduleOf("components/relationshipmanager.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session, "models/contentlocale": locale,
        "modules/fansub/models/relationshipmanager": api,
        "text!modules/fansub/components/relationshipmanager.html": ""
    }).viewModel;
    const manager = new Manager({ propertyId, workId });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.ready(), true);
    assert.equal(manager.sourceName(), "Current");
    manager.relationshipSearch("  other  ");
    manager.relationshipKind("2");
    await manager.findRelationships();
    assert.equal(listSearch, "other");
    assert.equal(listKind, "2");
    await manager.go(2);
    assert.equal(listSearch, "other");
    assert.equal(listKind, "2");
    manager.select(item);
    manager.kind("3");
    manager.relationshipSearch("different");
    confirm = false;
    await manager.findRelationships();
    assert.equal(listSearch, "other");
    assert.equal(manager.selected(), item);
    confirm = true;
    manager.relationshipSearch("");
    manager.relationshipKind("");
    await manager.findRelationships();
    assert.equal(listSearch, "");
    assert.equal(listKind, "");
    manager.search("  other  ");
    await manager.findTargets(1, true);
    assert.deepEqual(calls.filter(call => call[0] === "works").at(-1), ["works", 1, "other"]);
    assert.equal(manager.choices().items.length, 1);
    manager.search("not yet applied");
    await manager.findTargets(2, false);
    assert.deepEqual(calls.filter(call => call[0] === "works").at(-1), ["works", 2, "other"]);
    manager.chooseTarget({ id: workId.toUpperCase() });
    assert.equal(manager.target(), null);
    manager.chooseTarget(target);
    manager.kind("6");
    await manager.save();
    assert.equal(manager.error(), "fansub.relationships.invalid");
    assert.equal(calls.filter(call => call[0] === "create").length, 0);
    manager.kind("5");
    confirm = false;
    assert.equal(manager.canLeave(), false);
    manager.select(item);
    assert.equal(manager.selected(), null);
    confirm = true;
    await manager.save();
    const created = calls.find(call => call[0] === "create");
    assert.equal(created[1], workId);
    assert.equal(created[2], otherId);
    assert.equal(created[3].kind, 5);
    manager.select(item);
    manager.kind("3");
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await manager.save();
    const update = calls.find(call => call[0] === "update");
    assert.equal(update[1], otherId);
    assert.equal(update[2], workId);
    assert.equal(update[3], item.id);
    assert.equal(update[4].kind, 3);
    assert.equal(update[4].expectedVersion, 4);
    assert.equal(manager.error(), "fansub.properties.conflict");
    result = { ok: false, status: 409, data: { reason: "duplicate" } };
    await manager.save();
    assert.equal(manager.error(), "fansub.properties.rejected");
    result = { ok: false, status: 0 };
    await manager.save();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.uncertain");
    await manager.reload();
    manager.select(item);
    result = { ok: true };
    refreshFails = true;
    await manager.save();
    assert.equal(manager.error(), "fansub.properties.refreshFailed");
    assert.equal(manager.ready(), false);
    refreshFails = false;
    await manager.reload();
    await manager.go(2);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", workId, 2]);
    pending = {};
    const oldSearch = manager.findTargets(1, true);
    locale.current("hu-HU");
    pending.resolve({ ok: true, data: { items: page([target]) } });
    await oldSearch;
    assert.equal(manager.ready(), false);
    assert.equal(manager.choices().items.length, 0);
    pending = null;
    session.grants([]);
    await manager.reload();
    assert.equal(manager.error(), "fansub.properties.denied");
    manager.dispose();
    session.grants(["write"]);
    const invalid = new Manager({ propertyId, workId: "invalid" });
    assert.equal(invalid.error(), "fansub.units.invalidWork");
    invalid.dispose();

    assert.equal(moduleOf("controllers/relationshipmanager.js", {
        "modules/fansub/controllers/admin": { subpage: page => page }
    }), "relationships");
    const markup = fs.readFileSync(path.join(root, "components/relationshipmanager.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/relationshipmanager.js"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.relationships\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
        for (let kind = 0; kind < 6; kind++) {
            assert.ok(messages[manager.kindLabel(kind)], manager.kindLabel(kind));
        }
    }
    assert.match(fs.readFileSync(path.join(root, "components/workmanager.html"), "utf8"), /works\/.*\/relationships/);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
