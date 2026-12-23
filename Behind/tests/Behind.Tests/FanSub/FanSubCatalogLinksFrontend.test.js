const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));
let confirm = true;
function moduleOf(file, deps) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => deps[name])); },
        URL, Promise, encodeURIComponent, window: { confirm: () => confirm }
    });
    return result;
}
function settled() { return new Promise(resolve => setImmediate(resolve)); }
async function main() {
    const calls = [];
    const http = {
        get: url => { calls.push(["get", url]); return Promise.resolve({ ok: true }); },
        post: (url, body) => { calls.push(["post", url, body]); return Promise.resolve({ ok: true }); }
    };
    const api = moduleOf("models/cataloglinks.js", { "models/http": http });
    const id = "72659bbf-fadd-4af4-9bcb-55a8ce2bf94b";
    for (const url of ["javascript:alert(1)", "https://", "https://example.com\\@evil.com", "https://example.com/\nfoo", " https://example.com", "//example.com", "https://example.com:99999", "https://user:password@example.com"]) {
        assert.equal(api.validUrl(url), false, url);
        assert.equal(api.href(url), null, url);
    }
    assert.equal(api.validUrl("https://example.com/path?q=1"), true);
    assert.equal(api.href("http://example.com/"), "http://example.com/");
    await api.manage(2, id, 3, true);
    await api.manage(2, id, 1, false, "shop & buy", "0");
    await api.list("ip", id, 2);
    await api.lifecycle(id, "hard/delete", 7, 42);
    assert.equal(calls[0][1], "/fansub/manage/catalog-links?ownerScope=2&ownerId=" + id + "&page=3&deleted=true");
    assert.equal(calls[1][1], "/fansub/manage/catalog-links?ownerScope=2&ownerId=" + id + "&page=1&deleted=false&search=shop%20%26%20buy&kind=0");
    assert.equal(calls[2][1], "/fansub/catalog/ip/" + id + "/links?page=2");
    assert.equal(calls[3][1], "/fansub/manage/catalog-links/" + id + "/hard/delete/observed");
    assert.equal(calls[3][2].expectedVersion, 7);
    assert.equal(calls[3][2].expectedLifecycleToken, 42);

    const session = { generation: ko.observable(1), grants: ko.observable(["write", "delete", "raw"]),
        hasGrant: grant => session.grants().includes({ "FanSubCatalogManagement.Write": "write", "FanSubCatalogManagement.Delete": "delete", "RawDatabase.Manage": "raw" }[grant]) };
    const locale = { current: ko.observable(null) };
    const deps = { ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale, "modules/fansub/models/cataloglinks": api,
        "text!modules/fansub/components/cataloglinksmanager.html": "", "text!modules/fansub/components/cataloglinks.html": "" };
    const item = { id, version: 7, lifecycleToken: 42, ownerScope: 0, ownerId: id, kind: 1, label: "Shop", url: "https://example.com", isDeleted: false };
    let collection = { items: [item], page: 1, pageCount: 2, total: 2 };
    let nextManage;
    let refreshFails = false;
    api.manage = (scope, owner, page, deleted, search, kind) => {
        calls.push(["manage", scope, owner, page, deleted, search, kind]);
        if (nextManage) { return new Promise(resolve => { nextManage.resolve = resolve; }); }
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } : { ok: true, data: { items: { ...collection, page } } });
    };
    api.create = draft => { calls.push(["create", draft]); return Promise.resolve({ ok: true }); };
    api.update = (key, draft) => { calls.push(["update", key, draft]); return Promise.resolve({ ok: true }); };
    let lifecycleResult = { ok: true };
    api.lifecycle = (key, action, version, lifecycleToken) => {
        calls.push(["lifecycle", key, action, version, lifecycleToken]);
        return Promise.resolve(lifecycleResult);
    };
    const Manager = moduleOf("components/cataloglinksmanager.js", deps).viewModel;
    let childGuard;
    const parentBusy = ko.observable(false);
    const manager = new Manager({ ownerScope: 0, ownerId: id, parentBusy,
        registerChildGuard: guard => { childGuard = guard; return () => { childGuard = null; }; } });
    await settled();
    assert.equal(manager.ready(), true);
    assert.equal(calls.filter(call => call[0] === "manage").at(-1)[1], 0);
    parentBusy(true);
    assert.equal(childGuard(), false);
    parentBusy(false);
    manager.label("Unsaved");
    manager.search("  Shop & more  ");
    manager.kindFilter("1");
    confirm = false;
    assert.equal(childGuard(), false);
    await manager.load(2);
    assert.equal(manager.label(), "Unsaved");
    const callsBeforeFind = calls.length;
    await manager.find();
    assert.equal(calls.length, callsBeforeFind);
    confirm = true;
    await manager.find();
    assert.deepEqual(calls.filter(call => call[0] === "manage").at(-1).slice(3), [1, false, "Shop & more", "1"]);
    manager.search("unapplied");
    await manager.load(2);
    assert.equal(manager.items().page, 2);
    assert.deepEqual(calls.filter(call => call[0] === "manage").at(-1).slice(3), [2, false, "Shop & more", "1"]);
    manager.label("Example"); manager.url("javascript:alert(1)");
    await manager.save();
    assert.equal(calls.filter(call => call[0] === "create").length, 0);
    assert.equal(manager.error(), "fansub.catalogLinks.invalid");
    manager.url("https://example.org");
    await manager.save();
    assert.equal(calls.find(call => call[0] === "create")[1].ownerScope, 0);
    assert.deepEqual(calls.filter(call => call[0] === "manage").at(-1).slice(3), [2, false, "Shop & more", "1"]);
    manager.select(item);
    manager.label("New");
    await manager.save();
    assert.equal(calls.find(call => call[0] === "update")[2].expectedVersion, 7);
    manager.select(item);
    lifecycleResult = { ok: false, status: 409 };
    await manager.lifecycle("delete");
    assert.equal(manager.error(), "fansub.catalogLinks.conflict");
    assert.equal(manager.selected(), null);
    lifecycleResult = { ok: true };
    manager.select(item);
    await manager.lifecycle("delete");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1).slice(3), [7, 42]);
    manager.deleted(true);
    collection = { ...collection, items: [{ ...item, isDeleted: true, version: 8, lifecycleToken: 49 }] };
    await manager.load(1);
    manager.select(collection.items[0]);
    await manager.lifecycle("restore");
    assert.equal(calls.filter(call => call[0] === "lifecycle").at(-1)[2], "restore");
    assert.equal(calls.filter(call => call[0] === "lifecycle").at(-1)[4], 49);
    manager.select(collection.items[0]);
    await manager.lifecycle("hard/delete");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1).slice(3), [8, 49]);
    manager.select(collection.items[0]);
    session.grants(["write", "delete"]);
    assert.equal(manager.deleted(), false);
    const beforeDeniedAction = calls.filter(call => call[0] === "lifecycle").length;
    await manager.lifecycle("restore");
    assert.equal(calls.filter(call => call[0] === "lifecycle").length, beforeDeniedAction);
    session.grants(["write", "delete", "raw"]);
    manager.deleted(false);
    manager.ownerId(id);
    await manager.load(1);
    manager.select(item);
    refreshFails = true;
    await manager.save();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.catalogLinks.refreshFailed");
    refreshFails = false;
    nextManage = {};
    const old = manager.load(1);
    session.generation(2);
    assert.equal(manager.busy(), false);
    nextManage.resolve({ ok: true, data: { items: collection } });
    await old;
    assert.equal(manager.items().items.length, 0);
    nextManage = null;
    manager.ownerId(id);
    await manager.load(1);
    manager.select(item);
    locale.current("en-US");
    assert.equal(manager.selected(), null);
    assert.equal(manager.items().items.length, 0);
    manager.ownerId(id);
    nextManage = {};
    const oldOwner = manager.load(1);
    manager.ownerScope("2");
    nextManage.resolve({ ok: true, data: { items: collection } });
    await oldOwner;
    assert.equal(manager.items().items.length, 0);
    nextManage = null;
    session.grants([]);
    await manager.load(1);
    assert.equal(manager.busy(), false);
    assert.equal(manager.error(), "fansub.catalogLinks.denied");
    manager.dispose();
    assert.equal(childGuard, null);
    session.grants(["write"]);
    for (const scope of [1, 2, 3]) {
        const embedded = new Manager({ ownerScope: scope, ownerId: id, parentBusy: ko.observable(false), registerChildGuard: () => () => {} });
        await settled();
        assert.equal(calls.filter(call => call[0] === "manage").at(-1)[1], scope);
        embedded.dispose();
    }
    for (const [component, scope] of [["propertymanager", 0], ["workmanager", 1], ["unitmanager", 2], ["unitmanager", 3]]) {
        const markup = fs.readFileSync(path.join(root, "components", component + ".html"), "utf8");
        assert.match(markup, new RegExp("fansub-catalog-links-manager params=\"ownerScope: " + scope));
    }
    const unitManagerMarkup = fs.readFileSync(path.join(root, "components/unitmanager.html"), "utf8");
    assert.equal((unitManagerMarkup.match(/fansub\.catalogLinks\.editPart/g) || []).length, 2);

    const requests = [];
    api.list = (scope, owner, page) => new Promise(resolve => requests.push({ scope, owner, page, resolve }));
    const Public = moduleOf("components/cataloglinks.js", deps).viewModel;
    const view = new Public({ ownerId: id });
    assert.equal(requests[0].scope, "ip");
    assert.equal(view.title, "fansub.catalogLinks.title");
    locale.current("hu-HU");
    requests[1].resolve({ ok: true, data: { items: { ...collection, page: 1 } } });
    await settled();
    requests[0].resolve({ ok: true, data: { items: { ...collection, items: [] } } });
    await settled();
    assert.equal(view.items().items.length, 1);
    const page2 = view.load(2);
    assert.equal(requests[2].page, 2);
    requests[2].resolve({ ok: true, data: { items: { ...collection, page: 2 } } });
    await page2;
    assert.equal(view.items().page, 2);
    const failing = view.load(1);
    requests[3].resolve({ ok: false, status: 500 });
    await failing;
    assert.equal(view.error(), "fansub.catalogLinks.error");
    session.generation(3);
    assert.equal(view.items().items.length, 0);
    view.dispose();
    requests[4].resolve({ ok: true, data: { items: collection } });
    await settled();
    assert.equal(view.items().items.length, 0);

    const workId = "work-id";
    const unitId = "unit-id";
    const work = new Public({ ownerKind: "work", ownerId: workId, title: "fansub.catalogLinks.workTitle" });
    const unit = new Public({ ownerKind: "unit", ownerId: unitId, title: "fansub.catalogLinks.unitTitle" });
    assert.equal(requests[5].scope, "work");
    assert.equal(requests[5].owner, workId);
    assert.equal(requests[6].scope, "unit");
    assert.equal(requests[6].owner, unitId);
    assert.equal(work.title, "fansub.catalogLinks.workTitle");
    assert.equal(unit.title, "fansub.catalogLinks.unitTitle");
    session.grants(["read"]);
    assert.equal(requests[7].scope, "work");
    assert.equal(requests[8].scope, "unit");
    requests[5].resolve({ ok: true, data: { items: collection } });
    requests[6].resolve({ ok: true, data: { items: collection } });
    await settled();
    assert.equal(work.items().total, 0);
    assert.equal(unit.items().total, 0);
    requests[7].resolve({ ok: true, data: { items: collection } });
    requests[8].resolve({ ok: false, status: 403 });
    await settled();
    assert.equal(work.items().total, 2);
    assert.equal(unit.error(), "fansub.catalogLinks.denied");
    work.dispose();
    unit.dispose();

    moduleOf("controllers/reader.js", {
        ko, "controllers/controller": () => ({}), "text!modules/fansub/views/reader.html": "",
        "modules/fansub/viewmodels/reader": function () {}, "modules/fansub/components/favouritebutton": {},
        "modules/fansub/components/cataloglinks": { viewModel: Public, template: "" },
        "modules/fansub/components/releasearchive": { viewModel: function () {}, template: "" },
        "modules/fansub/components/authenticatedimage": { viewModel: function () {}, template: "" },
        "modules/fansub/components/deliverylist": { viewModel: function () {}, template: "" }
    });
    assert.equal(ko.components.isRegistered("fansub-catalog-links"), true);

    for (const name of ["cataloglinks", "cataloglinksmanager"]) {
        const markup = fs.readFileSync(path.join(root, "components", name + ".html"), "utf8");
        const script = fs.readFileSync(path.join(root, "components", name + ".js"), "utf8");
        const locales = ["en-US", "hu-HU"].map(lang => JSON.parse(fs.readFileSync(path.join(root, "locales", lang + ".json"), "utf8")).messages);
        for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
            assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
        }
        for (const match of (markup + script).matchAll(/['"](fansub\.catalogLinks\.[^'"]+)['"]/g)) {
            for (const translations of locales) { assert.ok(translations[match[1]], match[1]); }
        }
    }
    const markup = fs.readFileSync(path.join(root, "components/cataloglinks.html"), "utf8");
    assert.match(markup, /text: label/);
    assert.match(markup, /href: \$parent\.href\(url\)/);
    assert.match(markup, /rel="noopener noreferrer"/);
    for (const name of ["cataloglinks", "cataloglinksmanager", "catalogreleases"]) {
        const template = fs.readFileSync(path.join(root, "components", name + ".html"), "utf8");
        assert.match(template, /<!-- ko if: (?:items|pages)\(\)\.pageCount > 1 -->/);
        assert.doesNotMatch(template, /class="d-flex[^"]*"[^>]*visible:[^"]*pageCount/);
    }
    assert.match(fs.readFileSync(path.join(root, "views/catalog.html"), "utf8"), /<fansub-catalog-links/);
    const readerMarkup = fs.readFileSync(path.join(root, "views/reader.html"), "utf8");
    assert.match(readerMarkup, /ownerKind: 'work', ownerId: release\(\)\.workId/);
    assert.match(readerMarkup, /ownerKind: 'unit', ownerId: release\(\)\.workUnitId/);
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        assert.ok(messages["fansub.catalogLinks.workTitle"]);
        assert.ok(messages["fansub.catalogLinks.unitTitle"]);
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
