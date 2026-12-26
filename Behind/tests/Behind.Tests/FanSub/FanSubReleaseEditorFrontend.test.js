const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

async function settled() {
    await new Promise(resolve => setImmediate(resolve));
}

async function main() {
    const calls = [];
    let confirmed = false;
    const grantOverride = ko.observable(null);
    let pageFailure = false;
    let pageLifecycleResponse = { ok: true };
    let submitted = false;
    let activePages = [
        { id: "p1", version: 1, lifecycleToken: 5, fileName: "1.png" },
        { id: "p2", version: 2, lifecycleToken: 6, fileName: "2.png" }
    ];
    let deletedPages = [];
    const pageListCalls = [];
    let activeDeliveries = [
        { id: "d1", version: 1, lifecycleToken: 11, kind: 1, name: "Subtitles", address: "https://example.org/subtitles" }
    ];
    let deletedDeliveries = [];
    let deliveryLifecycleResponse = { ok: true };
    const deliveryListCalls = [];
    let updateResponse = { ok: true, data: { id: "r", version: 3 } };
    const release = {
        id: "r", version: 2, status: 0, description: "before", locale: "en-US",
        intellectualPropertyId: "ip", workId: "w", workUnitId: "u", workKind: 0,
        isDeleted: false, lifecycleToken: 0
    };
    const list = { items: [release], page: 1, pageCount: 1 };
    const editor = {
        releases: () => Promise.resolve({ ok: true, data: { items: list } }),
        pages: (_, version, deleted) => {
            pageListCalls.push([version, !!deleted]);
            return Promise.resolve(pageFailure ? { ok: false, status: 500 } : { ok: true, data: {
                pages: deleted ? deletedPages : activePages, version
            } });
        },
        deliveries: (_, version, deleted) => {
            deliveryListCalls.push([version, !!deleted]);
            return Promise.resolve({ ok: true, data: { items: (deleted ? deletedDeliveries : activeDeliveries).slice() } });
        },
        deleteDelivery: (id, version, item) => {
            calls.push(["deleteDelivery", id, version, item.id, item.version, item.lifecycleToken]);
            if (deliveryLifecycleResponse.ok) {
                const index = activeDeliveries.findIndex(delivery => delivery.id === item.id);
                if (index >= 0) { deletedDeliveries.push(Object.assign({}, activeDeliveries.splice(index, 1)[0], { lifecycleToken: item.lifecycleToken + 1 })); }
            }
            return Promise.resolve(deliveryLifecycleResponse);
        },
        restoreDelivery: (id, version, item) => {
            calls.push(["restoreDelivery", id, version, item.id, item.version, item.lifecycleToken]);
            if (deliveryLifecycleResponse.ok) {
                const index = deletedDeliveries.findIndex(delivery => delivery.id === item.id);
                if (index >= 0) { activeDeliveries.push(Object.assign({}, deletedDeliveries.splice(index, 1)[0], { lifecycleToken: item.lifecycleToken + 1 })); }
            }
            return Promise.resolve(deliveryLifecycleResponse);
        },
        hardDeleteDelivery: (id, version, item) => {
            calls.push(["hardDeleteDelivery", id, item.id, item.version, item.lifecycleToken]);
            if (deliveryLifecycleResponse.ok) {
                const index = deletedDeliveries.findIndex(delivery => delivery.id === item.id);
                if (index >= 0) { deletedDeliveries.splice(index, 1); }
            }
            return Promise.resolve(deliveryLifecycleResponse);
        },
        credits: () => Promise.resolve({ ok: true, data: {
            credits: { items: [], page: 1, pageCount: 0 }
        } }),
        teams: () => Promise.resolve({ ok: true, data: { items: { items: [], page: 1, pageCount: 0 } } }),
        checklist: () => Promise.resolve({ ok: true, data: {
            items: { items: [], page: 1, pageCount: 0 }, progress: null, isSubmitted: submitted
        } }),
        update: (id, body) => {
            calls.push(["update", id, body]);
            if (updateResponse.ok) {
                list.items = [Object.assign({}, release, { version: updateResponse.data.version, description: body.description })];
            }
            return Promise.resolve(updateResponse);
        },
        reorder: (id, version, pages) => {
            calls.push(["reorder", id, version, JSON.parse(JSON.stringify(pages))]);
            return Promise.resolve({ ok: true });
        },
        deletePage: (id, version, page) => {
            calls.push(["deletePage", id, version, page.id, page.version, page.lifecycleToken]);
            if (pageLifecycleResponse.ok) {
                const index = activePages.findIndex(item => item.id === page.id);
                if (index >= 0) { deletedPages.push(activePages.splice(index, 1)[0]); }
            }
            return Promise.resolve(pageLifecycleResponse);
        },
        restorePage: (id, version, page) => {
            calls.push(["restorePage", id, version, page.id, page.version, page.lifecycleToken]);
            if (pageLifecycleResponse.ok) {
                const index = deletedPages.findIndex(item => item.id === page.id);
                if (index >= 0) { activePages.push(deletedPages.splice(index, 1)[0]); }
            }
            return Promise.resolve(pageLifecycleResponse);
        },
        hardDeletePage: (id, version, page) => {
            calls.push(["hardDeletePage", id, version, page.id, page.version, page.lifecycleToken]);
            if (pageLifecycleResponse.ok) {
                const index = deletedPages.findIndex(item => item.id === page.id);
                if (index >= 0) { deletedPages.splice(index, 1); }
            }
            return Promise.resolve(pageLifecycleResponse);
        },
        addCredit: (id, body) => { calls.push(["credit", id, body]); return Promise.resolve({ ok: true }); },
        publish: () => Promise.resolve({ ok: false, status: 409, data: {
            reason: "An approved submission for this exact release version is required."
        } }),
        saveChecklist: (id, item, draft) => {
            calls.push(["checklist", id, item, draft]);
            return Promise.resolve({ ok: true });
        },
        complete: (id, version, team) => {
            calls.push(["complete", id, version, team]);
            submitted = true;
            return Promise.resolve({ ok: true, data: { published: false } });
        },
        accounts: () => Promise.resolve({ ok: true, data: { items: [{ id: "account", label: "Person#tag" }] } })
    };
    const session = {
        generation: ko.observable(1),
        grants: ko.observable([]),
        hasGrant: grant => {
            session.grants();
            const grants = grantOverride();
            return grants === null || grants.includes(grant);
        }
    };
    const contentLocale = {
        current: ko.observable(null),
        locales: ko.observableArray([
            { code: "en-US", name: "English (International)" },
            { code: "hu", name: "Magyar" },
            { code: "hu-HU", name: "Magyar" }
        ])
    };
    const languageI18n = { locale: ko.observable("en-US") };
    let languages;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/models/languages.js"), "utf8"), {
        define: (names, factory) => { languages = factory(...names.map(name => ({
            "models/i18n": languageI18n, "models/contentlocale": contentLocale
        })[name])); }
    });
    const apiCalls = [];
    let editorApi;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/models/editor.js"), "utf8"), {
        define: (_, factory) => {
            editorApi = factory({
                get: path => { apiCalls.push(["get", path]); return Promise.resolve({}); },
                post: (path, body) => { apiCalls.push(["post", path, body]); return Promise.resolve({}); }
            }, { upload: () => Promise.resolve({}) });
        },
        encodeURIComponent, Promise
    });
    await editorApi.releases(2, { workUnitId: "unit", locale: "en-US", deleted: true });
    assert.equal(apiCalls[0][1],
        "/fansub/manage/releases?page=2&pageSize=20&workUnitId=unit&locale=en-US&deleted=true");
    await editorApi.deleteRelease("r", 3, 5);
    await editorApi.restoreRelease("r", 3, 6);
    await editorApi.hardDeleteRelease("r", 3, 7);
    assert.deepEqual(JSON.parse(JSON.stringify(apiCalls.slice(1).map(call => call.slice(1)))), [
        ["/fansub/manage/releases/r/delete/observed", { expectedVersion: 3, expectedLifecycleToken: 5 }],
        ["/fansub/manage/releases/r/restore/observed", { expectedVersion: 3, expectedLifecycleToken: 6 }],
        ["/fansub/manage/releases/r/hard/delete/observed", { expectedVersion: 3, expectedLifecycleToken: 7 }]
    ]);
    await editorApi.pages("r", 3);
    await editorApi.pages("r", 3, true);
    await editorApi.deletePage("r", 3, { id: "page", version: 4, lifecycleToken: 8 });
    await editorApi.restorePage("r", 3, { id: "page", version: 4, lifecycleToken: 9 });
    await editorApi.hardDeletePage("r", 3, { id: "page", version: 4, lifecycleToken: 10 });
    assert.deepEqual(JSON.parse(JSON.stringify(apiCalls.slice(4).map(call => call.slice(1)))), [
        ["/fansub/manage/releases/r/pages?releaseVersion=3"],
        ["/fansub/manage/releases/r/pages?releaseVersion=3&deleted=true"],
        ["/fansub/manage/releases/r/pages/page/delete/observed",
            { releaseVersion: 3, expectedPageVersion: 4, expectedLifecycleToken: 8 }],
        ["/fansub/manage/releases/r/pages/page/restore/observed",
            { releaseVersion: 3, expectedPageVersion: 4, expectedLifecycleToken: 9 }],
        ["/fansub/manage/releases/r/pages/page/hard/delete/observed",
            { releaseVersion: 3, expectedPageVersion: 4, expectedLifecycleToken: 10 }]
    ]);
    await editorApi.deliveries("r", 3);
    await editorApi.deliveries("r", 3, true);
    await editorApi.deleteDelivery("r", 3, { id: "delivery", version: 4, lifecycleToken: 11 });
    await editorApi.restoreDelivery("r", 3, { id: "delivery", version: 4, lifecycleToken: 12 });
    await editorApi.hardDeleteDelivery("r", 3, { id: "delivery", version: 4, lifecycleToken: 13 });
    assert.deepEqual(JSON.parse(JSON.stringify(apiCalls.slice(9).map(call => call.slice(1)))), [
        ["/fansub/manage/releases/r/deliveries?releaseVersion=3"],
        ["/fansub/manage/releases/r/deliveries?releaseVersion=3&deleted=true"],
        ["/fansub/manage/releases/r/deliveries/delivery/delete/observed",
            { releaseVersion: 3, expectedVersion: 4, expectedLifecycleToken: 11 }],
        ["/fansub/manage/releases/r/deliveries/delivery/restore/observed",
            { releaseVersion: 3, expectedVersion: 4, expectedLifecycleToken: 12 }],
        ["/fansub/manage/releases/r/deliveries/delivery/hard/delete/observed",
            { expectedVersion: 4, expectedLifecycleToken: 13 }]
    ]);
    const deps = {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": contentLocale,
        "modules/fansub/models/editor": editor,
        "modules/fansub/models/languages": languages,
        "text!modules/fansub/components/releaseeditor.html": ""
    };
    let component;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/components/releaseeditor.js"), "utf8"), {
        define: (names, factory) => { component = factory(...names.map(name => deps[name])); },
        Promise, Error, Object, Number, window: { confirm: () => confirmed }
    });
    const view = new component.viewModel();
    await settled();
    assert.equal(view.localeOptions().find(option => option.code === "en").label, "English (en)");
    assert.equal(view.localeOptions().find(option => option.code === "hu").label, "Hungarian (hu)");
    assert.ok(view.localeOptions().every(option => /^[a-z]{2}$/.test(option.code)));
    assert.equal(languages.label("en-US"), "American English (en-US)");
    assert.equal(languages.label("en US&x"), "en US&x");
    languageI18n.locale("hu-HU");
    assert.equal(view.localeOptions().find(option => option.code === "en").label, "angol (en)");
    assert.equal(view.localeOptions().find(option => option.code === "hu").label, "magyar (hu)");
    languageI18n.locale("en-US");
    assert.ok(view.localeOptions().some(option => option.code === "ja"));
    assert.ok(view.localeOptions().some(option => option.code === "es"));
    assert.equal(view.hasLocaleOptions(), true);
    const localeChoices = contentLocale.locales().slice();
    contentLocale.locales([]);
    assert.equal(view.hasLocaleOptions(), true);
    contentLocale.locales(localeChoices);
    assert.equal(view.hasLocale(), false);
    view.locale(undefined);
    assert.equal(view.hasLocale(), false);
    view.locale("hu-HU");
    assert.equal(view.hasLocale(), true);
    assert.equal(view.locale(), "hu-HU");
    view.locale("");
    await view.selectRelease(release);
    assert.equal(view.pages().length, 2);
    assert.equal(view.supportsPages(), true);
    await view.selectRelease(Object.assign({}, release, { workKind: 1 }));
    assert.equal(view.supportsPages(), false);
    assert.equal(view.pages().length, 0);
    assert.equal(view.deliveries().length, 1);
    await view.selectRelease(Object.assign({}, release, { workKind: 4 }));
    assert.equal(view.supportsPages(), true);
    await view.selectRelease(release);
    const filterCalls = [];
    const participant = { id: "membership", teamId: "team", teamFullName: "Team", teamShortCode: "T" };
    editor.teams = (id, version, page, search) => {
        filterCalls.push(["teams", page, search]);
        return Promise.resolve({ ok: true, data: { items: { items: search ? [] : [participant], page, pageCount: 2 } } });
    };
    editor.checklist = (id, version, page, search, filter) => {
        filterCalls.push(["checklist", page, search, filter]);
        return Promise.resolve({ ok: true, data: {
            items: { items: [], page, pageCount: 2 }, progress: { total: 3, completed: 2 }, isSubmitted: submitted
        } });
    };
    editor.credits = (id, version, page, search, filter) => {
        filterCalls.push(["credits", page, search, filter]);
        return Promise.resolve({ ok: true, data: { credits: { items: [], page, pageCount: 2 } } });
    };
    await view.teamPage(1);
    view.teamId("team");
    view.participantSearch(" absent ");
    await view.searchParticipants();
    assert.equal(view.teamId(), "team");
    assert.equal(view.teamOptions()[0].teamId, "team");
    view.participantSearch("not yet applied");
    await view.teamPage(2);
    assert.deepEqual(filterCalls.slice(-1)[0], ["teams", 2, "absent"]);
    view.checklistSearch(" proof ");
    view.checklistFilter("false");
    await view.searchChecklist();
    await view.checklistPage(2);
    assert.deepEqual(filterCalls.slice(-1)[0], ["checklist", 2, "proof", "false"]);
    assert.equal(view.progress().total, 3);
    view.creditSearch(" Alice ");
    view.creditFilter("0");
    await view.searchCredits();
    await view.creditPage(2);
    assert.deepEqual(filterCalls.slice(-1)[0], ["credits", 2, "Alice", "0"]);
    filterCalls.length = 0;
    await view.movePage(view.pages()[0], 1);
    assert.ok(filterCalls.some(call => call[0] === "teams" && call[2] === "absent"));
    assert.ok(filterCalls.some(call => call[0] === "checklist" && call[2] === "proof" && call[3] === "false"));
    assert.ok(filterCalls.some(call => call[0] === "credits" && call[2] === "Alice" && call[3] === "0"));
    assert.deepEqual(calls[0], ["reorder", "r", 2, [
        { id: "p2", expectedVersion: 2 }, { id: "p1", expectedVersion: 1 }
    ]]);
    await view.deletePage(view.pages()[0]);
    assert.equal(calls.length, 1);
    confirmed = true;
    await view.deletePage(view.pages()[0]);
    assert.deepEqual(calls[1], ["deletePage", "r", 2, "p1", 1, 5]);
    const pageListCallsBeforeDeniedToggle = pageListCalls.length;
    grantOverride(["FanSubTranslationManagement.Delete"]);
    await view.toggleDeletedPages();
    assert.equal(view.showDeletedPages(), false);
    assert.equal(pageListCalls.length, pageListCallsBeforeDeniedToggle);
    grantOverride(null);
    await view.toggleDeletedPages();
    assert.equal(view.showDeletedPages(), true);
    assert.deepEqual(pageListCalls.at(-1), [2, true]);
    assert.deepEqual(Array.from(view.pages(), page => page.id), ["p1"]);
    grantOverride(["FanSubTranslationManagement.Delete"]);
    await view.restorePage(view.pages()[0]);
    assert.equal(calls.length, 2);
    grantOverride(null);
    confirmed = false;
    await view.restorePage(view.pages()[0]);
    assert.equal(calls.length, 2);
    confirmed = true;
    await view.restorePage(view.pages()[0]);
    assert.deepEqual(calls[2], ["restorePage", "r", 2, "p1", 1, 5]);
    assert.equal(view.notice(), "fansub.editor.pageRestored");
    assert.equal(view.pages().length, 0);

    await view.toggleDeletedPages();
    await view.deletePage(view.pages()[0]);
    await view.toggleDeletedPages();
    grantOverride(["FanSubTranslationManagement.Delete"]);
    await view.hardDeletePage(view.pages()[0]);
    assert.equal(calls.length, 4);
    grantOverride(null);
    confirmed = false;
    await view.hardDeletePage(view.pages()[0]);
    assert.equal(calls.length, 4);
    confirmed = true;
    await view.hardDeletePage(view.pages()[0]);
    assert.deepEqual(calls[4], ["hardDeletePage", "r", 2, "p2", 2, 6]);
    assert.equal(view.notice(), "fansub.editor.pagePermanentlyDeleted");
    await view.toggleDeletedPages();
    pageLifecycleResponse = { ok: false, status: 409 };
    await view.deletePage(view.pages()[0]);
    assert.deepEqual(calls[5], ["deletePage", "r", 2, "p1", 1, 5]);
    assert.equal(view.error(), "fansub.editor.conflict");
    assert.equal(view.detailsReady(), true);
    assert.equal(view.recoveryRequired(), false);
    pageLifecycleResponse = { ok: true };
    activePages = [
        { id: "p1", version: 1, lifecycleToken: 5, fileName: "1.png" },
        { id: "p2", version: 2, lifecycleToken: 6, fileName: "2.png" }
    ];
    activeDeliveries = [];
    deletedDeliveries = [
        { id: "d1", version: 1, lifecycleToken: 11, kind: 1, name: "Subtitles", address: "https://example.org/subtitles" }
    ];
    list.items = [Object.assign({}, release, { workKind: 1 })];
    await view.selectRelease(Object.assign({}, release, { workKind: 1 }));
    grantOverride(["FanSubTranslationManagement.Delete"]);
    const deliveryListCallsBeforeDeniedToggle = deliveryListCalls.length;
    await view.toggleDeletedDeliveries();
    assert.equal(view.showDeletedDeliveries(), false);
    assert.equal(deliveryListCalls.length, deliveryListCallsBeforeDeniedToggle);
    grantOverride(null);
    await view.toggleDeletedDeliveries();
    assert.equal(view.showDeletedDeliveries(), true);
    assert.deepEqual(deliveryListCalls.at(-1), [2, true]);
    grantOverride(["FanSubTranslationManagement.Delete"]);
    await view.restoreDelivery(view.deliveries()[0]);
    assert.equal(calls.filter(call => call[0] === "restoreDelivery").length, 0);
    grantOverride(null);
    confirmed = false;
    await view.restoreDelivery(view.deliveries()[0]);
    assert.equal(calls.filter(call => call[0] === "restoreDelivery").length, 0);
    confirmed = true;
    await view.restoreDelivery(view.deliveries()[0]);
    assert.deepEqual(calls.find(call => call[0] === "restoreDelivery"),
        ["restoreDelivery", "r", 2, "d1", 1, 11]);
    assert.equal(view.notice(), "fansub.delivery.restored");
    assert.equal(view.deliveries().length, 0);

    await view.toggleDeletedDeliveries();
    grantOverride(["RawDatabase.Manage"]);
    await view.deleteDelivery(view.deliveries()[0]);
    assert.equal(calls.filter(call => call[0] === "deleteDelivery").length, 0);
    grantOverride(null);
    confirmed = false;
    await view.deleteDelivery(view.deliveries()[0]);
    assert.equal(calls.filter(call => call[0] === "deleteDelivery").length, 0);
    confirmed = true;
    await view.deleteDelivery(view.deliveries()[0]);
    assert.deepEqual(calls.find(call => call[0] === "deleteDelivery"),
        ["deleteDelivery", "r", 2, "d1", 1, 12]);
    assert.equal(view.notice(), "fansub.delivery.removed");
    await view.toggleDeletedDeliveries();
    deliveryLifecycleResponse = { ok: false, status: 409 };
    await view.restoreDelivery(view.deliveries()[0]);
    assert.equal(view.error(), "fansub.editor.conflict");
    assert.equal(view.detailsReady(), true);
    assert.equal(view.recoveryRequired(), false);
    deliveryLifecycleResponse = { ok: true };
    grantOverride(["FanSubTranslationManagement.Delete"]);
    await view.hardDeleteDelivery(view.deliveries()[0]);
    assert.equal(calls.filter(call => call[0] === "hardDeleteDelivery").length, 0);
    grantOverride(null);
    confirmed = false;
    await view.hardDeleteDelivery(view.deliveries()[0]);
    assert.equal(calls.filter(call => call[0] === "hardDeleteDelivery").length, 0);
    confirmed = true;
    await view.hardDeleteDelivery(view.deliveries()[0]);
    assert.deepEqual(calls.find(call => call[0] === "hardDeleteDelivery"),
        ["hardDeleteDelivery", "r", "d1", 1, 13]);
    assert.equal(view.notice(), "fansub.delivery.permanentlyDeleted");
    assert.equal(view.deliveries().length, 0);
    await view.toggleDeletedDeliveries();

    view.description("after");
    await view.saveDescription();
    assert.equal(calls.find(call => call[0] === "update")[2].expectedVersion, 2);
    assert.equal(view.release().version, 3);
    updateResponse = { ok: false, status: 409 };
    await view.saveDescription();
    assert.equal(view.error(), "fansub.editor.conflict");
    assert.equal(view.release().version, 3);
    view.personName("Translator");
    view.position("Translation");
    view.scope("1");
    view.accountId("account");
    await view.addCredit();
    assert.equal(view.error(), "fansub.editor.selectAccount");
    await view.findAccount();
    assert.equal(view.accountChoices().length, 1);
    view.chooseAccount(view.accountChoices()[0]);
    await view.addCredit();
    const credit = calls.find(call => call[0] === "credit")[2];
    assert.equal(credit.accountId, "account");
    assert.equal(credit.ownerId, "w");
    assert.equal(credit.releaseVersion, 3);
    view.editChecklist({ id: "c", version: 5, locale: "en-US", text: "Proofread", completed: false });
    view.checklistCompleted(true);
    await view.saveChecklist();
    const checklist = calls.find(call => call[0] === "checklist")[3];
    assert.equal(checklist.expectedVersion, 5);
    assert.equal(checklist.releaseVersion, 3);
    assert.equal(checklist.completed, true);
    await view.selectRelease(Object.assign({}, view.release(), { workKind: 1 }));
    view.teamId("team");
    const pendingPage = { name: "page.png" };
    view.selectFile(null, { target: { files: [pendingPage], value: "files" } });
    await view.submit();
    assert.equal(view.error(), "fansub.editor.pendingPageUpload");
    view.removeFile(pendingPage);
    view.deliveryAddress("https://example.org/file");
    await view.submit();
    assert.equal(view.error(), "fansub.delivery.pendingLink");
    view.deliveryAddress("");
    const pendingFile = { name: "subtitles.zip" }, secondFile = { name: "other.srt" };
    view.selectDeliveryFile(null, { target: { files: [pendingFile, secondFile], value: "files" } });
    editor.uploadDelivery = () => Promise.resolve({ ok: false, status: 404 });
    await view.submit();
    assert.equal(view.error(), "fansub.editor.uploadUnavailable");
    assert.deepEqual(Array.from(view.deliveryFiles()), [pendingFile, secondFile]);
    let failSecond = true;
    const uploadedItems = [];
    editor.deliveries = () => Promise.resolve({ ok: true, data: { items: uploadedItems.slice() } });
    editor.uploadDelivery = (team, id, version, file) => {
        calls.push(["uploadDelivery", team, id, version, file]);
        if (failSecond && file === secondFile) { return Promise.resolve({ ok: false, status: 400 }); }
        uploadedItems.push({ id: file.name, name: file.name });
        return Promise.resolve({ ok: true });
    };
    await view.submit();
    assert.deepEqual(calls.find(call => call[0] === "uploadDelivery"),
        ["uploadDelivery", "team", "r", 3, pendingFile]);
    assert.deepEqual(Array.from(view.deliveryFiles()), [secondFile]);
    assert.equal(view.deliveries()[0].name, "subtitles.zip");
    assert.equal(view.notice(), "fansub.delivery.uploadedBeforeCompletion");
    assert.equal(calls.some(call => call[0] === "complete"), false);
    failSecond = false;
    const complete = editor.complete;
    editor.complete = (...args) => {
        calls.push(["failedComplete", ...args]);
        return Promise.resolve({ ok: false, status: 409 });
    };
    await view.submit();
    assert.equal(view.deliveryFiles().length, 0);
    assert.equal(view.error(), "fansub.editor.conflict");
    editor.complete = complete;
    await view.submit();
    assert.deepEqual(calls.find(call => call[0] === "complete"), ["complete", "r", 3, "team"]);
    assert.equal(calls.filter(call => call[0] === "uploadDelivery" && call[4] === pendingFile).length, 1);
    assert.equal(calls.filter(call => call[0] === "uploadDelivery" && call[4] === secondFile).length, 2);
    assert.equal(view.notice(), "fansub.editor.submitted");
    assert.equal(view.submitted(), true);
    await view.selectRelease(view.release());
    assert.equal(view.submitted(), true);
    assert.equal(view.participantSearch(), "");
    assert.equal(view.checklistFilter(), "");
    assert.equal(view.creditFilter(), "");
    assert.equal(view.teamId(), "");
    view.accountId("changed");
    assert.equal(view.account(), null);
    await view.publish();
    assert.equal(view.error(), "fansub.editor.needsApproval");
    editor.publish = () => Promise.resolve({ ok: false, status: 409, data: {
        reason: "The release requires at least one delivery file or link."
    } });
    await view.publish();
    assert.equal(view.error(), "fansub.delivery.requiredForPublication");
    await view.selectRelease(Object.assign({}, view.release(), { workKind: 0 }));
    pageFailure = true;
    await view.movePage(view.pages()[0], 1);
    assert.equal(view.error(), "fansub.editor.refreshFailed");
    assert.equal(view.detailsReady(), false);
    view.personName("private draft");
    let finish;
    editor.releases = () => new Promise(resolve => { finish = resolve; });
    contentLocale.current("hu-HU");
    assert.equal(view.release(), null);
    assert.equal(view.releases().items.length, 0);
    assert.equal(view.personName(), "");
    view.dispose();
    finish({ ok: true, data: { items: list } });
    await settled();
    assert.equal(view.releases().items.length, 0);

    let discardResponse = { ok: false, status: 409 };
    let discardCalls = 0;
    pageFailure = false;
    const restored = Object.assign({}, release, { version: 3, status: 1, description: "Published" });
    list.items = [release];
    editor.releases = () => Promise.resolve({ ok: true, data: { items: list } });
    editor.discard = (id, version) => {
        discardCalls++;
        assert.equal(id, "r");
        assert.equal(version, 2);
        if (discardResponse.ok) { list.items = [restored]; }
        return Promise.resolve(discardResponse);
    };
    const discardView = new component.viewModel();
    await settled();
    await discardView.selectRelease(release);
    discardView.personName("Unsaved credit");
    confirmed = false;
    await discardView.discard();
    assert.equal(discardCalls, 0);
    confirmed = true;
    await discardView.discard();
    assert.equal(discardView.error(), "fansub.editor.conflict");
    assert.equal(discardView.personName(), "Unsaved credit");
    discardResponse = { ok: true, data: { id: "r", version: 3 } };
    await discardView.discard();
    assert.equal(discardView.release().status, 1);
    assert.equal(discardView.release().version, 3);
    assert.equal(discardView.personName(), "");
    assert.equal(discardView.notice(), "fansub.editor.draftDiscarded");
    discardView.dispose();

    list.items = [release];
    editor.discard = () => {
        list.items = [];
        return Promise.resolve({ ok: true, data: { id: "r", version: 3 } });
    };
    const standaloneDiscard = new component.viewModel();
    await settled();
    await standaloneDiscard.selectRelease(release);
    await standaloneDiscard.discard();
    assert.equal(standaloneDiscard.release(), null);
    assert.equal(standaloneDiscard.notice(), "fansub.editor.draftDiscarded");
    standaloneDiscard.dispose();

    list.items = [release];
    editor.discard = () => {
        list.items = [Object.assign({}, release, { version: 4, description: "New draft" })];
        return Promise.resolve({ ok: true, data: { id: "r", version: 3 } });
    };
    const reopenedDiscard = new component.viewModel();
    await settled();
    await reopenedDiscard.selectRelease(release);
    await reopenedDiscard.discard();
    assert.equal(reopenedDiscard.release().version, 4);
    assert.equal(reopenedDiscard.detailsReady(), true);
    assert.equal(reopenedDiscard.pages().length, 2);
    reopenedDiscard.dispose();

    const animeDraft = Object.assign({}, release, { version: 5, workKind: 1 });
    const animePublished = Object.assign({}, animeDraft, { version: 6, status: 1 });
    list.items = [animeDraft];
    submitted = true;
    let publishCalls = 0;
    editor.releases = () => Promise.resolve({ ok: true, data: { items: list } });
    editor.publish = (id, version) => {
        publishCalls++;
        assert.equal(id, animeDraft.id);
        assert.equal(version, animeDraft.version);
        list.items = [animePublished];
        return Promise.resolve({ ok: true, data: { id, version: 6 } });
    };
    const approvedAnime = new component.viewModel();
    await settled();
    await approvedAnime.selectRelease(animeDraft);
    assert.equal(approvedAnime.submitted(), true);
    assert.equal(approvedAnime.supportsPages(), false);
    await approvedAnime.submit();
    assert.equal(publishCalls, 1);
    assert.equal(approvedAnime.error(), "");
    assert.equal(approvedAnime.release().status, 1);
    assert.equal(approvedAnime.release().version, 6);
    approvedAnime.dispose();

    submitted = false;
    list.items = [animeDraft];
    editor.complete = () => {
        list.items = [animePublished];
        return Promise.resolve({ ok: true, data: { id: animePublished.id, version: 6, published: true } });
    };
    const immediateAnime = new component.viewModel();
    await settled();
    await immediateAnime.selectRelease(animeDraft);
    immediateAnime.teamId("team");
    await immediateAnime.submit();
    assert.equal(immediateAnime.release().status, 1);
    assert.equal(immediateAnime.notice(), "fansub.editor.publishedNow");
    immediateAnime.dispose();

    const published = Object.assign({}, release, { version: 7, status: 1, description: "Published chapter" });
    list.items = [published];
    pageFailure = false;
    submitted = false;
    editor.releases = () => Promise.resolve({ ok: true, data: { items: list } });
    updateResponse = { ok: true, data: { id: "r", version: 8 } };
    const revision = new component.viewModel();
    await settled();
    await revision.selectRelease(published);
    assert.equal(revision.isDraft(), false);
    assert.equal(revision.pages().length, 0);
    await revision.saveDescription();
    assert.equal(calls.at(-1)[0], "update");
    assert.equal(calls.at(-1)[2].expectedVersion, 7);
    assert.equal(calls.at(-1)[2].description, "Published chapter");
    assert.equal(revision.isDraft(), true);
    assert.equal(revision.release().version, 8);
    assert.deepEqual(Array.from(revision.pages(), page => page.fileName), ["1.png", "2.png"]);
    assert.equal(revision.notice(), "fansub.editor.revisionStarted");
    revision.dispose();

    list.items = [published];
    updateResponse = { ok: false, status: 409 };
    const conflictingRevision = new component.viewModel();
    await settled();
    await conflictingRevision.selectRelease(published);
    await conflictingRevision.saveDescription();
    assert.equal(conflictingRevision.error(), "fansub.editor.conflict");
    assert.equal(conflictingRevision.isDraft(), false);
    assert.equal(conflictingRevision.notice(), "");
    conflictingRevision.dispose();

    const unitId = "11111111-1111-1111-1111-111111111111";
    const createdId = "22222222-2222-2222-2222-222222222222";
    const unit = { id: unitId, name: "Chapter 1", workName: "Volume", intellectualPropertyName: "Series" };
    const otherUnit = Object.assign({}, unit, { id: "33333333-3333-3333-3333-333333333333", name: "Other" });
    const created = Object.assign({}, release, {
        id: createdId, workUnitId: unitId, workUnitName: unit.name,
        workName: unit.workName, intellectualPropertyName: unit.intellectualPropertyName
    });
    const searches = [];
    let creates = 0;
    let createResult = { ok: true, data: { id: createdId } };
    let listFails = false;
    let unitFirst = true;
    let filteredItems = [created];
    const releaseCalls = [];
    const createBodies = [];
    editor.workUnits = (search, page) => {
        searches.push([search, page]);
        return Promise.resolve({ ok: true, data: { items: {
            items: page === 2 || unitFirst ? [unit] : [otherUnit], page, pageCount: 2
        } } });
    };
    editor.releases = (page, filters) => {
        releaseCalls.push({ page, filters });
        return Promise.resolve(listFails
        ? { ok: false, status: 500 }
        : { ok: true, data: { items: {
            items: filters ? filteredItems : page === 2 ? [created] : [], page, pageCount: 2
        } } });
    };
    editor.create = body => { creates++; createBodies.push(body); return Promise.resolve(createResult); };
    pageFailure = false;
    submitted = false;
    const linked = new component.viewModel({ unitId, unitName: "Untrusted hint",
        returnPropertyId: unitId, returnWorkId: createdId, returnPropertyName: "Series & more", returnWorkName: "Work / one" });
    await settled();
    assert.equal(linked.scopedToUnit, true);
    assert.equal(linked.canReturnToCatalog(), true);
    assert.equal(linked.catalogBackUrl, "#/manage/fansub/intellectual-properties/" + unitId
        + "/works/" + createdId + "/units?propertyName=Series%20%26%20more&workName=Work%20%2F%20one");
    linked.newDescription("Unsaved");
    confirmed = false;
    assert.equal(linked.navigateCatalog(), false);
    confirmed = true;
    assert.equal(linked.navigateCatalog(), true);
    linked.newDescription("");
    assert.equal(releaseCalls[0].filters.workUnitId, unitId);
    assert.equal(releaseCalls[0].filters.locale, undefined);
    assert.equal(linked.releases().items[0].id, createdId);
    await linked.nextReleases();
    assert.equal(linked.releases().page, 2);
    assert.equal(releaseCalls.at(-1).filters.workUnitId, unitId);
    await linked.previousReleases();
    assert.equal(linked.releases().page, 1);
    assert.equal(linked.selectedUnit().name, "Chapter 1");
    assert.deepEqual(searches, [["Untrusted hint", 1]]);
    linked.workSearch("Series");
    await linked.findWorkUnits(1);
    assert.deepEqual(searches[1], ["Series", 1]);
    linked.locale("en-US");
    await linked.createRelease();
    assert.equal(creates, 1);
    assert.equal(createBodies[0].locale, "en-US");
    assert.equal(linked.release().id, createdId);
    assert.equal(linked.teamsHref(), "#/manage/fansub/teams?fromUnit=" + unitId
        + "&fromRelease=" + createdId + "&fromLocale=en-US&returnPropertyId=" + unitId
        + "&returnWorkId=" + createdId + "&returnPropertyName=Series%20%26%20more&returnWorkName=Work%20%2F%20one");
    const linkedRelease = linked.release();
    linked.release(Object.assign({}, linkedRelease, { workUnitId: otherUnit.id }));
    assert.doesNotMatch(linked.teamsHref(), /returnPropertyId/);
    linked.release(linkedRelease);
    assert.equal(linked.releases().page, 1);
    assert.equal(releaseCalls.filter(call => call.filters && call.filters.locale).length, 1);
    assert.equal(releaseCalls.find(call => call.filters && call.filters.locale).filters.workUnitId, unitId);
    assert.equal(releaseCalls.find(call => call.filters && call.filters.locale).filters.locale, "en-US");
    assert.equal(linked.detailsReady(), true);
    assert.equal(linked.createLocked(), false);
    let teamComponent;
    const teamDeps = {
        ko, "models/i18n": deps["models/i18n"], "models/session": session, "models/contentlocale": contentLocale,
        "modules/fansub/models/teammanager": { list: () => Promise.resolve({ ok: true, data: {
            items: { items: [], page: 1, pageCount: 0, total: 0 }
        } }) }, "text!modules/fansub/components/teammanager.html": ""
    };
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/components/teammanager.js"), "utf8"), {
        define: (names, factory) => { teamComponent = factory(...names.map(name => teamDeps[name])); },
        Promise, URL, URLSearchParams, encodeURIComponent,
        window: { addEventListener() {}, removeEventListener() {} },
        document: { addEventListener() {}, removeEventListener() {} }
    });
    const teamParams = Object.fromEntries(new URLSearchParams(linked.teamsHref().split("?")[1]));
    const teamJourney = new teamComponent.viewModel(teamParams);
    await settled();
    const resumedParams = Object.fromEntries(new URLSearchParams(teamJourney.backUrl.split("?")[1]));
    teamJourney.dispose();
    const returned = new component.viewModel(Object.assign({}, resumedParams, {
        unitId, resumeId: resumedParams.resume, resumeLocale: resumedParams.locale
    }));
    await settled();
    assert.equal(returned.release().id, createdId);
    assert.equal(returned.catalogBackUrl, linked.catalogBackUrl);
    assert.equal(returned.selectedUnit().id, unitId);
    assert.equal(returned.workSearch(), unit.name);
    returned.dispose();
    linked.description("new text");
    await linked.saveDescription();
    assert.equal(linked.release().id, createdId);
    linked.dispose();

    const preserving = new component.viewModel({ unitId });
    await settled();
    await preserving.selectRelease(created);
    preserving.description("unsaved description");
    preserving.locale("en-US");
    confirmed = false;
    assert.equal(preserving.navigateTeams(), false);
    await preserving.selectRelease(release);
    assert.equal(preserving.release().id, createdId);
    confirmed = true;
    await preserving.createRelease();
    assert.equal(preserving.description(), "unsaved description");
    assert.equal(preserving.release().id, createdId);
    assert.equal(preserving.notice(), "fansub.editor.createdPreservingEdits");
    preserving.dispose();

    const invalid = new component.viewModel({ unitId: "not-a-guid" });
    await settled();
    assert.equal(invalid.selectedUnit(), null);
    invalid.unitId(unitId);
    invalid.locale("en-US");
    await invalid.createRelease();
    assert.equal(creates, 2);
    assert.equal(invalid.routeMessage(), "fansub.editor.linkedUnitInvalid");
    assert.equal(invalid.canReturnToCatalog(), false);
    invalid.dispose();

    const uncertain = new component.viewModel({ unitId });
    await settled();
    uncertain.locale("en-US");
    createResult = { ok: false, status: 0 };
    await uncertain.createRelease();
    assert.equal(uncertain.createLocked(), true);
    assert.equal(uncertain.recoveryRequired(), true);
    await uncertain.createRelease();
    assert.equal(creates, 3);
    await uncertain.load(1);
    assert.equal(uncertain.createLocked(), true);
    assert.equal(uncertain.recoveryRequired(), false);
    confirmed = false;
    uncertain.acknowledgeCreate();
    assert.equal(uncertain.createLocked(), true);
    confirmed = true;
    uncertain.acknowledgeCreate();
    assert.equal(uncertain.createLocked(), false);
    createResult = { ok: true, data: { id: createdId } };
    listFails = true;
    await uncertain.createRelease();
    assert.equal(uncertain.createLocked(), false);
    assert.equal(uncertain.notice(), "fansub.editor.createdManualRecovery");
    assert.equal(uncertain.error(), "");
    assert.equal(uncertain.release(), null);
    uncertain.dispose();

    createResult = { ok: true, data: {} };
    listFails = false;
    const missingId = new component.viewModel({ unitId });
    await settled();
    missingId.locale("en-US");
    await missingId.createRelease();
    assert.equal(missingId.createLocked(), false);
    assert.equal(missingId.recoveryRequired(), false);
    assert.equal(missingId.notice(), "fansub.editor.createdManualRecovery");
    assert.equal(missingId.release(), null);
    missingId.dispose();

    unitFirst = false;
    const searchStart = searches.length;
    const fallback = new component.viewModel({ unitId, unitName: "x".repeat(99) + "😀end" });
    await settled();
    assert.equal(fallback.workSearch(), "x".repeat(99));
    assert.equal(fallback.selectedUnit(), null);
    assert.equal(fallback.routeMessage(), "fansub.editor.linkedUnitUnavailable");
    assert.deepEqual(searches.slice(searchStart), [["x".repeat(99), 1]]);
    assert.equal(fallback.workChoices().pageCount, 2);
    assert.equal(fallback.workChoices().items[0].name, "Other");
    await fallback.findWorkUnits(2);
    assert.equal(fallback.selectedUnit(), null);
    fallback.chooseUnit(fallback.workChoices().items[0]);
    assert.equal(fallback.selectedUnit().name, "Chapter 1");
    fallback.dispose();
    const malformedHint = new component.viewModel({ unitId, unitName: "abc\uD800x" });
    await settled();
    assert.equal(malformedHint.workSearch(), "abc\uFFFDx");
    malformedHint.dispose();
    const fullPair = new component.viewModel({ unitId, unitName: "x".repeat(98) + "😀end" });
    await settled();
    assert.equal(fullPair.workSearch(), "x".repeat(98) + "😀");
    fullPair.dispose();
    unitFirst = true;
    const workUnitSearch = editor.workUnits;
    editor.workUnits = () => Promise.reject(new Error("network"));
    const unavailableUnit = new component.viewModel({ unitId, unitName: "Chapter 1" });
    await settled();
    assert.equal(unavailableUnit.selectedUnit(), null);
    assert.equal(unavailableUnit.workSearch(), "Chapter 1");
    assert.equal(unavailableUnit.routeMessage(), "fansub.editor.linkedUnitUnavailable");
    unavailableUnit.dispose();
    editor.workUnits = workUnitSearch;

    filteredItems = [Object.assign({}, created, { id: "33333333-3333-3333-3333-333333333333" })];
    createResult = { ok: true, data: { id: createdId } };
    const filteredStart = releaseCalls.length;
    const notFound = new component.viewModel({ unitId, unitName: "Chapter 1" });
    await settled();
    notFound.locale("en-US");
    await notFound.createRelease();
    assert.equal(notFound.release(), null);
    assert.equal(notFound.notice(), "fansub.editor.createdManualRecovery");
    assert.equal(notFound.error(), "");
    assert.equal(releaseCalls.slice(filteredStart).filter(call => call.filters && call.filters.locale).length, 1);
    notFound.dispose();

    filteredItems = [created];
    pageFailure = true;
    const failedDetails = new component.viewModel({ unitId });
    await settled();
    failedDetails.locale("en-US");
    await failedDetails.createRelease();
    assert.equal(failedDetails.notice(), "fansub.editor.createdManualRecovery");
    assert.equal(failedDetails.detailsReady(), false);
    failedDetails.dispose();
    pageFailure = false;

    const resumedRelease = Object.assign({}, created, { locale: "en US&x" });
    filteredItems = [resumedRelease];
    const resumeStart = releaseCalls.length;
    const searchesBeforeResume = searches.length;
    const resumed = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en US&x" });
    await settled();
    assert.equal(resumed.release().id, createdId);
    assert.equal(resumed.detailsReady(), true);
    assert.deepEqual(searches.slice(searchesBeforeResume), [[unit.name, 1]]);
    assert.equal(resumed.selectedUnit().id, unitId);
    assert.equal(resumed.routeMessage(), "");
    assert.equal(resumed.teamsHref(), "#/manage/fansub/teams?fromUnit=" + unitId
        + "&fromRelease=" + createdId + "&fromLocale=en%20US%26x");
    const resumeCalls = releaseCalls.slice(resumeStart).filter(call => call.filters && call.filters.locale);
    assert.equal(resumeCalls.length, 1);
    assert.equal(resumeCalls[0].page, 1);
    assert.equal(resumeCalls[0].filters.locale, "en US&x");
    resumed.dispose();
    unitFirst = false;
    const unmatchedResume = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en US&x" });
    await settled();
    assert.equal(unmatchedResume.release().id, createdId);
    assert.equal(unmatchedResume.selectedUnit(), null);
    assert.equal(unmatchedResume.routeMessage(), "fansub.editor.linkedUnitUnavailable");
    unmatchedResume.dispose();
    unitFirst = true;
    const savedWorkUnits = editor.workUnits;
    editor.workUnits = () => Promise.reject(new Error("lookup failed"));
    const failedUnitResume = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en US&x" });
    await settled();
    assert.equal(failedUnitResume.release().id, createdId);
    assert.equal(failedUnitResume.detailsReady(), true);
    assert.equal(failedUnitResume.selectedUnit(), null);
    assert.equal(failedUnitResume.routeMessage(), "fansub.editor.linkedUnitUnavailable");
    failedUnitResume.dispose();
    const pendingUnits = [];
    editor.workUnits = () => new Promise(resolve => pendingUnits.push(resolve));
    const previousLocale = contentLocale.current();
    const staleUnitResume = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en US&x" });
    await settled();
    contentLocale.current("fr-FR");
    await settled();
    assert.equal(pendingUnits.length, 2);
    pendingUnits[1]({ ok: true, data: { items: { items: [unit], page: 1, pageCount: 1 } } });
    await settled();
    pendingUnits[0]({ ok: true, data: { items: { items: [otherUnit], page: 1, pageCount: 1 } } });
    await settled();
    assert.equal(staleUnitResume.selectedUnit().id, unitId);
    assert.equal(staleUnitResume.routeMessage(), "");
    staleUnitResume.dispose();
    contentLocale.current(previousLocale);
    editor.workUnits = savedWorkUnits;
    session.hasGrant = grant => grant !== "FanSubTeamManagement.Write";
    const withoutTeamGrant = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en US&x" });
    await settled();
    assert.equal(withoutTeamGrant.canManageTeams(), false);
    withoutTeamGrant.dispose();
    session.hasGrant = grant => grant !== "FanSubCatalogManagement.Write";
    const withoutCatalogGrant = new component.viewModel({
        unitId, returnPropertyId: unitId, returnWorkId: createdId
    });
    await settled();
    assert.equal(withoutCatalogGrant.canReturnToCatalog(), false);
    withoutCatalogGrant.dispose();
    const invalidReturn = new component.viewModel({
        unitId, returnPropertyId: "../other", returnWorkId: createdId
    });
    assert.equal(invalidReturn.catalogBackUrl, "");
    assert.equal(invalidReturn.canReturnToCatalog(), false);
    invalidReturn.dispose();
    const malformedName = new component.viewModel({
        unitId, returnPropertyId: unitId, returnWorkId: createdId, returnPropertyName: "x\uD800"
    });
    assert.match(malformedName.catalogBackUrl, /propertyName=x%EF%BF%BD/);
    malformedName.dispose();
    session.hasGrant = () => true;

    for (const bad of [
        Object.assign({}, created, { workUnitId: "33333333-3333-3333-3333-333333333333" }),
        Object.assign({}, created, { locale: "hu-HU" }),
        Object.assign({}, created, { status: 1 }),
        Object.assign({}, created, { id: "33333333-3333-3333-3333-333333333333" })
    ]) {
        filteredItems = [bad];
        const rejected = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en-US" });
        await settled();
        assert.equal(rejected.release(), null);
        assert.equal(rejected.error(), "fansub.editor.resumeUnavailable");
        rejected.dispose();
    }
    const invalidStart = releaseCalls.length;
    const badResume = new component.viewModel({ unitId, resumeId: "../other", resumeLocale: "en-US" });
    await settled();
    assert.equal(badResume.error(), "fansub.editor.resumeUnavailable");
    assert.equal(releaseCalls.slice(invalidStart).filter(call => call.filters && call.filters.locale).length, 0);
    badResume.dispose();
    const badLocale = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en\uD800" });
    await settled();
    assert.equal(badLocale.error(), "fansub.editor.resumeUnavailable");
    badLocale.dispose();
    listFails = true;
    const failedResume = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en-US" });
    await settled();
    assert.equal(failedResume.release(), null);
    assert.ok(failedResume.error());
    failedResume.dispose();
    listFails = false;

    let finishLookups = [];
    editor.releases = (page, filters) => filters && filters.locale
        ? new Promise(resolve => finishLookups.push(resolve))
        : Promise.resolve({ ok: true, data: { items: { items: [], page, pageCount: 1 } } });
    const staleResume = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en-US" });
    await settled();
    contentLocale.current("de-DE");
    await settled();
    assert.equal(finishLookups.length, 2);
    finishLookups[0]({ ok: true, data: { items: { items: [created], page: 1, pageCount: 1 } } });
    await settled();
    assert.equal(staleResume.release(), null);
    finishLookups[1]({ ok: true, data: { items: { items: [created], page: 1, pageCount: 1 } } });
    await settled();
    assert.equal(staleResume.release().id, createdId);
    staleResume.dispose();
    editor.releases = page => Promise.resolve({ ok: true, data: {
        items: { items: [], page, pageCount: 1 }
    } });

    editor.upload = () => Promise.reject(new Error("network"));
    const uploadView = new component.viewModel();
    await settled();
    await uploadView.selectRelease(created);
    uploadView.teamId("team");
    uploadView.selectFile(null, { target: { files: [{ name: "page.png" }], value: "files" } });
    await uploadView.upload(false);
    assert.equal(uploadView.recoveryRequired(), true);
    assert.equal(uploadView.detailsReady(), false);
    assert.equal(uploadView.error(), "fansub.editor.mutationUncertain");
    uploadView.dispose();

    let resolveCreate;
    let pendingCalls = 0;
    editor.create = () => new Promise(resolve => { pendingCalls++; resolveCreate = resolve; });
    listFails = false;
    const stale = new component.viewModel({ unitId });
    await settled();
    stale.locale("en-US");
    const pending = stale.createRelease();
    await settled();
    await stale.createRelease();
    assert.equal(pendingCalls, 1);
    contentLocale.current("fr-FR");
    resolveCreate({ ok: false, status: 0 });
    await pending;
    await settled();
    assert.equal(stale.createLocked(), false);
    assert.equal(stale.release(), null);
    stale.dispose();

    session.hasGrant = grant => {
        session.grants();
        const grants = grantOverride();
        return grants === null || grants.includes(grant);
    };
    let activeReleases = [Object.assign({}, release, { lifecycleToken: 12 })];
    let deletedReleases = [];
    const lifecycleListCalls = [];
    const lifecycleCalls = [];
    editor.releases = (page, filters) => {
        lifecycleListCalls.push(filters);
        const items = filters && filters.deleted ? deletedReleases : activeReleases;
        return Promise.resolve({ ok: true, data: { items: { items, page, pageCount: 1 } } });
    };
    let lifecycleDeleteResponse = { ok: false, status: 409 };
    editor.deleteRelease = (id, version, token) => {
        lifecycleCalls.push(["delete", id, version, token]);
        if (lifecycleDeleteResponse.ok) {
            deletedReleases = [Object.assign({}, activeReleases[0], { isDeleted: true, lifecycleToken: 13 })];
            activeReleases = [];
        }
        return Promise.resolve(lifecycleDeleteResponse);
    };
    editor.restoreRelease = (id, version, token) => {
        lifecycleCalls.push(["restore", id, version, token]);
        activeReleases = [Object.assign({}, deletedReleases[0], { isDeleted: false, lifecycleToken: 14 })];
        deletedReleases = [];
        return Promise.resolve({ ok: true });
    };
    editor.hardDeleteRelease = (id, version, token) => {
        lifecycleCalls.push(["hardDelete", id, version, token]);
        deletedReleases = [];
        return Promise.resolve({ ok: true });
    };
    const lifecycleView = new component.viewModel();
    await settled();
    const activeRelease = lifecycleView.releases().items[0];
    confirmed = false;
    await lifecycleView.deleteRelease(activeRelease);
    assert.equal(lifecycleCalls.length, 0);
    confirmed = true;
    await lifecycleView.deleteRelease(activeRelease);
    assert.deepEqual(lifecycleCalls[0], ["delete", "r", 2, 12]);
    assert.equal(lifecycleListCalls.length, 2);
    assert.equal(lifecycleView.error(), "fansub.editor.conflict");
    lifecycleDeleteResponse = { ok: true };
    await lifecycleView.deleteRelease(lifecycleView.releases().items[0]);
    assert.equal(lifecycleView.releases().items.length, 0);
    assert.equal(lifecycleView.notice(), "fansub.editor.releaseDeleted");
    await lifecycleView.toggleDeleted();
    assert.equal(lifecycleListCalls.at(-1).deleted, true);
    const deletedRelease = lifecycleView.releases().items[0];
    await lifecycleView.restoreRelease(deletedRelease);
    assert.deepEqual(lifecycleCalls[2], ["restore", "r", 2, 13]);
    assert.equal(lifecycleView.releases().items.length, 0);
    assert.equal(lifecycleView.notice(), "fansub.editor.releaseRestored");

    deletedReleases = [Object.assign({}, release, { isDeleted: true, lifecycleToken: 15 })];
    await lifecycleView.load(1);
    grantOverride([]);
    assert.equal(lifecycleView.canManageDeletedRecords(), false);
    await lifecycleView.hardDeleteRelease(lifecycleView.releases().items[0]);
    assert.equal(lifecycleCalls.length, 3);
    grantOverride(null);
    confirmed = false;
    await lifecycleView.hardDeleteRelease(lifecycleView.releases().items[0]);
    assert.equal(lifecycleCalls.length, 3);
    confirmed = true;
    await lifecycleView.hardDeleteRelease(lifecycleView.releases().items[0]);
    assert.deepEqual(lifecycleCalls[3], ["hardDelete", "r", 2, 15]);
    assert.equal(lifecycleView.releases().items.length, 0);
    assert.equal(lifecycleView.notice(), "fansub.editor.releasePermanentlyDeleted");
    lifecycleView.dispose();

    let controllerPage;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/controllers/releaseeditor.js"), "utf8"), {
        define: (_, factory) => { controllerPage = factory({ subpage: page => page }); }
    });
    assert.equal(controllerPage, "releases");
    assert.match(fs.readFileSync(path.join(frontend, "modules/fansub/views/admin.html"), "utf8"),
        /params="unitId: unitId, unitName: unitName, resumeId: resumeId, resumeLocale: resumeLocale, returnPropertyId: returnPropertyId/);
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
