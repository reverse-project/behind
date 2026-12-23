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
    const api = moduleOf("models/propertymanager.js", { "models/http": http });
    await api.list(2, "a & b");
    await api.list(1, "", "#");
    await api.update("id", { expectedVersion: 4 });
    assert.equal(calls[0][1], "/fansub/manage/intellectual-properties?page=2&search=a%20%26%20b");
    assert.equal(calls[1][1], "/fansub/manage/intellectual-properties?page=1&search=&letter=%23");
    assert.equal(calls[2][1], "/fansub/manage/intellectual-properties/id");
    assert.equal(calls[2][2].expectedVersion, 4);
    await api.list(1, "", "#", true);
    await api.lifecycle("id", "hard/delete", 4, 9);
    assert.equal(calls[3][1], "/fansub/manage/intellectual-properties?page=1&search=&letter=%23&deleted=true");
    assert.equal(calls[4][0], "post");
    assert.equal(calls[4][1], "/fansub/manage/intellectual-properties/id/hard/delete/observed");
    assert.equal(calls[4][2].expectedVersion, 4);
    assert.equal(calls[4][2].expectedLifecycleToken, 9);

    const session = { generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => grant === "FanSubCatalogManagement.Write" && session.grants().includes("write")
            || grant === "FanSubCatalogManagement.Delete" && session.grants().includes("delete")
            || grant === "RawDatabase.Manage" && session.grants().includes("manage") };
    const locale = { current: ko.observable(null) };
    const item = {
        id: "id", version: 4, name: "Original", description: "Description",
        isDeleted: false, lifecycleToken: 9
    };
    let pending = null;
    let refreshFails = false;
    let result = { ok: true };
    const deletedRequests = [];
    api.list = (page, search, letter, deleted) => {
        calls.push(["list", page, search, letter]);
        deletedRequests.push(deleted);
        if (pending) { return new Promise(resolve => { pending.resolve = resolve; }); }
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } :
            { ok: true, data: { items: { items: [item], page, pageCount: 2, total: 2 } } });
    };
    api.create = draft => { calls.push(["create", draft]); return Promise.resolve(result); };
    api.update = (id, draft) => { calls.push(["update", id, draft]); return Promise.resolve(result); };
    const common = moduleOf("models/catalogmanager.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale
    });
    const Manager = moduleOf("components/propertymanager.js", {
        ko,
        "modules/fansub/models/catalogmanager": common, "modules/fansub/models/propertymanager": api,
        "text!modules/fansub/components/propertymanager.html": ""
    }).viewModel;
    const manager = new Manager();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.ready(), true);
    assert.equal(manager.formOpen(), false);
    session.grants(["write", "delete", "manage"]);
    await new Promise(resolve => setImmediate(resolve));
    await manager.find();
    await manager.lifecycle(item, "delete");
    const lifecycleRequest = calls.find(call => call[0] === "post"
        && call[1] === "/fansub/manage/intellectual-properties/id/delete/observed");
    assert.ok(lifecycleRequest);
    assert.equal(lifecycleRequest[2].expectedVersion, 4);
    assert.equal(lifecycleRequest[2].expectedLifecycleToken, 9);
    await manager.toggleDeleted();
    assert.equal(manager.showDeleted(), true);
    assert.equal(deletedRequests.at(-1), true);
    await manager.toggleDeleted();
    assert.equal(manager.showDeleted(), false);
    session.grants(["write"]);
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.worksHref({ id: "property/id", name: "Series & film" }),
        "#/manage/fansub/intellectual-properties/property%2Fid/works?propertyName=Series%20%26%20film");
    assert.equal(manager.detailHref({ id: "property/id", name: "Series & film" }, "aliases"),
        "#/manage/fansub/intellectual-properties/property%2Fid/aliases?propertyName=Series%20%26%20film");
    await manager.chooseLetter("A");
    assert.equal(manager.letter(), "A");
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 1, "", "A"]);
    await manager.chooseLetter("");
    manager.newProperty();
    assert.equal(manager.formOpen(), true);
    manager.name("  New name  ");
    manager.description("Text");
    await manager.save();
    assert.equal(calls.find(call => call[0] === "create")[1].name, "New name");
    manager.select(item);
    manager.name("Edited");
    confirm = false;
    await manager.go(2);
    assert.equal(manager.selected(), item);
    assert.equal(manager.name(), "Edited");
    confirm = true;
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await manager.save();
    assert.equal(calls.find(call => call[0] === "update")[2].expectedVersion, 4);
    assert.equal(manager.error(), "fansub.properties.conflict");
    assert.equal(manager.name(), "Edited");
    result = { ok: false, status: 0 };
    await manager.save();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.uncertain");
    await manager.find();
    manager.select(item);
    result = { ok: true };
    refreshFails = true;
    await manager.save();
    assert.equal(manager.ready(), false);
    assert.equal(manager.canProceed(), false);
    assert.equal(manager.error(), "fansub.properties.refreshFailed");
    refreshFails = false;
    manager.search("  test  ");
    await manager.find();
    await manager.go(2);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 2, "test", ""]);
    pending = {};
    const previous = manager.find();
    session.generation(2);
    pending.resolve({ ok: true, data: { items: { items: [item], page: 1, pageCount: 1 } } });
    await previous;
    assert.equal(manager.ready(), false);
    assert.equal(manager.items().items.length, 0);
    pending = null;
    await manager.find();
    manager.select(item);
    locale.current("hu-HU");
    assert.equal(manager.selected(), null);
    session.grants([]);
    await manager.find();
    assert.equal(manager.error(), "fansub.properties.denied");
    manager.dispose();

    session.grants(["write"]);
    const saved = {
        id: "saved/id", version: 5, name: "Saved", description: "",
        isDeleted: false, lifecycleToken: 0
    };
    let listCalls = [];
    api.list = (page, search) => {
        listCalls.push([page, search]);
        const found = search === "Saved" && page === 1;
        return Promise.resolve({ ok: true, data: { items: {
            items: found ? [saved] : [], page, pageCount: 200, total: found ? 1 : 0
        } } });
    };
    api.create = () => Promise.resolve({ ok: true, data: { id: saved.id, version: saved.version } });
    const journey = new Manager();
    await new Promise(resolve => setImmediate(resolve));
    journey.search("filter");
    await journey.find();
    journey.name("Saved");
    assert.equal(journey.dirty(), true);
    listCalls = [];
    await journey.save();
    assert.equal(journey.selected(), saved);
    assert.equal(journey.search(), "Saved");
    assert.equal(journey.items().page, 1);
    assert.equal(journey.canProceed(), true);
    assert.deepEqual(listCalls, [[1, "filter"], [1, "Saved"]]);
    journey.name("Changed");
    assert.equal(journey.canProceed(), false);
    journey.name("Saved");
    assert.equal(journey.canProceed(), true);
    journey.newProperty();
    api.create = () => Promise.resolve({ ok: true, data: { id: saved.id, version: 6 } });
    journey.name("Saved");
    listCalls = [];
    await journey.save();
    assert.deepEqual(listCalls, [[1, "Saved"]]);
    assert.equal(journey.selected(), null);
    assert.equal(journey.canProceed(), false);
    assert.equal(journey.notice(), "fansub.journey.savedNotVisible");
    assert.equal(journey.search(), "Saved");
    assert.equal(journey.items().pageCount, 200);
    api.create = () => Promise.resolve({ stale: true, ok: false });
    journey.name("Saved");
    await journey.save();
    assert.equal(journey.ready(), false);
    assert.equal(journey.canProceed(), false);
    assert.equal(journey.error(), "fansub.properties.uncertain");
    journey.dispose();

    let resolveSearch;
    let searching = false;
    api.list = (page, search) => {
        if (searching && search === "Saved") {
            return new Promise(resolve => { resolveSearch = resolve; });
        }
        return Promise.resolve({ ok: true, data: { items: { items: [], page, pageCount: 2, total: 1 } } });
    };
    api.create = () => Promise.resolve({ ok: true, data: { id: saved.id, version: saved.version } });
    const interrupted = new Manager();
    await new Promise(resolve => setImmediate(resolve));
    interrupted.name("Saved");
    searching = true;
    const saving = interrupted.save();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(typeof resolveSearch, "function");
    session.grants([]);
    resolveSearch({ ok: true, data: { items: { items: [saved], page: 1, pageCount: 2, total: 1 } } });
    await saving;
    assert.equal(interrupted.selected(), null);
    assert.equal(interrupted.canProceed(), false);
    interrupted.dispose();

    session.grants(["write"]);
    let searchFailure = null;
    api.list = (page, search) => {
        if (searchFailure && search === "Saved") {
            return searchFailure === "throw" ? Promise.reject(new Error("offline"))
                : Promise.resolve(searchFailure);
        }
        return Promise.resolve({ ok: true, data: { items: {
            items: search === "" ? [saved] : [], page, pageCount: 1, total: 1
        } } });
    };
    api.update = () => Promise.resolve({ ok: true, data: { id: saved.id, version: 6 } });
    const failedRecovery = new Manager();
    await new Promise(resolve => setImmediate(resolve));
    failedRecovery.select(saved);
    assert.equal(failedRecovery.canProceed(), true);
    for (const failure of ["throw", { ok: false, status: 403 }, { ok: false, stale: true }]) {
        searchFailure = failure;
        await failedRecovery.save();
        assert.equal(failedRecovery.ready(), false);
        assert.equal(failedRecovery.canProceed(), false);
        assert.equal(failedRecovery.error(), "fansub.properties.refreshFailed");
        assert.equal(failedRecovery.notice(), "fansub.journey.savedNotVisible");
        searchFailure = null;
        await failedRecovery.find();
        failedRecovery.select(saved);
        assert.equal(failedRecovery.canProceed(), true);
    }
    failedRecovery.dispose();

    const markup = fs.readFileSync(path.join(root, "components/propertymanager.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "models/catalogmanager.js"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.properties\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
