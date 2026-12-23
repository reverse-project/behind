const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));
let confirm = true;
let confirmCount = 0;
function moduleOf(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => dependencies[name])); },
        Promise, encodeURIComponent, window: { confirm: () => { confirmCount++; return confirm; } }
    });
    return result;
}
async function main() {
    const calls = [];
    const http = {
        get: url => { calls.push(["get", url]); return Promise.resolve({ ok: true }); },
        post: (url, body) => { calls.push(["post", url, body]); return Promise.resolve({ ok: true }); }
    };
    const api = moduleOf("models/unitmanager.js", { "models/http": http,
        "modules/fansub/models/editorio": { upload: (url, file) => {
            calls.push(["upload", url, file]); return Promise.resolve({ ok: true });
        } } });
    const propertyId = "72659bbf-fadd-4af4-9bcb-55a8ce2bf94b";
    const workId = "30a6dd8c-71b6-4463-8de6-9344e38969d3";
    const base = "/fansub/manage/works/" + workId + "/units";
    await api.list(workId, 2);
    await api.create(workId, { name: "One", position: 0 });
    await api.update(workId, "unit-id", { name: "One", position: 2, expectedVersion: 4 });
    await api.listGroups(workId, 3);
    await api.createGroup(workId, { name: "Volume", position: 0 });
    await api.updateGroup(workId, "group/id", { name: "Volume", position: 1, expectedVersion: 2 });
    await api.assignGroup(workId, "unit/id", { expectedVersion: 4, groupId: null });
    assert.equal(calls[0][1], base + "?page=2&search=");
    assert.equal(calls[1][1], base);
    assert.equal(calls[2][1], base + "/unit-id");
    assert.equal(calls[2][2].expectedVersion, 4);
    assert.equal(calls[3][1], "/fansub/manage/works/" + workId + "/groups?page=3&search=");
    assert.equal(calls[4][1], "/fansub/manage/works/" + workId + "/groups");
    assert.equal(calls[5][1], "/fansub/manage/works/" + workId + "/groups/group%2Fid");
    assert.equal(calls[5][2].expectedVersion, 2);
    assert.equal(calls[6][1], base + "/unit%2Fid/group");
    assert.equal(calls[6][2].groupId, null);
    await api.uploadGroupCover(workId, "group/id", 5, { name: "cover test.png" });
    await api.removeGroupCover(workId, "group/id", 6);
    assert.equal(calls[7][1], "/fansub/manage/works/" + workId + "/groups/group%2Fid/cover-image?expectedVersion=5&fileName=cover%20test.png");
    assert.equal(calls[8][1], "/fansub/manage/works/" + workId + "/groups/group%2Fid/cover-image/remove?expectedVersion=6");
    await api.list(workId, 1, "part & 2");
    await api.listGroups(workId, 2, "volume & 2");
    assert.equal(calls[9][1], base + "?page=1&search=part%20%26%202");
    assert.equal(calls[10][1], "/fansub/manage/works/" + workId + "/groups?page=2&search=volume%20%26%202");
    await api.list(workId, 2, "part", { id: "group/id" });
    await api.list(workId, 1, "", { id: null });
    assert.equal(calls[11][1], base + "?page=2&search=part&groupId=group%2Fid");
    assert.equal(calls[12][1], base + "?page=1&search=&ungrouped=true");
    await api.list(workId, 2, "episode", { id: "group/id" }, false);
    await api.list(workId, 1, "", null, true);
    assert.equal(calls[13][1], base + "?page=2&search=episode&groupId=group%2Fid&isFiller=false");
    assert.equal(calls[14][1], base + "?page=1&search=&isFiller=true");
    await api.listGroups(workId, 2, "season", false);
    assert.equal(calls.at(-1)[1], "/fansub/manage/works/" + workId + "/groups?page=2&search=season&isFiller=false");
    const coverApiStart = calls.length;
    await api.uploadUnitCover(workId, "unit/id", 5, { name: "chapter cover.png" });
    await api.removeUnitCover(workId, "unit/id", 6);
    assert.equal(calls[coverApiStart][1],
        base + "/unit%2Fid/cover-image?expectedVersion=5&fileName=chapter%20cover.png");
    assert.equal(calls[coverApiStart + 1][1],
        base + "/unit%2Fid/cover-image/remove?expectedVersion=6");
    await api.list(workId, 1, "", null, null, true);
    assert.equal(calls.at(-1)[1], base + "?page=1&search=&deleted=true");
    await api.lifecycle("unit/id", "delete", 5, 3);
    assert.equal(calls.at(-1)[1], "/fansub/manage/work-units/unit%2Fid/delete/observed");
    assert.equal(calls.at(-1)[2].expectedVersion, 5);
    assert.equal(calls.at(-1)[2].expectedLifecycleToken, 3);
    await api.listGroups(workId, 2, "season", null, true);
    assert.equal(calls.at(-1)[1], "/fansub/manage/works/" + workId + "/groups?page=2&search=season&deleted=true");
    await api.groupLifecycle("group/id", "hard/delete", 7, 11);
    assert.equal(calls.at(-1)[1], "/fansub/manage/work-groups/group%2Fid/hard/delete/observed");
    assert.equal(calls.at(-1)[2].expectedVersion, 7);
    assert.equal(calls.at(-1)[2].expectedLifecycleToken, 11);

    const session = { generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => grant === "FanSubCatalogManagement.Write" && session.grants().includes("write")
            || grant === "FanSubCatalogManagement.Delete" && session.grants().includes("delete")
            || grant === "RawDatabase.Manage" && session.grants().includes("restore")
            || grant === "FanSubTranslationManagement.Write" && session.grants().includes("upload") };
    const locale = { current: ko.observable(null) };
    const item = { id: "unit-id", version: 4, name: "Original", position: 3, workName: "Work", isDeleted: false, lifecycleToken: 0 };
    api.listGroups = (owner, page) => Promise.resolve({ ok: true, data: {
        workKind: 0, items: { items: [], page, pageCount: 0, total: 0, pageSize: 10 }
    } });
    let pending = null;
    let refreshFails = false;
    let result = { ok: true };
    let lastFilter = null;
    let lastFiller = null;
    api.list = (owner, page, search, group, filler, deleted) => {
        lastFilter = group;
        lastFiller = filler;
        calls.push(["list", owner, page]);
        if (pending) { return new Promise(resolve => { pending.resolve = resolve; }); }
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } :
            { ok: true, data: { items: { items: [item], page, pageCount: 2, total: 2 } } });
    };
    api.create = (owner, draft) => { calls.push(["create", owner, draft]); return Promise.resolve(result); };
    api.update = (owner, id, draft) => { calls.push(["update", owner, id, draft]); return Promise.resolve(result); };
    api.lifecycle = (id, action, version, lifecycleToken) => {
        calls.push(["lifecycle", id, action, version, lifecycleToken]);
        return Promise.resolve({ ok: true });
    };
    const common = moduleOf("models/catalogmanager.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session, "models/contentlocale": locale
    });
    const Manager = moduleOf("components/unitmanager.js", {
        ko, "models/session": session, "models/contentlocale": locale, "modules/fansub/models/catalogmanager": common, "modules/fansub/models/unitmanager": api,
        "text!modules/fansub/components/unitmanager.html": ""
    }).viewModel;
    const manager = new Manager({ propertyId, workId, propertyName: "Series & franchise", workName: "Cowboy / Bebop" });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.ready(), true);
    assert.equal(manager.propertyName, "Series & franchise");
    assert.equal(manager.workName, "Cowboy / Bebop");
    assert.equal(manager.backUrl, "#/manage/fansub/intellectual-properties/" + propertyId
        + "/works?propertyName=Series%20%26%20franchise");
    assert.equal(manager.releaseHref({ id: "unit/id", name: "Episode & 1" }),
        "#/manage/fansub/releases/unit/unit%2Fid?name=Episode%20%26%201&returnPropertyId=" + propertyId
        + "&returnWorkId=" + workId + "&returnPropertyName=Series%20%26%20franchise&returnWorkName=Cowboy%20%2F%20Bebop");
    manager.workKind(1);
    assert.equal(manager.partLabel(false), "fansub.catalog.episodes");
    assert.equal(manager.partLabel(true), "fansub.units.newEpisode");
    manager.select(item);
    manager.isFiller(true);
    assert.equal(manager.dirty(), true);
    confirm = false;
    await manager.filterFiller(true);
    assert.equal(manager.unitFillerFilter(), null);
    assert.equal(manager.isFiller(), true);
    confirm = true;
    await manager.filterFiller(true);
    assert.equal(lastFiller, true);
    await manager.go(2);
    assert.equal(lastFiller, true);
    await manager.filterFiller(false);
    assert.equal(lastFiller, false);
    await manager.filterFiller(null);
    manager.workKind(0);
    assert.equal(manager.partLabel(false), "fansub.catalog.chapters");
    assert.equal(manager.partLabel(true), "fansub.units.newChapter");
    manager.workKind(4);
    assert.equal(manager.partLabel(true), "fansub.units.newChapter");
    manager.workKind(2);
    assert.equal(manager.partLabel(true), "fansub.journey.newUnit");
    manager.workKind(0);
    manager.name("Unsaved");
    confirm = false;
    await manager.filterUnits({ id: "group-id", name: "Volume 1" });
    assert.equal(manager.unitGroupFilter(), null);
    assert.equal(manager.name(), "Unsaved");
    confirm = true;
    await manager.filterUnits({ id: "group-id", name: "Volume 1" });
    assert.equal(lastFilter.id, "group-id");
    assert.equal(manager.unitGroupFilter().name, "Volume 1");
    await manager.go(2);
    assert.equal(lastFilter.id, "group-id");
    await manager.find();
    assert.equal(lastFilter.id, "group-id");
    await manager.filterUnits({});
    assert.equal(lastFilter.id, null);
    await manager.filterUnits(null);
    assert.equal(lastFilter, null);
    manager.name("  Chapter  ");
    manager.position("0");
    await manager.save();
    const created = calls.find(call => call[0] === "create");
    assert.equal(created[1], workId);
    assert.equal(created[2].name, "Chapter");
    assert.equal(created[2].position, 0);
    assert.equal("description" in created[2], false);
    for (const invalid of ["", "-1", "1.5", "1e2", "2147483648"]) {
        manager.name("Chapter");
        manager.position(invalid);
        await manager.save();
        assert.equal(manager.error(), "fansub.units.invalid", invalid);
        assert.equal(calls.filter(call => call[0] === "create").length, 1);
    }
    manager.position("2147483647");
    await manager.save();
    assert.equal(calls.filter(call => call[0] === "create").at(-1)[2].position, 2147483647);
    manager.select(item);
    assert.equal(manager.position(), "3");
    const unregisterGroup = manager.registerGroupChildGuard(() => false);
    assert.equal(manager.canLeave(), false);
    assert.equal(manager.groupParentBusy(), false);
    await manager.loadGroups(1);
    unregisterGroup();
    const unregister = manager.registerChildGuard(() => false);
    assert.equal(manager.canLeave(), false);
    const updatesBeforeGuard = calls.filter(call => call[0] === "update").length;
    await manager.save();
    assert.equal(calls.filter(call => call[0] === "update").length, updatesBeforeGuard);
    unregister();
    assert.equal(manager.canProceed(), true);
    assert.equal(manager.canUpload(), false);
    session.grants(["write", "upload"]);
    await manager.find();
    manager.select(item);
    assert.equal(manager.canUpload(), true);
    manager.position("7");
    assert.equal(manager.dirty(), true);
    assert.equal(manager.canProceed(), false);
    confirm = false;
    assert.equal(manager.canLeave(), false);
    await manager.go(2);
    assert.equal(manager.selected(), item);
    assert.equal(manager.position(), "7");
    confirm = true;
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await manager.save();
    const update = calls.find(call => call[0] === "update");
    assert.equal(update[1], workId);
    assert.equal(update[2], item.id);
    assert.equal(update[3].position, 7);
    assert.equal(update[3].expectedVersion, 4);
    assert.equal("description" in update[3], false);
    assert.equal(manager.error(), "fansub.properties.conflict");
    manager.position("3");
    assert.equal(manager.canProceed(), false);
    result = { ok: false, status: 0 };
    await manager.save();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.uncertain");
    await manager.find();
    manager.select(item);
    result = { ok: true };
    refreshFails = true;
    await manager.save();
    assert.equal(manager.error(), "fansub.properties.refreshFailed");
    assert.equal(manager.ready(), false);
    assert.equal(manager.canProceed(), false);
    refreshFails = false;
    await manager.find();
    await manager.go(2);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", workId, 2]);
    pending = {};
    const previous = manager.find();
    locale.current("hu-HU");
    pending.resolve({ ok: true, data: { items: { items: [item], page: 1, pageCount: 1 } } });
    await previous;
    assert.equal(manager.ready(), false);
    assert.equal(manager.items().items.length, 0);
    pending = null;
    session.grants([]);
    await manager.find();
    assert.equal(manager.error(), "fansub.properties.denied");
    session.grants(["write"]);
    await manager.find();
    manager.workKind(1);
    manager.select(item);
    manager.isFiller(true);
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await manager.save();
    const fillerUpdate = calls.filter(call => call[0] === "update").at(-1)[3];
    assert.equal(fillerUpdate.isFiller, true);
    assert.equal(fillerUpdate.expectedVersion, item.version);
    result = { ok: true };
    manager.dispose();
    session.grants(["write", "delete", "restore"]);
    const deletedItem = Object.assign({}, item, { isDeleted: true, lifecycleToken: 1 });
    let lastDeleted = false;
    api.list = (owner, page, search, group, filler, deleted) => {
        lastDeleted = !!deleted;
        const row = deleted ? deletedItem : item;
        return Promise.resolve({ ok: true, data: { items: { items: [row], page, pageCount: 1, total: 1 } } });
    };
    const lifecycleManager = new Manager({ propertyId, workId });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(lifecycleManager.canDelete(), true);
    assert.equal(lifecycleManager.canRestore(), true);
    await lifecycleManager.toggleDeleted();
    assert.equal(lifecycleManager.showDeleted(), true);
    assert.equal(lastDeleted, true);
    await lifecycleManager.lifecycle(deletedItem, "restore");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1),
        ["lifecycle", item.id, "restore", item.version, 1]);
    await lifecycleManager.toggleDeleted();
    assert.equal(lifecycleManager.showDeleted(), false);
    assert.equal(lastDeleted, false);
    await lifecycleManager.lifecycle(item, "delete");
    assert.deepEqual(calls.filter(call => call[0] === "lifecycle").at(-1),
        ["lifecycle", item.id, "delete", item.version, 0]);
    lifecycleManager.dispose();
    session.grants(["write"]);
    const invalid = new Manager({ propertyId, workId: "invalid" });
    assert.equal(invalid.error(), "fansub.units.invalidWork");
    assert.equal(invalid.ready(), false);
    invalid.dispose();

    const savedUnit = { id: "01234567-89ab-cdef-0123-456789abcdef", version: 8, name: "Chapter 2", position: 2, workName: "Work", isDeleted: false, lifecycleToken: 0 };
    let unitListCalls = [];
    api.list = (owner, page) => {
        unitListCalls.push(page);
        return Promise.resolve({ ok: true, data: { items: {
            items: page === 2 ? [savedUnit] : [], page, pageCount: 200, total: 1
        } } });
    };
    api.create = () => Promise.resolve({ ok: true, data: { id: savedUnit.id, version: 8 } });
    const journey = new Manager({ propertyId, workId });
    await new Promise(resolve => setImmediate(resolve));
    journey.name("Chapter 2");
    journey.position("2");
    unitListCalls = [];
    await journey.save();
    assert.deepEqual(unitListCalls, [1]);
    assert.equal(journey.selected().id, savedUnit.id);
    assert.equal(journey.selected().name, "Chapter 2");
    assert.equal(journey.selected().version, 8);
    assert.equal(journey.canProceed(), true);
    journey.name("Unsaved change");
    assert.equal(journey.canProceed(), false);
    journey.name("Chapter 2");
    assert.equal(journey.canProceed(), true);
    assert.equal(journey.canUpload(), false);
    session.grants(["write", "upload"]);
    assert.equal(journey.canProceed(), false);
    await journey.find();
    await journey.go(2);
    journey.select(savedUnit);
    assert.equal(journey.canProceed(), true);
    assert.equal(journey.canUpload(), true);
    api.update = () => Promise.resolve({ ok: true, data: { id: savedUnit.id, version: 8 } });
    unitListCalls = [];
    await journey.save();
    assert.deepEqual(unitListCalls, [2]);
    assert.equal(journey.selected(), savedUnit);
    assert.equal(journey.canProceed(), true);
    journey.dispose();

    const group1 = { id: "group-1", version: 2, workId, name: "Volume one", position: 1 };
    const group2 = { id: "group-2", version: 5, workId, name: "Volume two", position: 2 };
    const unit = { id: savedUnit.id, version: 8, name: "Chapter", position: 1, groupId: null, groupName: null, isDeleted: false, lifecycleToken: 0 };
    const otherUnit = { id: "other-unit", version: 1, name: "Other", position: 2, groupId: group1.id, groupName: group1.name, isDeleted: false, lifecycleToken: 0 };
    let groupResponse = null;
    let groupPending = null;
    let kind = 0;
    let assigned = null;
    let assignmentResult = null;
    api.list = (owner, page) => Promise.resolve({ ok: true, data: { items: {
        items: [unit, otherUnit], page, pageCount: 1, total: 2
    } } });
    api.listGroups = (owner, page) => {
        calls.push(["listGroups", owner, page]);
        if (groupPending) { return new Promise(resolve => { groupPending.resolve = resolve; }); }
        return Promise.resolve(groupResponse || { ok: true, data: { workKind: kind, items: {
            items: [page === 1 ? group1 : group2], page, pageCount: 2, total: 2, pageSize: 1
        } } });
    };
    api.createGroup = (owner, draft) => { calls.push(["createGroup", owner, draft]); return Promise.resolve({ ok: true }); };
    api.updateGroup = (owner, id, draft) => { calls.push(["updateGroup", owner, id, draft]); return Promise.resolve(result); };
    api.assignGroup = (owner, id, draft) => {
        calls.push(["assignGroup", owner, id, draft]);
        if (assignmentResult) { return Promise.resolve(assignmentResult); }
        assigned = draft.groupId;
        unit.groupId = draft.groupId;
        unit.groupName = draft.groupId === group2.id ? group2.name : null;
        unit.version++;
        return Promise.resolve({ ok: true, data: { id, version: unit.version } });
    };
    const hierarchy = new Manager({ propertyId, workId });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(hierarchy.groupAvailable(), true);
    assert.equal(hierarchy.workKind(), 0);
    assert.equal(hierarchy.groups().items[0], group1);
    hierarchy.editGroup(group1);
    hierarchy.groupName("Unsaved");
    hierarchy.selectGroupCover(null, { target: { files: [{ name: "volume.png" }], value: "x" } });
    let uploaded = null;
    api.uploadGroupCover = (owner, id, version, file) => {
        uploaded = { owner, id, version, file };
        group1.version = 3;
        group1.coverImageUrl = "/cover";
        return Promise.resolve({ ok: true });
    };
    await hierarchy.uploadGroupCover();
    assert.equal(uploaded, null);
    confirm = false;
    assert.equal(hierarchy.canLeave(), false);
    confirm = true;
    hierarchy.groupName(group1.name);
    await hierarchy.uploadGroupCover();
    assert.equal(uploaded.version, 2);
    assert.equal(uploaded.file.name, "volume.png");
    assert.equal(hierarchy.selectedGroup().version, 3);
    assert.equal(hierarchy.groupCoverFile(), null);
    let removed = null;
    api.removeGroupCover = (owner, id, version) => {
        removed = version;
        group1.version = 4;
        group1.coverImageUrl = null;
        return Promise.resolve({ ok: true });
    };
    await hierarchy.removeGroupCover();
    assert.equal(removed, 3);
    assert.equal(hierarchy.selectedGroup().version, 4);
    group1.version = 2;
    await hierarchy.loadGroups(1);
    hierarchy.select(unit);
    hierarchy.newGroup();
    hierarchy.groupName(" New volume ");
    hierarchy.groupPosition("-1");
    await hierarchy.saveGroup();
    assert.equal(hierarchy.groupsError(), "fansub.units.invalid");
    hierarchy.groupPosition("3");
    hierarchy.groupTotalUnits("-1");
    await hierarchy.saveGroup();
    assert.equal(hierarchy.groupsError(), "fansub.units.invalid");
    hierarchy.groupTotalUnits("12");
    confirm = false;
    await hierarchy.loadGroups(2);
    assert.equal(hierarchy.groups().page, 1);
    assert.equal(hierarchy.canLeave(), false);
    hierarchy.newUnit();
    assert.equal(hierarchy.selected(), unit);
    confirm = true;
    await hierarchy.saveGroup();
    const newGroup = calls.filter(call => call[0] === "createGroup").at(-1)[2];
    assert.equal(newGroup.name, "New volume");
    assert.equal(newGroup.position, 3);
    assert.equal(newGroup.totalUnits, 12);
    assert.equal("expectedVersion" in newGroup, false);
    hierarchy.editGroup(group1);
    hierarchy.groupName("Renamed");
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await hierarchy.saveGroup();
    assert.equal(calls.filter(call => call[0] === "updateGroup").at(-1)[3].expectedVersion, 2);
    assert.equal(hierarchy.groupsError(), "fansub.properties.conflict");
    assert.equal(hierarchy.groupsReady(), false);
    await hierarchy.loadGroups(2);
    assert.equal(hierarchy.groups().page, 2);
    hierarchy.editGroup(group2);
    hierarchy.groupName("Renamed volume");
    result = { ok: true, data: { id: group2.id, version: 6 } };
    await hierarchy.saveGroup();
    assert.equal(calls.filter(call => call[0] === "updateGroup").at(-1)[3].expectedVersion, 5);
    assert.equal(hierarchy.groupsReady(), true);
    hierarchy.chooseGroup(group2);
    assert.equal(hierarchy.groupAssignmentDirty(), true);
    assert.equal(hierarchy.canProceed(), true);
    confirm = false;
    let beforeConfirm = confirmCount;
    await hierarchy.loadGroups(1);
    assert.equal(confirmCount, beforeConfirm);
    assert.equal(hierarchy.chosenGroupId(), group2.id);
    assert.equal(hierarchy.groupAssignmentDirty(), true);
    assert.equal(hierarchy.canLeave(), false);
    hierarchy.select(otherUnit);
    assert.equal(hierarchy.selected(), unit);
    await hierarchy.find();
    await hierarchy.go(2);
    hierarchy.newUnit();
    const updatesBeforeAssignmentDiscard = calls.filter(call => call[0] === "update").length;
    await hierarchy.save();
    assert.equal(calls.filter(call => call[0] === "update").length, updatesBeforeAssignmentDiscard);
    assert.equal(hierarchy.selected(), unit);
    assert.equal(hierarchy.chosenGroupId(), group2.id);
    beforeConfirm = confirmCount;
    await hierarchy.assignGroup();
    assert.equal(confirmCount, beforeConfirm);
    assert.equal(assigned, group2.id);
    assert.equal(calls.filter(call => call[0] === "assignGroup").at(-1)[3].expectedVersion, 8);
    assert.equal(hierarchy.selected().version, 9);
    assert.equal(hierarchy.groupAssignmentDirty(), false);
    hierarchy.chooseGroup(null);
    assert.equal(hierarchy.groupAssignmentDirty(), true);
    beforeConfirm = confirmCount;
    await hierarchy.loadGroups(2);
    assert.equal(confirmCount, beforeConfirm);
    assert.equal(hierarchy.chosenGroupId(), "");
    assert.equal(hierarchy.canLeave(), false);
    hierarchy.select(otherUnit);
    assert.equal(hierarchy.selected(), unit);
    hierarchy.chooseGroup(group2);
    assert.equal(hierarchy.groupAssignmentDirty(), false);
    beforeConfirm = confirmCount;
    assert.equal(hierarchy.canLeave(), true);
    assert.equal(confirmCount, beforeConfirm);
    hierarchy.chooseGroup(null);
    await hierarchy.assignGroup();
    assert.equal(assigned, null);
    assert.equal(calls.filter(call => call[0] === "assignGroup").at(-1)[3].expectedVersion, 9);
    assert.equal(hierarchy.groupAssignmentDirty(), false);
    hierarchy.chooseGroup(group2);
    confirm = true;
    hierarchy.select(otherUnit);
    assert.equal(hierarchy.selected(), otherUnit);
    assert.equal(hierarchy.chosenGroupId(), group1.id);
    assert.equal(hierarchy.groupAssignmentDirty(), false);
    hierarchy.select(unit);
    hierarchy.name("Unsaved unit");
    hierarchy.chooseGroup(group2);
    await hierarchy.assignGroup();
    assert.equal(assigned, null);
    hierarchy.name("Chapter");
    assignmentResult = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await hierarchy.assignGroup();
    assert.equal(hierarchy.error(), "fansub.properties.conflict");
    assert.equal(hierarchy.canProceed(), false);
    assert.equal(hierarchy.groupAssignmentDirty(), true);
    confirm = false;
    assert.equal(hierarchy.canLeave(), false);
    assert.equal(hierarchy.chosenGroupId(), group2.id);
    confirm = true;
    assignmentResult = null;
    await hierarchy.find();
    hierarchy.select(unit);
    groupResponse = { ok: false, status: 500 };
    await hierarchy.loadGroups(1);
    assert.equal(hierarchy.groupsReady(), false);
    assert.equal(hierarchy.groupsError(), "fansub.properties.error");
    groupResponse = null;
    groupPending = {};
    const oldGroups = hierarchy.loadGroups(1);
    await new Promise(resolve => setImmediate(resolve));
    locale.current("en-US");
    groupPending.resolve({ ok: true, data: { workKind: 0, items: { items: [group1], page: 1, pageCount: 1 } } });
    await oldGroups;
    assert.equal(hierarchy.groupsReady(), false);
    assert.equal(hierarchy.groups().items.length, 0);
    groupPending = null;
    kind = 1;
    await hierarchy.loadGroups(1);
    assert.equal(hierarchy.workKind(), 1);
    hierarchy.newGroup();
    hierarchy.groupName("Season");
    api.createGroup = () => {
        groupResponse = { ok: false, status: 500 };
        return Promise.resolve({ ok: true, data: { id: "new", version: 1 } });
    };
    await hierarchy.saveGroup();
    assert.equal(hierarchy.groupsError(), "fansub.properties.refreshFailed");
    assert.equal(hierarchy.groupsReady(), false);
    groupResponse = null;
    await hierarchy.loadGroups(1);
    hierarchy.newGroup();
    hierarchy.groupName("Season");
    api.createGroup = () => Promise.resolve({ ok: false, status: 0 });
    await hierarchy.saveGroup();
    assert.equal(hierarchy.groupsError(), "fansub.properties.uncertain");
    assert.equal(hierarchy.groupsReady(), false);
    kind = 4;
    await hierarchy.loadGroups(1);
    assert.equal(hierarchy.groupAvailable(), true);
    kind = 2;
    await hierarchy.loadGroups(1);
    assert.equal(hierarchy.groupAvailable(), false);
    session.grants([]);
    assert.equal(hierarchy.groupsReady(), false);
    await hierarchy.loadGroups(1);
    assert.equal(hierarchy.groupsError(), "fansub.properties.denied");
    hierarchy.dispose();

    session.grants(["write"]);
    const searches = [];
    api.list = (owner, page, search) => {
        searches.push(["unit", page, search]);
        return Promise.resolve({ ok: true, data: { items: { items: [], page, pageCount: 2, total: 2 } } });
    };
    api.listGroups = (owner, page, search) => {
        searches.push(["group", page, search]);
        return Promise.resolve({ ok: true, data: { workKind: 0, items: { items: [], page, pageCount: 2, total: 2 } } });
    };
    const searching = new Manager({ propertyId, workId });
    await new Promise(resolve => setImmediate(resolve));
    searching.search("  Chapter  ");
    await searching.find();
    searching.search("not yet applied");
    await searching.go(2);
    assert.deepEqual(searches.filter(call => call[0] === "unit").slice(-2), [["unit", 1, "Chapter"], ["unit", 2, "Chapter"]]);
    api.create = () => Promise.resolve({ ok: true, data: { id: savedUnit.id, version: 1 } });
    searching.newUnit();
    searching.name("New part");
    await searching.save();
    assert.deepEqual(searches.filter(call => call[0] === "unit").at(-1), ["unit", 2, "Chapter"]);
    searching.groupSearch("  Volume  ");
    await searching.findGroups();
    searching.groupSearch("not yet applied");
    await searching.loadGroups(2);
    assert.deepEqual(searches.filter(call => call[0] === "group").slice(-2), [["group", 1, "Volume"], ["group", 2, "Volume"]]);
    searching.newGroup();
    searching.groupName("Unsaved");
    searching.groupSearch("blocked");
    confirm = false;
    await searching.findGroups();
    assert.equal(searching.groupName(), "Unsaved");
    assert.deepEqual(searches.filter(call => call[0] === "group").at(-1), ["group", 2, "Volume"]);
    confirm = true;
    api.createGroup = () => Promise.resolve({ ok: true });
    await searching.saveGroup();
    assert.deepEqual(searches.filter(call => call[0] === "group").at(-1), ["group", 2, "Volume"]);
    searching.groupSearch("");
    await searching.findGroups();
    assert.deepEqual(searches.filter(call => call[0] === "group").at(-1), ["group", 1, ""]);
    searching.dispose();

    const seasonCalls = [];
    let seasonUnit = { id: savedUnit.id, version: 1, name: "Episode", position: 1,
        isFiller: false, isDeleted: false, lifecycleToken: 0, groupId: "season", groupName: "Season" };
    api.list = (owner, page) => Promise.resolve({ ok: true, data: { items: {
        items: [seasonUnit], page, pageCount: 1, total: 1
    } } });
    api.listGroups = (owner, page, search, filler) => {
        seasonCalls.push({ page, search, filler });
        return Promise.resolve({ ok: true, data: { workKind: 1, items: {
            items: [{ id: "season", name: "Season", position: 1, version: 1,
                hasFiller: seasonUnit.groupId === "season" && seasonUnit.isFiller,
                hasNonFiller: seasonUnit.groupId === "season" && !seasonUnit.isFiller }],
            page, pageCount: 2, total: 2
        } } });
    };
    api.update = (owner, id, draft) => {
        seasonUnit = Object.assign({}, seasonUnit, draft, { version: seasonUnit.version + 1 });
        return Promise.resolve({ ok: true, data: { id, version: seasonUnit.version } });
    };
    const seasons = new Manager({ propertyId, workId });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(seasons.seasonFillerKey({ hasFiller: true, hasNonFiller: true }), "fansub.units.containsFiller");
    assert.equal(seasons.seasonFillerKey({ hasFiller: true, hasNonFiller: false }), "fansub.units.filler");
    assert.equal(seasons.seasonFillerKey({ hasFiller: false, hasNonFiller: true }), "fansub.units.nonFiller");
    assert.equal(seasons.seasonFillerKey({ hasFiller: false, hasNonFiller: false }), "");
    seasons.newGroup();
    seasons.groupName("Unsaved");
    confirm = false;
    await seasons.filterGroupFiller(true);
    assert.equal(seasons.groupFillerFilter(), null);
    assert.equal(seasons.groupName(), "Unsaved");
    confirm = true;
    await seasons.filterGroupFiller(true);
    assert.equal(seasonCalls.at(-1).filler, true);
    await seasons.loadGroups(2);
    assert.equal(seasonCalls.at(-1).filler, true);
    await seasons.filterGroupFiller(false);
    assert.equal(seasonCalls.at(-1).filler, false);
    await seasons.filterGroupFiller(null);
    seasons.select(seasonUnit);
    seasons.isFiller(true);
    await seasons.save();
    assert.equal(seasons.seasonFillerKey(seasons.groups().items[0]), "fansub.units.filler");
    assert.equal(seasonCalls.at(-1).filler, null);
    api.assignGroup = (owner, id, draft) => {
        seasonUnit = Object.assign({}, seasonUnit, { groupId: draft.groupId, groupName: null, version: seasonUnit.version + 1 });
        return Promise.resolve({ ok: true, data: { id, version: seasonUnit.version } });
    };
    seasons.chooseGroup(null);
    await seasons.assignGroup();
    assert.equal(seasons.seasonFillerKey(seasons.groups().items[0]), "");
    seasons.dispose();

    const coverUnit = { id: "cover-unit", version: 5, name: "Chapter", position: 1, workName: "Work", isDeleted: false, lifecycleToken: 0 };
    let updatedCoverUnit = coverUnit;
    api.list = (owner, page) => Promise.resolve({ ok: true, data: { items: {
        items: [updatedCoverUnit], page, pageCount: 1, total: 1
    } } });
    api.listGroups = (owner, page) => Promise.resolve({ ok: true, data: { workKind: 0, items: {
        items: [], page, pageCount: 0, total: 0, pageSize: 10
    } } });
    let uploadedUnitCover;
    api.uploadUnitCover = (owner, id, version, file) => {
        uploadedUnitCover = { owner, id, version, file };
        updatedCoverUnit = Object.assign({}, coverUnit, { version: 6, coverImageUrl: "/unit-cover" });
        return Promise.resolve({ ok: true });
    };
    let removedUnitCover;
    api.removeUnitCover = (owner, id, version) => {
        removedUnitCover = { owner, id, version };
        updatedCoverUnit = Object.assign({}, coverUnit, { version: 7 });
        return Promise.resolve({ ok: true });
    };
    const artwork = new Manager({ propertyId, workId });
    await new Promise(resolve => setImmediate(resolve));
    artwork.select(coverUnit);
    artwork.chosenGroupId("pending-group");
    artwork.selectUnitCover(null, { target: { files: [{ name: "chapter.png" }], value: "x" } });
    await artwork.uploadUnitCover();
    assert.equal(uploadedUnitCover, undefined);
    artwork.chosenGroupId("");
    await artwork.uploadUnitCover();
    assert.deepEqual(uploadedUnitCover, {
        owner: workId, id: coverUnit.id, version: 5, file: { name: "chapter.png" }
    });
    assert.equal(artwork.selected().coverImageUrl, "/unit-cover");
    confirm = false;
    const confirmsBeforeRemove = confirmCount;
    await artwork.removeUnitCover();
    assert.equal(confirmCount, confirmsBeforeRemove + 1);
    assert.equal(removedUnitCover, undefined);
    confirm = true;
    await artwork.removeUnitCover();
    assert.deepEqual(removedUnitCover, { owner: workId, id: coverUnit.id, version: 6 });
    assert.equal(artwork.selected().coverImageUrl, undefined);
    assert.equal(artwork.selected().version, 7);
    artwork.dispose();

    assert.equal(moduleOf("controllers/unitmanager.js", {
        "modules/fansub/controllers/admin": { subpage: page => page }
    }), "units");
    const markup = fs.readFileSync(path.join(root, "components/unitmanager.html"), "utf8");
    assert.match(markup, /canProceed\(\) && canUpload\(\)/);
    assert.match(markup, /if: \$parent\.canUpload/);
    assert.match(markup, /fansub\.editor\.viewPartReleases/);
    assert.match(markup, /href: releaseHref\(selected\(\)\)/);
    assert.match(markup, /href: \$parent\.releaseHref\(\$data\)/);
    assert.match(markup, /selectUnitCover/);
    assert.match(markup, /removeUnitCover/);
    assert.match(markup, /fansub-authenticated-image params="src: selected\(\)\.coverImageUrl/);
    const unitList = markup.split('foreach: items().items')[1].split("</ul>")[0];
    const coverBinding = unitList.match(/<!-- ko (if: [^>]+) -->/)[1];
    assert.equal(ko.bindingProvider.instance.parseBindingsString(coverBinding, { $data: {} }, null).if, undefined);
    assert.equal(ko.bindingProvider.instance.parseBindingsString(coverBinding, { $data: { coverImageUrl: "/cover" } }, null).if, "/cover");
    assert.match(markup, /breadcrumb-item"><a href="#\/manage\/fansub\/admin\?tab=catalog" data-bind="click: canLeave/);
    assert.match(markup, /href: backUrl }, click: canLeave, text: propertyName/);
    const script = fs.readFileSync(path.join(root, "components/unitmanager.js"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.units\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
        for (const key of ["fansub.catalog.volumes", "fansub.catalog.seasons", "fansub.catalog.ungroupedUnits"]) {
            assert.ok(messages[key], key);
        }
    }
    assert.match(fs.readFileSync(path.join(root, "components/workmanager.html"), "utf8"), /unitsHref\(selected\(\)\)/);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
