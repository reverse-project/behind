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
    const api = moduleOf("models/aliasmanager.js", { "models/http": http });
    const base = "/fansub/manage/catalog-aliases";
    await api.list(0, "owner &/id", 2);
    await api.list(1, "work-id", 3, "A & B", true);
    await api.lifecycle("alias /id", "delete", 4, 9);
    await api.create({ name: "Alias" });
    await api.update("alias /id", { name: "Updated", expectedVersion: 4 });
    assert.equal(calls[0][1], base + "?ownerScope=0&ownerId=owner%20%26%2Fid&page=2&search=");
    assert.equal(calls[1][1], base + "?ownerScope=1&ownerId=work-id&page=3&search=A%20%26%20B&deleted=true");
    assert.equal(calls[2][1], base + "/alias%20%2Fid/delete/observed");
    assert.equal(calls[2][2].expectedVersion, 4);
    assert.equal(calls[2][2].expectedLifecycleToken, 9);
    assert.deepEqual(calls[3], ["post", base, { name: "Alias" }]);
    assert.equal(calls[4][1], base + "/alias%20%2Fid");
    assert.equal(calls[4][2].expectedVersion, 4);

    const propertyId = "72659bbf-fadd-4af4-9bcb-55a8ce2bf94b";
    const workId = "30a6dd8c-71b6-4463-8de6-9344e38969d3";
    const session = { generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => grant === "FanSubCatalogManagement.Write" && session.grants().includes("write")
            || grant === "FanSubCatalogManagement.Delete" && session.grants().includes("delete")
            || grant === "RawDatabase.Manage" && session.grants().includes("manage") };
    const locale = { current: ko.observable(null) };
    const item = { id: "alias-id", version: 4, name: "Original", ownerId: "different-owner", ownerScope: 1,
        isDeleted: false, lifecycleToken: 0 };
    let pending = null;
    let refreshFails = false;
    let result = { ok: true };
    let isDeleted = false;
    let isPresent = true;
    let lifecycleToken = 0;
    api.list = (ownerScope, ownerId, page, search, deleted) => {
        calls.push(["list", ownerScope, ownerId, page, search, !!deleted]);
        if (pending) { return new Promise(resolve => { pending.resolve = resolve; }); }
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } : {
            ok: true,
            data: { items: { items: isPresent && !!deleted === isDeleted
                ? [{ ...item, isDeleted, lifecycleToken }] : [], page, pageCount: 2, total: isPresent ? 1 : 0 } }
        });
    };
    api.create = draft => { calls.push(["create", draft]); return Promise.resolve(result); };
    api.update = (id, draft) => { calls.push(["update", id, draft]); return Promise.resolve(result); };
    api.lifecycle = (id, action, version, token) => {
        calls.push(["lifecycle", id, action, version, token]);
        isDeleted = action !== "restore";
        lifecycleToken = token + 1;
        if (action === "hard/delete") { isPresent = false; }
        return Promise.resolve({ ok: true });
    };
    const common = moduleOf("models/catalogmanager.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session, "models/contentlocale": locale
    });
    const Manager = moduleOf("components/aliasmanager.js", {
        ko, "modules/fansub/models/catalogmanager": common, "modules/fansub/models/aliasmanager": api,
        "text!modules/fansub/components/aliasmanager.html": ""
    }).viewModel;

    const propertyManager = new Manager({ propertyId, propertyName: "Series & more" });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(propertyManager.ready(), true);
    assert.equal(propertyManager.lifecycleEnabled, true);
    assert.equal(propertyManager.propertyName, "Series & more");
    assert.equal(propertyManager.backUrl, "#/manage/fansub/intellectual-properties");
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 0, propertyId, 1, "", false]);
    propertyManager.name("  New alias  ");
    await propertyManager.save();
    assert.deepEqual({ ...calls.filter(call => call[0] === "create").at(-1)[1] }, {
        name: "New alias", ownerId: propertyId, ownerScope: 0
    });
    assert.equal("expectedVersion" in calls.filter(call => call[0] === "create").at(-1)[1], false);

    propertyManager.select(item);
    propertyManager.name("Changed");
    confirm = false;
    assert.equal(propertyManager.canLeave(), false);
    await propertyManager.go(2);
    assert.equal(propertyManager.selected(), item);
    assert.equal(propertyManager.name(), "Changed");
    confirm = true;
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await propertyManager.save();
    let update = calls.filter(call => call[0] === "update").at(-1);
    assert.equal(update[1], item.id);
    assert.deepEqual({ ...update[2] }, {
        name: "Changed", ownerId: propertyId, ownerScope: 0, expectedVersion: 4
    });
    assert.equal(propertyManager.error(), "fansub.properties.conflict");
    assert.equal(propertyManager.name(), "Changed");

    result = { ok: false, status: 0 };
    await propertyManager.save();
    assert.equal(propertyManager.ready(), false);
    assert.equal(propertyManager.error(), "fansub.properties.uncertain");
    await propertyManager.find();
    propertyManager.select(item);
    result = { ok: true };
    refreshFails = true;
    await propertyManager.save();
    assert.equal(propertyManager.error(), "fansub.properties.refreshFailed");
    assert.equal(propertyManager.ready(), false);
    refreshFails = false;
    await propertyManager.find();
    await propertyManager.go(2);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 0, propertyId, 2, "", false]);
    propertyManager.search("  Original  ");
    await propertyManager.find();
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 0, propertyId, 1, "Original", false]);
    await propertyManager.go(2);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 0, propertyId, 2, "Original", false]);

    session.grants(["write", "delete", "manage"]);
    await propertyManager.find();
    await propertyManager.lifecycle(propertyManager.items().items[0], "delete");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1),
        ["lifecycle", item.id, "delete", item.version, 0]);
    await propertyManager.toggleDeleted();
    assert.equal(propertyManager.showDeleted(), true);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 0, propertyId, 1, "Original", true]);
    const deletedItem = propertyManager.items().items[0];
    assert.equal(deletedItem.isDeleted, true);
    assert.equal(deletedItem.lifecycleToken, 1);
    await propertyManager.lifecycle(deletedItem, "restore");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1),
        ["lifecycle", item.id, "restore", item.version, 1]);
    await propertyManager.toggleDeleted();
    await propertyManager.lifecycle(propertyManager.items().items[0], "delete");
    await propertyManager.toggleDeleted();
    await propertyManager.lifecycle(propertyManager.items().items[0], "hard/delete");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1),
        ["lifecycle", item.id, "hard/delete", item.version, 3]);
    assert.equal(propertyManager.items().items.length, 0);
    isDeleted = false;
    isPresent = true;
    lifecycleToken = 0;
    session.grants(["write"]);

    const workManager = new Manager({ propertyId, workId, propertyName: "Series & more", workName: "Work / one" });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(workManager.workName, "Work / one");
    assert.equal(workManager.backUrl, "#/manage/fansub/intellectual-properties/" + propertyId
        + "/works?propertyName=Series%20%26%20more");
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 1, workId, 1, "", false]);
    workManager.name("   ");
    await workManager.save();
    assert.equal(workManager.error(), "fansub.aliases.invalid");
    workManager.name("x".repeat(201));
    await workManager.save();
    assert.equal(workManager.error(), "fansub.aliases.invalid");
    assert.equal(calls.filter(call => call[0] === "create").length, 1);
    workManager.name("Work alias");
    result = { ok: false, status: 400 };
    await workManager.save();
    assert.equal(workManager.error(), "fansub.aliases.invalid");
    result = { ok: true };
    await workManager.save();
    assert.deepEqual({ ...calls.filter(call => call[0] === "create").at(-1)[1] }, {
        name: "Work alias", ownerId: workId, ownerScope: 1
    });
    workManager.select(item);
    workManager.name("Edited work alias");
    await workManager.save();
    update = calls.filter(call => call[0] === "update").at(-1);
    assert.equal(update[1], item.id);
    assert.deepEqual({ ...update[2] }, {
        name: "Edited work alias", ownerId: workId, ownerScope: 1, expectedVersion: 4
    });

    pending = {};
    const previous = workManager.find();
    session.generation(2);
    pending.resolve({ ok: true, data: { items: { items: [item], page: 1, pageCount: 1 } } });
    await previous;
    assert.equal(workManager.ready(), false);
    assert.equal(workManager.items().items.length, 0);
    pending = null;
    await workManager.find();
    workManager.select(item);
    locale.current("hu-HU");
    assert.equal(workManager.selected(), null);
    assert.equal(workManager.ready(), false);
    pending = null;
    api.list = () => Promise.resolve({ ok: true, stale: true, data: { items: { items: [item], page: 1 } } });
    await workManager.find();
    assert.equal(workManager.ready(), false);
    api.list = (ownerScope, ownerId, page, search, deleted) => {
        calls.push(["list", ownerScope, ownerId, page, search, !!deleted]);
        return Promise.resolve({ ok: true, data: { items: { items: [item], page, pageCount: 1 } } });
    };
    await workManager.find();
    workManager.select(item);
    assert.equal(workManager.selected(), item);
    session.grants([]);
    assert.equal(workManager.selected(), null);
    assert.equal(workManager.ready(), false);
    await workManager.find();
    assert.equal(workManager.error(), "fansub.properties.denied");
    workManager.dispose();
    propertyManager.dispose();
    session.grants(["write"]);

    const listCount = calls.filter(call => call[0] === "list").length;
    for (const params of [{ propertyId: "invalid" }, { propertyId, workId: "invalid" }, { propertyId, workId: "" }]) {
        const invalid = new Manager(params);
        assert.equal(invalid.ready(), false);
        assert.ok(invalid.error());
        invalid.dispose();
    }
    assert.equal(calls.filter(call => call[0] === "list").length, listCount);

    assert.equal(moduleOf("controllers/aliasmanager.js", {
        "modules/fansub/controllers/admin": { subpage: page => page }
    }), "aliases");

    const markup = fs.readFileSync(path.join(root, "components/aliasmanager.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/aliasmanager.js"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.aliases\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
    }
    assert.match(fs.readFileSync(path.join(root, "components/propertymanager.html"), "utf8"), /detailHref\(selected\(\), 'aliases'\)/);
    assert.match(fs.readFileSync(path.join(root, "components/workmanager.html"), "utf8"), /detailHref\(selected\(\), 'aliases'\)/);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
