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
    const listCalls = [];
    let deferred;
    let pageCount = 3;
    const submission = {
        id: "s", version: 4, releaseId: "r", releaseVersion: 8,
        isCurrentDraft: true, status: 0
    };
    const editor = {
        submissions: (page, filters) => {
            listCalls.push([page, JSON.parse(JSON.stringify(filters))]);
            if (filters.search === "old") {
                return new Promise(resolve => { deferred = resolve; });
            }
            return Promise.resolve({ ok: true, data: {
                submissions: { items: [submission], page, pageCount }
            } });
        },
        reviewCredits: (id, version, page) => {
            calls.push(["credits", id, version, page]);
            return Promise.resolve({ ok: true, data: {
                credits: { items: [{ personName: "Person", accountId: "account" }], page, pageCount: 1 }
            } });
        },
        reviewDeliveries: id => Promise.resolve({ ok: true, data: { items: [{ id, name: "subtitle.srt" }] } }),
        review: (id, version, decision, note) => {
            calls.push(["review", id, version, decision, note]);
            return Promise.resolve({ ok: true });
        }
    };
    const session = { generation: ko.observable(1), grants: ko.observable([]) };
    const deps = {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": { current: ko.observable(null) },
        "modules/fansub/models/editor": editor,
        "text!modules/fansub/components/releasereview.html": ""
    };
    let component;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/components/releasereview.js"), "utf8"), {
        define: (names, factory) => { component = factory(...names.map(name => deps[name])); },
        Promise, Error
    });
    const view = new component.viewModel();
    await settled();
    view.search(" team & one ");
    view.status("Pending");
    view.locale(" en-US ");
    await view.find();
    await view.load(2);
    assert.deepEqual(listCalls.slice(-2), [
        [1, { search: "team & one", status: "Pending", locale: "en-US" }],
        [2, { search: "team & one", status: "Pending", locale: "en-US" }]
    ]);
    await view.select(submission);
    assert.equal(view.credits().items[0].accountId, "account");
    assert.equal(view.deliveries()[0].name, "subtitle.srt");
    view.note("  Looks good  ");
    await view.review(2);
    assert.deepEqual(calls, [["credits", "r", 8, 1], ["review", "s", 4, 2, "Looks good"]]);
    assert.deepEqual(listCalls.at(-1), [2, { search: "team & one", status: "Pending", locale: "en-US" }]);
    await view.select(Object.assign({}, submission, { isCurrentDraft: false }));
    await view.review(2);
    assert.equal(calls.length, 2);
    view.search("old");
    const old = view.find();
    view.search("new");
    await view.find();
    deferred({ ok: true, data: { submissions: { items: [{ id: "obsolete" }], page: 1, pageCount: 1 } } });
    await old;
    assert.equal(view.submissions().items[0].id, "s");
    pageCount = 1;
    await view.load(3, true);
    assert.deepEqual(listCalls.slice(-2).map(call => call[0]), [3, 1]);
    assert.equal(view.submissions().page, 1);
    await view.clear();
    assert.deepEqual(listCalls.at(-1), [1, { search: "", status: "", locale: "" }]);
    view.dispose();

    let requested;
    let model;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/models/editor.js"), "utf8"), {
        define: (names, factory) => { model = factory({ get: url => { requested = url; } }, {}); },
        encodeURIComponent
    });
    model.submissions(2, { search: "a & b", status: "ChangesRequested", locale: "en-US" });
    assert.equal(requested, "/fansub/manage/release-submissions?page=2&pageSize=20&status=ChangesRequested&search=a%20%26%20b&locale=en-US");
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
