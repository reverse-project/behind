const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = path.resolve(process.argv[2]);
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

function moduleOf(file, deps) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => deps[name])); },
        Promise, URL
    });
    return result;
}

function deferred() {
    let resolve;
    const promise = new Promise(done => { resolve = done; });
    return { promise, resolve };
}

async function settled() {
    await new Promise(resolve => setImmediate(resolve));
}

async function main() {
    const calls = [];
    const item = {
        id: "request", version: 3, teamId: "team", teamVersion: 2, teamFullName: "Team",
        teamShortCode: "T", teamMembers: ["Alice"], teamWebsiteUrl: "https://example.org",
        teamDescription: "About", submittedBy: "user", status: 0,
        reviewedBy: null, reviewedAt: null, decisionNote: null
    };
    let response = { ok: true, data: { requests: { items: [item], page: 1, pageCount: 2 } } };
    const http = {
        get: url => { calls.push(["get", url]); return Promise.resolve(response); },
        post: (url, body) => { calls.push(["post", url, body]); return Promise.resolve(response); }
    };
    const api = moduleOf("models/registrationreview.js", { "models/http": http });
    let result = await api.list(2, "Pending", "Team & Co");
    assert.equal(calls[0][1], "/fansub/manage/team-registration-requests?page=2&search=Team%20%26%20Co&status=Pending");
    assert.equal(result.data.requests.items[0].status, "Pending");
    response = { ok: true, data: Object.assign({}, item, { status: 1 }) };
    assert.equal((await api.find("request")).data.status, "Approved");
    await api.review("request", 3, 2, "");
    assert.deepEqual(JSON.parse(JSON.stringify(calls.at(-1))), ["post",
        "/fansub/manage/team-registration-requests/request/review",
        { expectedVersion: 3, decision: 2, note: null }]);
    await api.requestCurrentProfileReview("request", 3);
    assert.deepEqual(JSON.parse(JSON.stringify(calls.at(-1))), ["post",
        "/fansub/manage/team-registration-requests/request/current-profile-review", { expectedVersion: 3 }]);
    response = { ok: true, data: { requests: { items: [Object.assign({}, item, { status: 7 })], page: 1, pageCount: 1 } } };
    await assert.rejects(api.list(1, ""), /Invalid team registration/);

    const generation = ko.observable(1);
    const grants = ko.observable([]);
    const locale = ko.observable(null);
    let allowed = false;
    const session = { generation, grants, hasGrant: grant => !!grants() && allowed && grant === "FanSubTeamRegistrationModeration.Manage" };
    let listCalls = [];
    let detailCalls = [];
    let reviewCalls = [];
    let currentReviewCalls = [];
    let currentReviewResult = { ok: true, data: { id: "new-request", version: 1 } };
    let reviewResult = { ok: true, data: {} };
    const service = {
        list: (page, status, search) => {
            listCalls.push([page, status, search]);
            return Promise.resolve({ ok: true, data: { requests: { items: [Object.assign({}, item, { status: "Pending" })], page, pageCount: 2 } } });
        },
        find: id => {
            detailCalls.push(id);
            return Promise.resolve({ ok: true, data: Object.assign({}, item, { status: "Pending" }) });
        },
        review: (id, version, decision, note) => {
            reviewCalls.push([id, version, decision, note]);
            return Promise.resolve(reviewResult);
        },
        requestCurrentProfileReview: (id, version) => {
            currentReviewCalls.push([id, version]);
            return Promise.resolve(currentReviewResult);
        }
    };
    const Component = moduleOf("components/registrationreview.js", {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": { current: locale }, "modules/fansub/models/registrationreview": service,
        "text!modules/fansub/components/registrationreview.html": ""
    }).viewModel;
    const view = new Component();
    const memberMarkup = fs.readFileSync(path.join(root, "components/registrationreview.html"), "utf8");
    const statusBinding = memberMarkup.match(/data-bind="([^"]*memberStatusAt[^"]*)"/)[1];
    const evaluateBinding = new Function("$context", "$data",
        "with($context){with($data || {}){return ({" + statusBinding + "});}}");
    const selected = { teamMemberStatuses: [1] };
    const parent = { selected: () => selected, memberStatusAt: view.memberStatusAt,
        memberStatusText: value => value };
    assert.equal(evaluateBinding({ $root: {}, $parent: parent, $index: () => 0 }, "Alice").text, "Inactive");
    assert.equal(listCalls.length, 0);
    assert.equal(view.loading(), false);
    allowed = true;
    grants(["moderate"]);
    await settled();
    assert.deepEqual(listCalls[0], [1, "Pending", ""]);
    view.search(" TEAM ");
    await view.find();
    assert.deepEqual(listCalls.at(-1), [1, "Pending", "TEAM"]);
    await view.load(2);
    assert.deepEqual(listCalls.at(-1), [2, "Pending", "TEAM"]);
    view.status("Approved");
    await settled();
    assert.deepEqual(listCalls.at(-1), [1, "Approved", "TEAM"]);
    await view.select(item);
    assert.deepEqual(detailCalls, ["request"]);
    assert.equal(view.website("javascript:alert(1)"), "");
    view.note("  reviewed  ");
    await view.review(1);
    assert.deepEqual(reviewCalls[0], ["request", 3, 1, "reviewed"]);
    assert.equal(view.notice(), "fansub.registrationReview.saved");
    view.selected(Object.assign({}, item, { status: "Approved" }));
    await view.review(2);
    assert.equal(reviewCalls.length, 1);
    view.status("Approved");
    await settled();
    view.selected(Object.assign({}, item, { status: "Approved" }));
    await view.requestCurrentProfileReview();
    assert.deepEqual(currentReviewCalls, [["request", 3]]);
    assert.equal(view.status(), "Pending");
    assert.equal(view.notice(), "fansub.registrationReview.currentQueued");
    assert.deepEqual(listCalls.at(-1), [1, "Pending", ""]);
    view.selected(Object.assign({}, item, { status: "Approved" }));
    currentReviewResult = { ok: false, status: 409 };
    await view.requestCurrentProfileReview();
    assert.equal(view.error(), "fansub.registrationReview.currentConflict");
    await view.select(item);
    reviewResult = { ok: false, status: 409 };
    await view.review(2);
    assert.equal(view.error(), "fansub.registrationReview.conflict");
    await view.review(2);
    assert.equal(reviewCalls.length, 2);
    await view.select(item);
    reviewResult = { ok: false, status: 0 };
    await view.review(2);
    assert.equal(view.error(), "fansub.registrationReview.uncertain");
    await view.select(item);
    reviewResult = { ok: false, status: 403 };
    await view.review(2);
    assert.equal(view.error(), "fansub.registrationReview.denied");
    assert.equal(view.selected(), null);
    assert.equal(view.requests().items.length, 0);
    const pending = deferred();
    service.find = () => pending.promise;
    await view.load(2);
    const selecting = view.select(item);
    allowed = false;
    grants([]);
    pending.resolve({ ok: true, data: Object.assign({}, item, { status: "Pending" }) });
    await selecting;
    assert.equal(view.selected(), null);
    assert.equal(view.requests().items.length, 0);
    assert.equal(view.loading(), false);
    assert.equal(view.busy(), false);
    await view.review(1);
    assert.equal(reviewCalls.length, 4);
    view.dispose();

    const markup = fs.readFileSync(path.join(root, "components/registrationreview.html"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    assert.match(markup, /status === 'Pending'/);
    assert.match(markup, /text: selected\(\)\.teamDescription/);
    assert.equal(moduleOf("controllers/registrationreview.js", {
        ko: { components: { isRegistered: () => false, register: () => {} } },
        "controllers/controller": (template, init) => ({ template, init }),
        "text!modules/fansub/views/registrationreview.html": "view",
        "modules/fansub/components/registrationreview": {}
    }).template, "view");
}

main().catch(error => { console.error(error); process.exitCode = 1; });
