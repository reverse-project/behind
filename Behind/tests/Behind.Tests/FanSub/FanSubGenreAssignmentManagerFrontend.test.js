const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

function moduleOf(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => dependencies[name])); },
        Promise, encodeURIComponent, window: { confirm: () => true }
    });
    return result;
}

const tick = () => new Promise(resolve => setImmediate(resolve));
function deferred() {
    let resolve;
    const promise = new Promise(done => { resolve = done; });
    return { promise, resolve };
}

async function main() {
    const calls = [];
    const http = {
        get: (...args) => { calls.push(["get", ...args]); return Promise.resolve({ ok: true }); },
        post: (...args) => { calls.push(["post", ...args]); return Promise.resolve({ ok: true }); }
    };
    const api = moduleOf("models/genreassignmentmanager.js", { "models/http": http });
    await api.direct("property &/id", null, 2);
    await api.direct("ignored", "work &/id", 3);
    await api.effective("work &/id", 4);
    await api.direct("property", null, 1, "action & drama", "#");
    await api.effective("work", 2, "sci fi", "S");
    await api.assign("property &/id", null, "genre &/id");
    await api.assign("ignored", "work &/id", "genre &/id");
    await api.direct("property", null, 1, "", "", true);
    await api.lifecycle(null, "assignment", "delete", 3, 5);
    await api.lifecycle("work", "assignment", "restore", 3, 6);
    assert.deepEqual(JSON.parse(JSON.stringify(calls)), [
        ["get", "/fansub/manage/intellectual-properties/property%20%26%2Fid/genres?page=2"],
        ["get", "/fansub/manage/works/work%20%26%2Fid/genres?page=3"],
        ["get", "/fansub/manage/works/work%20%26%2Fid/genres/effective?page=4"],
        ["get", "/fansub/manage/intellectual-properties/property/genres?page=1&search=action%20%26%20drama&letter=%23"],
        ["get", "/fansub/manage/works/work/genres/effective?page=2&search=sci%20fi&letter=S"],
        ["post", "/fansub/manage/intellectual-properties/property%20%26%2Fid/genres/genre%20%26%2Fid"],
        ["post", "/fansub/manage/works/work%20%26%2Fid/genres/genre%20%26%2Fid"],
        ["get", "/fansub/manage/intellectual-properties/property/genres?page=1&deleted=true"],
        ["post", "/fansub/manage/intellectual-property-genres/assignment/delete/observed", { expectedVersion: 3, expectedLifecycleToken: 5 }],
        ["post", "/fansub/manage/work-genres/assignment/restore/observed", { expectedVersion: 3, expectedLifecycleToken: 6 }]
    ]);

    const propertyId = "72659bbf-fadd-4af4-9bcb-55a8ce2bf94b";
    const workId = "30a6dd8c-71b6-4463-8de6-9344e38969d3";
    const genreId = "bfde43d4-3343-4f89-9f32-987c0e0fc788";
    const otherId = "a18d4bdc-67b0-4dd6-94b6-d40cf527a6a8";
    const assignment = { id: otherId, version: 1, lifecycleToken: 2, isDeleted: false, genreId, genreName: "<img src=x onerror=alert(1)>" };
    const choice = { id: otherId, name: "<script>alert(1)</script>" };
    const page = (items, number = 1) => ({ items, page: number, pageCount: 3, total: 5 });
    const session = {
        generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => ({
            "FanSubCatalogManagement.Write": "write",
            "FanSubCatalogManagement.Delete": "delete",
            "RawDatabase.Manage": "developer"
        })[grant] && session.grants().includes(({
            "FanSubCatalogManagement.Write": "write",
            "FanSubCatalogManagement.Delete": "delete",
            "RawDatabase.Manage": "developer"
        })[grant])
    };
    const locale = { current: ko.observable(null) };
    let directPending = null;
    let searchPending = null;
    let assignPending = null;
    let directResult = null;
    let effectiveResult = null;
    let searchResult = null;
    let assignResult = { ok: true };
    let assignThrows = false;
    api.direct = (property, work, number, search, letter, deleted) => {
        calls.push(["direct", property, work, number]);
        calls.push(["directFilter", search, letter]);
        return directPending ? directPending.promise : Promise.resolve(directResult ||
            { ok: true, data: { items: page(deleted ? [{ ...assignment, isDeleted: true, lifecycleToken: 3 }] : [assignment], number) } });
    };
    api.effective = (work, number, search, letter) => {
        calls.push(["effective", work, number]);
        calls.push(["effectiveFilter", search, letter]);
        return Promise.resolve(effectiveResult ||
            { ok: true, data: { genres: page([{ id: genreId, name: "Inherited" }], number) } });
    };
    api.assign = (property, work, genre) => {
        calls.push(["assign", property, work, genre]);
        if (assignThrows) return Promise.reject(new Error("network failure"));
        return assignPending ? assignPending.promise : Promise.resolve(assignResult);
    };
    api.lifecycle = (...args) => {
        calls.push(["lifecycle", ...args]);
        return Promise.resolve({ ok: true });
    };
    const genres = { list: (number, search) => {
        calls.push(["search", number, search]);
        return searchPending ? searchPending.promise : Promise.resolve(searchResult ||
            { ok: true, data: { items: page([choice], number) } });
    } };
    const Manager = moduleOf("components/genreassignmentmanager.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session, "models/contentlocale": locale,
        "modules/fansub/models/genreassignmentmanager": api, "modules/fansub/models/genremanager": genres,
        "text!modules/fansub/components/genreassignmentmanager.html": ""
    }).viewModel;
    const count = name => calls.filter(call => call[0] === name).length;
    const last = name => calls.filter(call => call[0] === name).at(-1);

    const property = new Manager({ propertyId });
    await tick();
    assert.equal(property.ready(), true);
    assert.equal(property.busy(), false);
    assert.equal(property.backUrl, "#/manage/fansub/intellectual-properties");
    assert.deepEqual(last("direct"), ["direct", propertyId, null, 1]);
    assert.equal(count("effective"), 0);
    await property.goEffective(2);
    assert.equal(count("effective"), 0);
    await property.assign(choice);
    assert.deepEqual(last("assign"), ["assign", propertyId, null, otherId]);
    assert.deepEqual(last("direct"), ["direct", propertyId, null, 1]);
    assert.equal(property.notice(), "fansub.genreAssignments.added");
    property.dispose();

    const manager = new Manager({ propertyId, workId, propertyName: "Series & more", workName: "Work / one" });
    await tick();
    assert.equal(manager.ready(), true);
    assert.equal(manager.workName, "Work / one");
    assert.equal(manager.backUrl, "#/manage/fansub/intellectual-properties/" + propertyId
        + "/works?propertyName=Series%20%26%20more");
    assert.deepEqual(last("direct"), ["direct", propertyId, workId, 1]);
    assert.deepEqual(last("effective"), ["effective", workId, 1]);
    assert.equal(manager.directItems().items[0], assignment);
    assert.equal(manager.effectiveItems().items[0].name, "Inherited");
    assert.equal(manager.isAssigned({ id: genreId.toUpperCase() }), true);
    const beforeInvalid = count("assign");
    await manager.assign({ id: genreId.toUpperCase() });
    assert.equal(manager.error(), "fansub.genreAssignments.duplicate");
    await manager.assign({ id: "invalid" });
    assert.equal(manager.error(), "fansub.genreAssignments.invalid");
    assert.equal(count("assign"), beforeInvalid);
    await manager.goDirect(2);
    await manager.goEffective(3);
    assert.deepEqual(last("direct"), ["direct", propertyId, workId, 2]);
    assert.deepEqual(last("effective"), ["effective", workId, 3]);
    manager.directSearch("  drama  ");
    manager.directLetter("D");
    await manager.goDirect(1, true);
    assert.deepEqual(last("directFilter"), ["directFilter", "drama", "D"]);
    manager.directSearch("unapplied");
    await manager.goDirect(2);
    assert.deepEqual(last("directFilter"), ["directFilter", "drama", "D"]);
    manager.effectiveSearch("  comedy ");
    manager.effectiveLetter("C");
    await manager.goEffective(1, true);
    assert.deepEqual(last("effectiveFilter"), ["effectiveFilter", "comedy", "C"]);
    await manager.goEffective(3);
    assert.deepEqual(last("effectiveFilter"), ["effectiveFilter", "comedy", "C"]);
    directResult = { ok: false, status: 500 };
    manager.directSearch("failed");
    manager.directLetter("F");
    await manager.goDirect(1, true);
    directResult = null;
    await manager.goDirect(2);
    assert.deepEqual(last("directFilter"), ["directFilter", "drama", "D"]);
    manager.search("  action & drama  ");
    await manager.searchGenres(1, true);
    assert.deepEqual(last("search"), ["search", 1, "action & drama"]);
    assert.equal(manager.searched(), true);
    assert.equal(manager.choices().items[0], choice);
    manager.search("not yet applied");
    await manager.searchGenres(2, false);
    assert.deepEqual(last("search"), ["search", 2, "action & drama"]);
    await manager.assign(choice);
    assert.deepEqual(last("assign"), ["assign", propertyId, workId, otherId]);
    assert.deepEqual(last("direct"), ["direct", propertyId, workId, 2]);
    assert.deepEqual(last("effective"), ["effective", workId, 3]);
    assert.deepEqual(last("directFilter"), ["directFilter", "drama", "D"]);
    assert.deepEqual(last("effectiveFilter"), ["effectiveFilter", "comedy", "C"]);
    assert.equal(manager.ready(), true);
    assert.equal(manager.notice(), "fansub.genreAssignments.added");

    await manager.lifecycle(assignment, "delete");
    assert.equal(count("lifecycle"), 0);
    session.grants(["write", "delete", "developer"]);
    await tick();
    await manager.lifecycle(assignment, "delete");
    assert.deepEqual(last("lifecycle"), ["lifecycle", workId, otherId, "delete", 1, 2]);
    await manager.toggleDeleted();
    assert.equal(manager.showDeleted(), true);
    await manager.lifecycle(manager.directItems().items[0], "restore");
    assert.deepEqual(last("lifecycle"), ["lifecycle", workId, otherId, "restore", 1, 3]);
    await manager.lifecycle(manager.directItems().items[0], "hard/delete");
    assert.deepEqual(last("lifecycle"), ["lifecycle", workId, otherId, "hard/delete", 1, 3]);
    await manager.toggleDeleted();
    assert.equal(manager.showDeleted(), false);

    for (const [reason, key] of [["duplicate", "duplicate"], ["version-conflict", "conflict"]]) {
        assignResult = { ok: false, status: 409, data: { reason } };
        await manager.assign(choice);
        assert.equal(manager.error(), "fansub.genreAssignments." + key);
        assert.equal(manager.ready(), false);
        assert.equal(manager.directItems().items.length, 0);
        const writes = count("assign");
        await manager.assign(choice);
        assert.equal(count("assign"), writes);
        await manager.reload();
        assert.equal(manager.ready(), true);
    }

    for (const result of [{ ok: false, status: 0 }, { ok: false, status: 503 }]) {
        assignResult = result;
        const readsBeforeUncertain = count("direct");
        await manager.assign(choice);
        assert.equal(manager.busy(), false);
        assert.equal(manager.ready(), false);
        assert.equal(manager.error(), "fansub.genreAssignments.uncertain");
        assert.equal(manager.directItems().items.length, 0);
        assert.equal(count("direct"), readsBeforeUncertain);
        const writes = count("assign");
        await manager.assign(choice);
        assert.equal(count("assign"), writes);
        await manager.reload();
        assert.equal(manager.ready(), true);
    }
    assignThrows = true;
    const readsBeforeError = count("direct");
    await manager.assign(choice);
    assert.equal(manager.error(), "fansub.genreAssignments.uncertain");
    assert.equal(manager.ready(), false);
    assert.equal(count("direct"), readsBeforeError);
    assignThrows = false;
    await manager.reload();
    assignResult = { ok: true };
    directResult = { ok: false, status: 500 };
    await manager.assign(choice);
    assert.equal(manager.error(), "fansub.genreAssignments.refreshFailed");
    assert.equal(manager.ready(), false);
    directResult = null;
    await manager.reload();

    for (const kind of ["direct", "effective", "search", "assign", "reload"]) {
        await manager.searchGenres(1, true);
        assert.equal(manager.choices().items.length, 1);
        const forbidden = { ok: false, status: 403 };
        if (kind === "direct" || kind === "reload") directResult = forbidden;
        if (kind === "effective") effectiveResult = forbidden;
        if (kind === "search") searchResult = forbidden;
        if (kind === "assign") assignResult = forbidden;
        if (kind === "direct") await manager.goDirect(2);
        if (kind === "effective") await manager.goEffective(2);
        if (kind === "search") await manager.searchGenres(1, true);
        if (kind === "assign") await manager.assign(choice);
        if (kind === "reload") await manager.reload();
        assert.equal(manager.error(), "fansub.genreAssignments.denied", kind);
        assert.equal(manager.ready(), false, kind);
        assert.equal(manager.busy(), false, kind);
        assert.equal(manager.directItems().items.length, 0, kind);
        assert.equal(manager.effectiveItems().items.length, 0, kind);
        assert.equal(manager.choices().items.length, 0, kind);
        const writes = count("assign");
        await manager.assign(choice);
        assert.equal(count("assign"), writes, kind);
        directResult = effectiveResult = searchResult = null;
        assignResult = { ok: true };
        await manager.reload();
        assert.equal(manager.ready(), true);
    }

    searchPending = deferred();
    manager.search("sensitive search");
    const oldSearch = manager.searchGenres(1, true);
    session.generation(2);
    assert.equal(manager.search(), "");
    assert.equal(manager.directSearch(), "");
    assert.equal(manager.directLetter(), "");
    assert.equal(manager.effectiveSearch(), "");
    assert.equal(manager.effectiveLetter(), "");
    searchPending.resolve({ ok: true, data: { items: page([choice]) } });
    await oldSearch;
    searchPending = null;
    await tick();
    assert.equal(manager.ready(), true);
    assert.equal(manager.busy(), false);
    assert.equal(manager.choices().items.length, 0);
    assert.equal(manager.searched(), false);
    await manager.searchGenres(2, false);
    assert.deepEqual(last("search"), ["search", 2, ""]);
    manager.search("locale search");
    locale.current("hu-HU");
    assert.equal(manager.search(), "");
    assert.equal(manager.choices().items.length, 0);
    await tick();
    assert.equal(manager.ready(), true);
    assert.equal(manager.busy(), false);
    await manager.searchGenres(2, false);
    assert.deepEqual(last("search"), ["search", 2, ""]);
    manager.search("grant search");
    await manager.searchGenres(1, true);
    session.grants([]);
    assert.equal(manager.ready(), false);
    assert.equal(manager.search(), "");
    assert.equal(manager.error(), "fansub.genreAssignments.denied");
    await manager.assign(choice);
    assert.equal(manager.error(), "fansub.genreAssignments.denied");
    session.grants(["write"]);
    await tick();
    assert.equal(manager.ready(), true);
    await manager.searchGenres(2, false);
    assert.deepEqual(last("search"), ["search", 2, ""]);

    directPending = deferred();
    const oldPage = manager.goDirect(2);
    const oldDirect = directPending;
    directPending = null;
    locale.current("en-US");
    oldDirect.resolve({ ok: true, data: { items: page([{ genreName: "obsolete" }], 2) } });
    await oldPage;
    await tick();
    assert.equal(manager.busy(), false);
    assert.equal(manager.directItems().page, 1);
    await manager.reload();
    for (const kind of ["direct", "effective", "search", "assign", "reload"]) {
        await manager.searchGenres(1, true);
        const staleResponse = { ok: true, stale: true };
        if (kind === "direct" || kind === "reload") directResult = staleResponse;
        if (kind === "effective") effectiveResult = staleResponse;
        if (kind === "search") searchResult = staleResponse;
        if (kind === "assign") assignResult = staleResponse;
        const readsBeforeStale = count("direct");
        if (kind === "direct") await manager.goDirect(2);
        if (kind === "effective") await manager.goEffective(2);
        if (kind === "search") await manager.searchGenres(1, true);
        if (kind === "assign") await manager.assign(choice);
        if (kind === "reload") await manager.reload();
        await tick();
        assert.equal(manager.ready(), false, kind);
        assert.equal(manager.busy(), false, kind);
        assert.equal(manager.error(), "fansub.genreAssignments.loadFailed", kind);
        assert.equal(count("direct"), readsBeforeStale + (kind === "direct" || kind === "reload" ? 1 : 0), kind);
        assert.equal(manager.directItems().items.length, 0, kind);
        assert.equal(manager.effectiveItems().items.length, 0, kind);
        assert.equal(manager.choices().items.length, 0, kind);
        const writes = count("assign");
        await manager.assign(choice);
        assert.equal(count("assign"), writes, kind);
        directResult = effectiveResult = searchResult = null;
        assignResult = { ok: true };
        await manager.reload();
        assert.equal(manager.ready(), true);
    }

    assignPending = deferred();
    const oldWrite = manager.assign(choice);
    assert.equal(manager.busy(), true);
    assert.equal(manager.canLeave(), false);
    const readsWhileBusy = count("direct");
    await manager.goDirect(1, true);
    assert.equal(count("direct"), readsWhileBusy);
    const writesWhileBusy = count("assign");
    await manager.assign(choice);
    assert.equal(count("assign"), writesWhileBusy);
    const readsBeforeReset = count("direct");
    session.generation(3);
    assignPending.resolve({ ok: true });
    await oldWrite;
    assignPending = null;
    await tick();
    assert.equal(count("direct"), readsBeforeReset + 1);
    assert.equal(manager.notice(), "");
    assert.equal(manager.busy(), false);
    manager.dispose();

    const reads = count("direct");
    for (const params of [{}, { propertyId: "invalid" }, { propertyId, workId: "invalid" }, { propertyId: "invalid", workId }]) {
        const invalid = new Manager(params);
        assert.equal(invalid.ready(), false);
        assert.equal(invalid.busy(), false);
        assert.equal(invalid.error(), "fansub.genreAssignments.invalidOwner");
        await invalid.assign(choice);
        invalid.dispose();
    }
    assert.equal(count("direct"), reads);

    assert.equal(moduleOf("controllers/genreassignmentmanager.js", {
        "modules/fansub/controllers/admin": { subpage: page => page }
    }), "assignments");
    const markup = fs.readFileSync(path.join(root, "components/genreassignmentmanager.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/genreassignmentmanager.js"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    assert.match(markup, /text:\s*genreName/);
    assert.match(markup, /text:\s*name/);
    assert.match(markup, /goDirect\(1, true\)/);
    assert.match(markup, /goEffective\(1, true\)/);
    assert.doesNotMatch(markup, /\bhtml\s*:/);
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.genreAssignments\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], language + ": " + match[1]);
        }
    }
    assert.match(fs.readFileSync(path.join(root, "views/genreassignmentmanager.html"), "utf8"), /<fansub-genre-assignment-manager\b/);
    assert.match(fs.readFileSync(path.join(root, "components/propertymanager.html"), "utf8"), /detailHref\(selected\(\), 'genres'\)/);
    assert.match(fs.readFileSync(path.join(root, "components/workmanager.html"), "utf8"), /detailHref\(selected\(\), 'genres'\)/);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
