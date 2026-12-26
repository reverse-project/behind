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
    let httpResponse = { ok: true, data: { genres: { items: [], page: 1, pageCount: 0, total: 0 } } };
    const http = {
        get: url => { calls.push(["get", url]); return Promise.resolve(httpResponse); },
        post: (url, body) => { calls.push(["post", url, body]); return Promise.resolve({ ok: true }); }
    };
    const api = moduleOf("models/genremanager.js", { "models/http": http });
    const base = "/fansub/manage/genres";
    await api.list(2, "a & /genre");
    await api.list(1, "slice of life");
    await api.create({ name: "Comedy" });
    await api.update("genre /id", { name: "Drama", expectedVersion: 7 });
    await api.list(1, "deleted genres", true);
    await api.lifecycle("genre /id", "hard/delete", 7, 4);
    assert.equal(calls[0][1], base + "?page=2&search=a%20%26%20%2Fgenre");
    assert.equal(calls[1][1], base + "?page=1&search=slice%20of%20life");
    assert.deepEqual(calls[2], ["post", base, { name: "Comedy" }]);
    assert.deepEqual(calls[3], ["post", base + "/genre%20%2Fid", { name: "Drama", expectedVersion: 7 }]);
    assert.equal(calls[4][1], base + "?page=1&search=deleted%20genres&deleted=true");
    assert.equal(calls[5][0], "post");
    assert.equal(calls[5][1], base + "/genre%20%2Fid/hard/delete/observed");
    assert.equal(calls[5][2].expectedVersion, 7);
    assert.equal(calls[5][2].expectedLifecycleToken, 4);

    const genres = { items: [{ id: "genre-1", name: "Comedy", version: 3 }], page: 2, pageCount: 4, total: 31 };
    httpResponse = { ok: true, status: 200, data: { genres } };
    const mapped = await api.list(2, "");
    assert.equal(mapped.data.items, genres);
    assert.equal(mapped.ok, true);
    assert.equal(mapped.status, 200);
    for (const response of [
        { ok: false, status: 403, data: { reason: "denied" } },
        { ok: false, status: 500, data: { reason: "failed" } },
        { ok: true, stale: true, data: { genres } }
    ]) {
        httpResponse = response;
        assert.equal(await api.list(1, ""), response, "failed and stale responses pass through unchanged");
    }
    httpResponse = { ok: true, data: {} };
    await assert.rejects(api.list(1, ""), /Invalid genre list response/);

    let listedDeleted = false;
    const session = {
        generation: ko.observable(1),
        grants: ko.observable(["write", "delete", "manage"]),
        hasGrant: grant => grant === "FanSubCatalogManagement.Write" && session.grants().includes("write")
            || grant === "FanSubCatalogManagement.Delete" && session.grants().includes("delete")
            || grant === "RawDatabase.Manage" && session.grants().includes("manage")
    };
    const locale = { current: ko.observable(null) };
    const item = { id: "genre-1", version: 7, name: "Original", isDeleted: false, lifecycleToken: 0 };
    let pendingList = null;
    let pendingWrite = null;
    let refreshFails = false;
    let staleList = false;
    let result = { ok: true };
    api.list = (page, search, deleted) => {
        calls.push(deleted ? ["list", page, search, true] : ["list", page, search]);
        if (pendingList) { return new Promise(resolve => { pendingList.resolve = resolve; }); }
        if (staleList) { return Promise.resolve({ ok: true, stale: true, data: { items: { items: [item], page, pageCount: 1 } } }); }
        const items = deleted
            ? listedDeleted ? [{ ...item, isDeleted: true, lifecycleToken: 1 }] : []
            : listedDeleted ? [] : [item];
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } :
            { ok: true, data: { items: { items, page, pageCount: 3, total: 9 } } });
    };
    api.create = draft => {
        calls.push(["create", draft]);
        return pendingWrite ? new Promise(resolve => { pendingWrite.resolve = resolve; }) : Promise.resolve(result);
    };
    api.update = (id, draft) => { calls.push(["update", id, draft]); return Promise.resolve(result); };
    api.lifecycle = (id, action, version, lifecycleToken) => {
        calls.push(["lifecycle", id, action, version, lifecycleToken]);
        listedDeleted = action === "delete";
        return Promise.resolve(result);
    };
    const common = moduleOf("models/catalogmanager.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session, "models/contentlocale": locale
    });
    const Manager = moduleOf("components/genremanager.js", {
        ko, "modules/fansub/models/catalogmanager": common, "modules/fansub/models/genremanager": api,
        "text!modules/fansub/components/genremanager.html": ""
    }).viewModel;
    const manager = new Manager();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.ready(), true);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 1, ""]);

    manager.search("  action & comedy  ");
    await manager.find();
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 1, "action & comedy"]);
    await manager.go(2);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 2, "action & comedy"]);

    manager.name("  " + "x".repeat(100) + "  ");
    await manager.save();
    let create = calls.filter(call => call[0] === "create").at(-1);
    assert.deepEqual({ ...create[1] }, { name: "x".repeat(100) });
    assert.equal(Object.keys(create[1]).length, 1);
    assert.equal(manager.ready(), true);
    assert.equal(manager.selected(), null);
    assert.equal(manager.name(), "");

    const createCount = calls.filter(call => call[0] === "create").length;
    for (const invalid of ["   ", "x".repeat(101)]) {
        manager.name(invalid);
        await manager.save();
        assert.equal(manager.error(), "fansub.genres.invalid");
        assert.equal(calls.filter(call => call[0] === "create").length, createCount);
    }

    manager.select(item);
    manager.name("  Updated genre  ");
    confirm = false;
    assert.equal(manager.canLeave(), false);
    await manager.go(3);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 2, "action & comedy"]);
    assert.equal(manager.selected(), item);
    assert.equal(manager.name(), "  Updated genre  ");
    confirm = true;
    manager.newGenre();
    assert.equal(manager.selected(), null);
    assert.equal(manager.name(), "");
    manager.select(item);
    manager.name("  Updated genre  ");

    result = { ok: false, status: 400 };
    await manager.save();
    let update = calls.filter(call => call[0] === "update").at(-1);
    assert.equal(update[1], item.id);
    assert.deepEqual({ ...update[2] }, { name: "Updated genre", expectedVersion: 7 });
    assert.equal(Object.keys(update[2]).length, 2);
    assert.equal(manager.error(), "fansub.genres.invalid");
    assert.equal(manager.name(), "  Updated genre  ");

    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await manager.save();
    assert.equal(manager.error(), "fansub.properties.conflict");
    assert.equal(manager.name(), "  Updated genre  ");
    result = { ok: false, status: 403 };
    await manager.save();
    assert.equal(manager.error(), "fansub.properties.denied");
    result = { ok: false, status: 0 };
    await manager.save();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.uncertain");
    result = { ok: true };

    await manager.find();
    manager.select(item);
    manager.name("Changed before refresh");
    refreshFails = true;
    await manager.save();
    assert.equal(manager.error(), "fansub.properties.refreshFailed");
    assert.equal(manager.ready(), false);
    assert.equal(manager.items().items.length, 0);
    assert.equal(manager.selected(), null);
    refreshFails = false;
    await manager.find();
    await manager.go(2);

    result = { ok: true, stale: true };
    manager.name("Keep this edit");
    const listCountBeforeStaleSave = calls.filter(call => call[0] === "list").length;
    await manager.save();
    assert.equal(manager.name(), "Keep this edit");
    assert.equal(manager.ready(), true);
    assert.equal(calls.filter(call => call[0] === "list").length, listCountBeforeStaleSave);
    result = { ok: true };

    staleList = true;
    await manager.find();
    assert.equal(manager.ready(), false);
    assert.equal(manager.items().items.length, 0);
    staleList = false;
    await manager.find();

    pendingList = {};
    const previous = manager.find();
    session.generation(2);
    pendingList.resolve({ ok: true, data: { items: { items: [item], page: 1, pageCount: 1 } } });
    await previous;
    assert.equal(manager.ready(), false);
    assert.equal(manager.items().items.length, 0);
    pendingList = null;
    await manager.find();

    pendingWrite = {};
    manager.name("Save from old identity");
    const saving = manager.save();
    session.generation(3);
    pendingWrite.resolve({ ok: true });
    await saving;
    assert.equal(manager.ready(), false);
    assert.equal(manager.name(), "");
    pendingWrite = null;

    await manager.find();
    manager.select(item);
    locale.current("hu-HU");
    assert.equal(manager.selected(), null);
    assert.equal(manager.ready(), false);
    await manager.find();
    manager.select(item);
    await manager.lifecycle(item, "delete");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1),
        ["lifecycle", item.id, "delete", item.version, item.lifecycleToken]);
    assert.equal(manager.items().items.length, 0);
    await manager.toggleDeleted();
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1),
        ["list", 1, "action & comedy", true]);
    const deletedItem = manager.items().items[0];
    assert.equal(deletedItem.isDeleted, true);
    assert.equal(deletedItem.lifecycleToken, 1);
    await manager.lifecycle(deletedItem, "restore");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1),
        ["lifecycle", item.id, "restore", item.version, 1]);
    assert.equal(manager.items().items.length, 0);
    await manager.toggleDeleted();
    manager.select(manager.items().items[0]);
    session.grants([]);
    assert.equal(manager.selected(), null);
    assert.equal(manager.ready(), false);
    await manager.find();
    assert.equal(manager.error(), "fansub.properties.denied");
    manager.dispose();
    session.grants(["write"]);

    assert.equal(moduleOf("controllers/genremanager.js", {
        "modules/fansub/controllers/admin": { subpage: page => page }
    }), "genres");

    const markup = fs.readFileSync(path.join(root, "components/genremanager.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/genremanager.js"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.genres\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
    }
    assert.match(fs.readFileSync(path.join(root, "views/genremanager.html"), "utf8"), /<fansub-genre-manager\b/);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
