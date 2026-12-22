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
    let pageFailure = false;
    let submitted = false;
    let updateResponse = { ok: true, data: { id: "r", version: 3 } };
    const release = {
        id: "r", version: 2, status: 0, description: "before", locale: "en-US",
        intellectualPropertyId: "ip", workId: "w", workUnitId: "u", workKind: 0
    };
    const list = { items: [release], page: 1, pageCount: 1 };
    const editor = {
        releases: () => Promise.resolve({ ok: true, data: { items: list } }),
        pages: (_, version) => Promise.resolve(pageFailure ? { ok: false, status: 500 } : { ok: true, data: {
            pages: [{ id: "p1", version: 1, fileName: "1.png" }, { id: "p2", version: 2, fileName: "2.png" }], version
        } }),
        deliveries: () => Promise.resolve({ ok: true, data: { items: [{ id: "file", name: "subtitle.srt" }] } }),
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
        deletePage: (id, version, pageId, pageVersion) => {
            calls.push(["deletePage", id, version, pageId, pageVersion]);
            return Promise.resolve({ ok: true });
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
    const session = { generation: ko.observable(1), grants: ko.observable([]), hasGrant: () => true };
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
        define: (names, factory) => { languages = factory(contentLocale, languageI18n); }
    });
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
    assert.deepEqual(Array.from(view.localeOptions().slice(0, 3), option => [option.code, option.label]), [
        ["en-US", "English (International) (en-US)"],
        ["hu", "Magyar (hu)"],
        ["hu-HU", "Magyar (hu-HU)"]
    ]);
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
    assert.deepEqual(calls[1], ["deletePage", "r", 2, "p1", 1]);
    view.description("after");
    await view.saveDescription();
    assert.equal(calls[2][2].expectedVersion, 2);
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
    view.file({ name: "page.png" });
    await view.submit();
    assert.equal(view.error(), "fansub.editor.pendingPageUpload");
    view.file(null);
    view.deliveryAddress("https://example.org/file");
    await view.submit();
    assert.equal(view.error(), "fansub.delivery.pendingLink");
    view.deliveryAddress("");
    const pendingFile = { name: "subtitles.zip" }, secondFile = { name: "other.srt" };
    view.selectDeliveryFile(null, { target: { files: [pendingFile, secondFile], value: "files" } });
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
    const linked = new component.viewModel({ unitId, unitName: "Untrusted hint" });
    await settled();
    assert.equal(linked.scopedToUnit, true);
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
    assert.equal(linked.releases().page, 1);
    assert.equal(releaseCalls.filter(call => call.filters && call.filters.locale).length, 1);
    assert.equal(releaseCalls.find(call => call.filters && call.filters.locale).filters.workUnitId, unitId);
    assert.equal(releaseCalls.find(call => call.filters && call.filters.locale).filters.locale, "en-US");
    assert.equal(linked.detailsReady(), true);
    assert.equal(linked.createLocked(), false);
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
    assert.equal(searches.length, searchesBeforeResume);
    assert.equal(resumed.routeMessage(), "");
    assert.equal(resumed.teamsHref(), "#/manage/fansub/teams?fromUnit=" + unitId
        + "&fromRelease=" + createdId + "&fromLocale=en%20US%26x");
    const resumeCalls = releaseCalls.slice(resumeStart).filter(call => call.filters && call.filters.locale);
    assert.equal(resumeCalls.length, 1);
    assert.equal(resumeCalls[0].page, 1);
    assert.equal(resumeCalls[0].filters.locale, "en US&x");
    resumed.dispose();
    session.hasGrant = grant => grant !== "FanSubTeamManagement.Write";
    const withoutTeamGrant = new component.viewModel({ unitId, resumeId: createdId, resumeLocale: "en US&x" });
    await settled();
    assert.equal(withoutTeamGrant.canManageTeams(), false);
    withoutTeamGrant.dispose();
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
    uploadView.file({ name: "page.png" });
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

    let controllerPage;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/controllers/releaseeditor.js"), "utf8"), {
        define: (_, factory) => { controllerPage = factory({ subpage: page => page }); }
    });
    assert.equal(controllerPage, "releases");
    assert.match(fs.readFileSync(path.join(frontend, "modules/fansub/views/admin.html"), "utf8"),
        /params="unitId: unitId, unitName: unitName, resumeId: resumeId, resumeLocale: resumeLocale"/);
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
