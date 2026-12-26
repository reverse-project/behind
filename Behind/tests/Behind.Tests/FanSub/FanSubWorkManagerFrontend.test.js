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
    const io = { upload: (url, file) => { calls.push(["upload", url, file]); return Promise.resolve({ ok: true }); } };
    const api = moduleOf("models/workmanager.js", { "models/http": http, "modules/fansub/models/editorio": io });
    const propertyId = "72659bbf-fadd-4af4-9bcb-55a8ce2bf94b";
    await api.list(propertyId, 2, "a & b");
    await api.create(propertyId, { kind: 1 });
    await api.update(propertyId, "work-id", { expectedVersion: 4 });
    const coverFile = { name: "work cover & #1.png", size: 12, type: "image/png" };
    await api.uploadCoverImage(propertyId, "work-id", 5, coverFile);
    await api.removeCoverImage(propertyId, "work-id", 6);
    assert.equal(calls[0][1], "/fansub/manage/works?intellectualPropertyId=" + propertyId + "&page=2&search=a%20%26%20b");
    assert.equal(calls[1][1], "/fansub/manage/intellectual-properties/" + propertyId + "/works");
    assert.equal(calls[2][1], "/fansub/manage/intellectual-properties/" + propertyId + "/works/work-id");
    assert.equal(calls[2][2].expectedVersion, 4);
    assert.deepEqual(calls[3], ["upload",
        "/fansub/manage/intellectual-properties/" + propertyId + "/works/work-id/cover-image?expectedVersion=5&fileName=work%20cover%20%26%20%231.png",
        coverFile]);
    assert.equal(calls[4][1], "/fansub/manage/intellectual-properties/" + propertyId
        + "/works/work-id/cover-image/remove?expectedVersion=6");

    const teamChoice = { id: "team-id", version: 7, fullName: "Assigned Team", shortCode: "ASSIGNED" };
    const assignment = {
        id: "assignment-id", version: 1, workId: "work-id", teamId: teamChoice.id, teamVersion: 7,
        teamFullName: teamChoice.fullName, teamShortCode: teamChoice.shortCode, teamIsDeleted: false
    };
    http.get = url => {
        calls.push(["get", url]);
        if (url.includes("/team-assignments?")) {
            return Promise.resolve({ ok: true, data: { items: {
                items: [assignment], page: 2, pageCount: 3, total: 3, pageSize: 10
            } } });
        }
        return Promise.resolve({ ok: true, data: { items: { items: [teamChoice], page: 2, pageCount: 3 } } });
    };
    http.post = (url, body) => {
        calls.push(["post", url, body]);
        return Promise.resolve({ ok: true, data: { id: "assignment-id", version: 1 } });
    };
    const teamAssignmentList = await api.listTeamAssignments("work-id", 2, "team & name", "inactive");
    const teamChoiceList = await api.listTeamChoices("work-id", 2, "team & name");
    await api.assignTeam("work-id", { teamId: teamChoice.id, expectedTeamVersion: 7 });
    await api.removeTeamAssignment("work-id", assignment.id, assignment.version);
    assert.equal(teamAssignmentList.data.items.items[0].teamId, teamChoice.id);
    assert.equal(teamChoiceList.data.items.items[0].shortCode, teamChoice.shortCode);
    assert.equal(calls[5][1], "/fansub/manage/works/work-id/team-assignments?page=2&search=team%20%26%20name&teamStatus=inactive");
    assert.equal(calls[6][1], "/fansub/manage/works/work-id/team-choices?page=2&search=team%20%26%20name");
    assert.equal(calls[7][2].expectedTeamVersion, 7);
    assert.equal(calls[8][1], "/fansub/manage/works/work-id/team-assignments/assignment-id/remove");
    assert.equal(calls[8][2].expectedVersion, 1);
    await api.list(propertyId, 1, "", true);
    await api.lifecycle("work-id", "delete", 4, 9);
    assert.equal(calls[9][1], "/fansub/manage/works?intellectualPropertyId=" + propertyId
        + "&page=1&search=&deleted=true");
    assert.equal(calls[10][0], "post");
    assert.equal(calls[10][1], "/fansub/manage/works/work-id/delete/observed");
    assert.equal(calls[10][2].expectedVersion, 4);
    assert.equal(calls[10][2].expectedLifecycleToken, 9);

    const session = { generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => grant === "FanSubCatalogManagement.Write" && session.grants().includes("write")
            || grant === "FanSubCatalogManagement.Delete" && session.grants().includes("delete")
            || grant === "RawDatabase.Manage" && session.grants().includes("manage") };
    const locale = { current: ko.observable(null), locales: ko.observableArray([{ code: "en-US", name: "English" }]) };
    const item = {
        id: "work-id", version: 4, name: "Original", description: "Description", kind: 3,
        isDeleted: false, lifecycleToken: 9,
        coverImageUrl: "/fansub/manage/intellectual-properties/" + propertyId + "/works/work-id/cover-images/image"
    };
    let pending = null;
    let refreshFails = false;
    let result = { ok: true };
    const deletedRequests = [];
    api.list = (owner, page, search, deleted) => {
        calls.push(["list", owner, page, search]);
        deletedRequests.push(deleted);
        if (pending) { return new Promise(resolve => { pending.resolve = resolve; }); }
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } :
            { ok: true, data: { items: { items: [item], page, pageCount: 2, total: 2 } } });
    };
    api.create = (owner, draft) => { calls.push(["create", owner, draft]); return Promise.resolve(result); };
    api.update = (owner, id, draft) => { calls.push(["update", owner, id, draft]); return Promise.resolve(result); };
    api.uploadCoverImage = (owner, id, version, file) => {
        calls.push(["coverUpload", owner, id, version, file]);
        return Promise.resolve({ ok: true, data: { id: id, version: version } });
    };
    api.removeCoverImage = (owner, id, version) => {
        calls.push(["coverRemove", owner, id, version]);
        return Promise.resolve({ ok: true, data: { id: id, version: version } });
    };
    let workAssignments = [];
    api.listTeamAssignments = (workId, page, search, status) => {
        calls.push(["listWorkTeams", workId, page, search, status]);
        const term = search.toLowerCase();
        const filtered = workAssignments.filter(item =>
            (status === "all" || (status === "inactive") === item.teamIsDeleted)
            && (!term || item.teamFullName.toLowerCase().includes(term)
                || item.teamShortCode.toLowerCase().includes(term)));
        const pageSize = 20;
        const pageCount = Math.ceil(filtered.length / pageSize);
        return Promise.resolve({ ok: true, data: { items: {
            items: filtered.slice((page - 1) * pageSize, page * pageSize),
            page, pageCount, total: filtered.length, pageSize
        } } });
    };
    api.listTeamChoices = (workId, page, search) => {
        calls.push(["listTeamChoices", workId, page, search]);
        return Promise.resolve({ ok: true, data: { items: {
            items: [teamChoice], page, pageCount: 1, total: 1
        } } });
    };
    api.assignTeam = (workId, request) => {
        calls.push(["assignWorkTeam", workId, request]);
        workAssignments = [assignment];
        return Promise.resolve({ ok: true, data: { id: assignment.id, version: assignment.version } });
    };
    api.removeTeamAssignment = (workId, assignmentId, version) => {
        calls.push(["removeWorkTeam", workId, assignmentId, version]);
        workAssignments = [];
        return Promise.resolve({ ok: true, data: { id: assignmentId, version } });
    };
    const common = moduleOf("models/catalogmanager.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session, "models/contentlocale": locale
    });
    const languages = moduleOf("models/languages.js", {
        "models/contentlocale": locale, "models/i18n": { locale: ko.observable("en-US") }
    });
    const Manager = moduleOf("components/workmanager.js", {
        ko, "modules/fansub/models/catalogmanager": common, "modules/fansub/models/workmanager": api,
        "modules/fansub/models/languages": languages,
        "text!modules/fansub/components/workmanager.html": ""
    }).viewModel;
    const manager = new Manager({ propertyId, propertyName: "Series & franchise" });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.ready(), true);
    assert.equal(manager.propertyName, "Series & franchise");
    session.grants(["write", "delete", "manage"]);
    await new Promise(resolve => setImmediate(resolve));
    await manager.find();
    await manager.lifecycle(item, "delete");
    const lifecycleRequests = calls.filter(call => call[0] === "post"
        && call[1] === "/fansub/manage/works/work-id/delete/observed");
    assert.equal(lifecycleRequests.length, 2);
    const lifecycleRequest = lifecycleRequests.at(-1);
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
    await manager.find();
    assert.equal(manager.unitsHref({ id: "work/id", name: "Anime & manga" }),
        "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId)
        + "/works/work%2Fid/units?propertyName=Series%20%26%20franchise&workName=Anime%20%26%20manga");
    assert.equal(manager.detailHref({ id: "work/id", name: "Anime & manga" }, "genres"),
        "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId)
        + "/works/work%2Fid/genres?propertyName=Series%20%26%20franchise&workName=Anime%20%26%20manga");
    assert.equal(manager.unitsHref({ id: "work/id", name: "Anime", intellectualPropertyName: "Current series" }),
        "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId)
        + "/works/work%2Fid/units?propertyName=Current%20series&workName=Anime");
    assert.equal(manager.kindLabel(0), "fansub.works.manga");
    assert.equal(manager.kindLabel(1), "fansub.works.series");
    assert.equal(manager.kindLabel(5), "fansub.works.lightNovel");
    assert.equal(manager.kindLabel(99), "fansub.works.unknown");
    assert.equal(manager.partsLabel(0), "fansub.catalogUi.manageVolumesChapters");
    assert.equal(manager.partsLabel(1), "fansub.catalogUi.manageSeasonsEpisodes");
    assert.equal(manager.partsLabel(4), "fansub.catalogUi.manageVolumesChapters");
    assert.equal(manager.partsLabel(5), "fansub.catalogUi.manageVolumesChapters");
    assert.equal(manager.partsLabel(2), "fansub.catalogUi.manageParts");
    manager.name("  New work  ");
    manager.kind("5");
    manager.status("2");
    await manager.save();
    assert.equal(calls.find(call => call[0] === "create")[1], propertyId);
    assert.equal(calls.find(call => call[0] === "create")[2].kind, 5);
    assert.equal(calls.find(call => call[0] === "create")[2].status, 2);
    assert.equal(calls.find(call => call[0] === "create")[2].translationProgress, undefined);
    manager.name("Invalid kind");
    manager.kind("6");
    await manager.save();
    assert.equal(calls.filter(call => call[0] === "create").length, 1);
    assert.equal(manager.error(), "fansub.properties.invalid");
    manager.newWork();
    manager.select(item);
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.kind(), "3");
    assert.equal(manager.canProceed(), true);
    assert.equal(manager.workTab(), "details");
    workAssignments = [assignment].concat(Array.from({ length: 19 }, (_, index) => ({
        id: "assignment-" + index, version: 1, workId: item.id, teamId: "team-" + index, teamVersion: 1,
        teamFullName: "Assigned Team " + index, teamShortCode: "TEAM" + index, teamIsDeleted: false
    })), [{
        id: "inactive-assignment", version: 1, workId: item.id, teamId: "inactive-team", teamVersion: 1,
        teamFullName: "Inactive Team", teamShortCode: "INACTIVE", teamIsDeleted: true
    }]);
    await manager.findAssignedTeams();
    assert.equal(manager.teamAssignments().pageCount, 2);
    assert.equal(manager.teamAssignments().items.length, 20);
    await manager.goTeamAssignmentPage(2);
    assert.equal(manager.teamAssignments().items.length, 1);
    manager.teamAssignmentStatus("inactive");
    await manager.filterTeamAssignments();
    assert.equal(manager.teamAssignments().page, 1);
    assert.equal(manager.teamAssignments().items[0].id, "inactive-assignment");
    manager.teamAssignmentStatus("all");
    manager.teamAssignmentSearch("inactive");
    await manager.findAssignedTeams();
    assert.equal(manager.teamAssignments().total, 1);
    assert.equal(manager.teamAssignments().items[0].id, "inactive-assignment");
    workAssignments = [];
    manager.teamAssignmentSearch("");
    await manager.findAssignedTeams();
    const removeFirstGuard = manager.registerChildGuard(() => false);
    const removeSecondGuard = manager.registerChildGuard(() => true);
    assert.equal(manager.canLeave(), false);
    removeSecondGuard();
    assert.equal(manager.canLeave(), false);
    removeFirstGuard();
    assert.equal(manager.canLeave(), true);
    manager.name("Unsaved work");
    manager.workTab("teams");
    assert.equal(manager.name(), "Unsaved work");
    assert.equal(manager.dirty(), true);
    manager.workTab("details");
    manager.name(item.name);
    manager.status("2");
    assert.equal(manager.dirty(), true);
    assert.equal(manager.canChangeCover(), false);
    manager.status("0");
    assert.equal(manager.dirty(), false);
    const coverInput = { files: [coverFile], value: "selected" };
    manager.selectCoverFile(null, { target: coverInput });
    assert.equal(coverInput.value, "");
    assert.equal(manager.coverFile(), coverFile);
    const updateCountBeforePendingCoverSave = calls.filter(call => call[0] === "update").length;
    await manager.save();
    assert.equal(calls.filter(call => call[0] === "update").length, updateCountBeforePendingCoverSave);
    assert.equal(manager.error(), "fansub.covers.imagePending");
    manager.name("Edited");
    await manager.uploadCoverImage();
    assert.equal(calls.filter(call => call[0] === "coverUpload").length, 0, "work text must be saved before uploading a cover");
    manager.name(item.name);
    await manager.uploadCoverImage();
    assert.deepEqual(calls.filter(call => call[0] === "coverUpload").at(-1),
        ["coverUpload", propertyId, item.id, item.version, coverFile]);
    assert.equal(manager.coverFile(), null);
    const coverRemovesBeforeConfirm = calls.filter(call => call[0] === "coverRemove").length;
    confirm = false;
    await manager.removeCoverImage();
    assert.equal(calls.filter(call => call[0] === "coverRemove").length, coverRemovesBeforeConfirm);
    confirm = true;
    await manager.removeCoverImage();
    assert.deepEqual(calls.filter(call => call[0] === "coverRemove").at(-1),
        ["coverRemove", propertyId, item.id, item.version]);
    await manager.findTeamsToAssign(1);
    assert.equal(manager.teamChoices().items[0].id, teamChoice.id);
    await manager.assignTeam(teamChoice);
    assert.equal(manager.teamAssignments().items[0].teamId, teamChoice.id);
    const assignWorkTeamCall = calls.filter(call => call[0] === "assignWorkTeam").at(-1);
    assert.equal(assignWorkTeamCall[1], item.id);
    assert.equal(assignWorkTeamCall[2].teamId, teamChoice.id);
    assert.equal(assignWorkTeamCall[2].expectedTeamVersion, teamChoice.version);
    await manager.removeTeamAssignment(manager.teamAssignments().items[0]);
    assert.equal(manager.teamAssignments().items.length, 0);
    assert.deepEqual(calls.filter(call => call[0] === "removeWorkTeam").at(-1),
        ["removeWorkTeam", item.id, assignment.id, assignment.version]);
    manager.kind("1");
    assert.equal(manager.dirty(), true);
    assert.equal(manager.canProceed(), false);
    confirm = false;
    assert.equal(manager.canLeave(), false);
    await manager.go(2);
    assert.equal(manager.kind(), "1");
    assert.equal(manager.selected(), item);
    confirm = true;
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await manager.save();
    const update = calls.find(call => call[0] === "update");
    assert.equal(update[1], propertyId);
    assert.equal(update[2], item.id);
    assert.equal(update[3].kind, 1);
    assert.equal(update[3].expectedVersion, 4);
    assert.equal(manager.error(), "fansub.properties.conflict");
    manager.kind("3");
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
    manager.search("  test  ");
    await manager.find();
    await manager.go(2);
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", propertyId, 2, "test"]);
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
    manager.dispose();
    session.grants(["write"]);
    const invalid = new Manager({ propertyId: "invalid" });
    assert.equal(invalid.error(), "fansub.works.invalidProperty");
    assert.equal(invalid.ready(), false);
    invalid.dispose();

    const savedWork = {
        id: "saved-work", version: 5, name: "Manga", description: "", kind: 0,
        isDeleted: false, lifecycleToken: 1
    };
    api.list = (owner, page) => Promise.resolve({ ok: true, data: { items: {
        items: [savedWork], page, pageCount: 1, total: 1
    } } });
    api.create = () => Promise.resolve({ ok: true, data: { id: savedWork.id, version: 5 } });
    const journey = new Manager({ propertyId });
    await new Promise(resolve => setImmediate(resolve));
    journey.name("Manga");
    await journey.save();
    assert.equal(journey.selected(), savedWork);
    assert.equal(journey.canProceed(), true);
    journey.selectCoverFile(null, { target: { files: [coverFile], value: "selected" } });
    await journey.uploadCoverImage();
    assert.deepEqual(calls.filter(call => call[0] === "coverUpload").at(-1),
        ["coverUpload", propertyId, savedWork.id, savedWork.version, coverFile]);
    assert.equal(journey.selected(), savedWork);
    api.update = () => Promise.resolve({ ok: true, data: { id: "other-work", version: 5 } });
    await journey.save();
    assert.equal(journey.selected(), null);
    assert.equal(journey.canProceed(), false);
    assert.equal(journey.notice(), "fansub.journey.savedNotVisible");
    journey.dispose();

    let journeyCalls = [];
    api.list = (owner, page, search) => {
        journeyCalls.push([page, search]);
        return Promise.resolve({ ok: true, data: { items: {
            items: search === "Manga" ? [savedWork] : [], page, pageCount: 12, total: 1
        } } });
    };
    const filtered = new Manager({ propertyId });
    await new Promise(resolve => setImmediate(resolve));
    filtered.search("other");
    await filtered.find();
    filtered.name("Manga");
    journeyCalls = [];
    await filtered.save();
    assert.deepEqual(journeyCalls, [[1, "other"], [1, "Manga"]]);
    assert.equal(filtered.selected(), savedWork);
    assert.equal(filtered.canProceed(), true);
    filtered.dispose();

    const newsCalls = [];
    let linked = [];
    let categories = [{ id: "group-1", name: "Group", headerImageUrl: null }];
    const newsApi = {
        categories: () => Promise.resolve({ ok: true, data: categories }),
        createCategory: fields => {
            newsCalls.push(["create", fields.name]);
            categories = categories.concat({ id: "group-2", name: fields.name, headerImageUrl: null });
            return Promise.resolve({ ok: true, data: { id: "group-2" } });
        },
        uploadImage: file => {
            newsCalls.push(["upload", file.name]);
            return Promise.resolve({ ok: true, data: { id: "image-1" } });
        },
        saveCategory: (id, fields) => {
            newsCalls.push(["header", id, fields.headerImageId]);
            return Promise.resolve({ ok: true });
        }
    };
    const newsHttp = {
        get: () => Promise.resolve({ ok: true, data: linked }),
        put: url => {
            newsCalls.push(["link", url]);
            const id = url.split("/").at(-1);
            linked = linked.concat({ target: { resourceId: id }, title: id, url: "#/news?category=" + id });
            return Promise.resolve({ ok: true });
        },
        delete: url => {
            const id = url.split("/").at(-1);
            linked = linked.filter(group => group.target.resourceId !== id);
            return Promise.resolve({ ok: true });
        }
    };
    const newsSession = { generation: ko.observable(1), grants: ko.observable([]), hasGrant: grant => grant === "News.Write" };
    const NewsManager = moduleOf("components/worknewsgroups.js", {
        ko, "models/i18n": { t: key => key }, "models/session": newsSession,
        "models/contentlocale": locale, "models/news": newsApi, "models/http": newsHttp,
        "text!modules/fansub/components/worknewsgroups.html": ""
    }).viewModel;
    let newsGuard;
    const newsManager = new NewsManager({ propertyId, workId: item.id, parentBusy: ko.observable(false),
        registerChildGuard: guard => { newsGuard = guard; return () => {}; } });
    await new Promise(resolve => setImmediate(resolve));
    newsManager.categoryId("group-1");
    await newsManager.link();
    assert.equal(newsManager.groups().length, 1);
    newsManager.chooseImage(null, { target: { files: [{ name: "header.png" }], value: "file" } });
    confirm = false;
    assert.equal(newsGuard(), false);
    confirm = true;
    await newsManager.uploadImage();
    assert.deepEqual(newsCalls.at(-1), ["header", "group-1", "image-1"]);
    newsManager.newName("New group");
    await newsManager.create();
    assert.equal(newsManager.groups().length, 2);
    await newsManager.unlink(newsManager.groups()[0]);
    assert.equal(newsManager.groups().length, 1);
    newsManager.dispose();

    assert.equal(moduleOf("controllers/workmanager.js", {
        "modules/fansub/controllers/admin": { subpage: page => page }
    }), "works");
    assert.match(fs.readFileSync(path.join(root, "views/workmanager.html"), "utf8"), /propertyId: propertyId/);

    const markup = fs.readFileSync(path.join(root, "components/workmanager.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/workmanager.js"), "utf8");
    const newsMarkup = fs.readFileSync(path.join(root, "components/worknewsgroups.html"), "utf8");
    const newsScript = fs.readFileSync(path.join(root, "components/worknewsgroups.js"), "utf8");
    const assignedTeamMarkup = markup.split('data-bind="foreach: teamAssignments().items"')[1].split("</ul>")[0];
    const shortCodeBinding = assignedTeamMarkup.match(/<span class="text-muted" data-bind="([^"]+)"/)[1];
    const bindings = ko.bindingProvider.instance.parseBindingsString(shortCodeBinding, { $data: assignment }, {});
    assert.equal(bindings.text, "ASSIGNED");
    assert.match(markup, /<!-- ko with: selected -->\s*<div class="mt-3">\s*<content-age params="entityType: 'Work', id: id, allowed: \$parent\.canWrite">/);
    assert.match(markup, /<!-- ko ifnot: selected -->\s*<p[^>]+fansub\.covers\.saveWorkFirst/);
    assert.match(markup, /<!-- ko if: selected -->\s*<section[^>]+visible: workTab\(\) === 'details' \|\| workTab\(\) === 'cover'/);
    assert.ok(markup.indexOf("fansub.covers.workTitle") < markup.indexOf("fansub.workTeams.title"));
    for (const match of (markup + newsMarkup).matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.works\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
        for (const match of (markup + script + newsMarkup + newsScript).matchAll(/['"](fansub\.(?:covers|workTeams|workNews)\.[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
        for (const key of ["fansub.catalogUi.manageVolumesChapters", "fansub.catalogUi.manageSeasonsEpisodes"]) {
            assert.ok(messages[key], key);
        }
    }
    const propertyMarkup = fs.readFileSync(path.join(root, "components/propertymanager.html"), "utf8");
    assert.match(propertyMarkup, /worksHref\(\$data\)/);
    assert.match(propertyMarkup, /worksHref\(selected\(\)\)/);
    assert.match(markup, /fansub\.admin\.title[\s\S]*text: propertyName/);
    assert.match(markup, /href: unitsHref\(selected\(\)\).*click: canLeave/);
    assert.match(markup, /breadcrumb-item"><a href="#\/manage\/fansub\/admin\?tab=catalog" data-bind="click: canLeave/);
    for (const target of ["relationships", "aliases", "genres"]) {
        const link = markup.split("<a ").find(part => part.includes("detailHref(selected(), '" + target + "')"));
        assert.match(link, /click: canLeave/);
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
