const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const core = path.resolve(__dirname, "../../src/Core/Behind.Core.WebApi/Frontend");
const ko = require(path.join(core, "libraries/knockout.min.js"));

test("session generation follows identity changes but not token renewal", () => {
    const storage = new Map();
    let session;
    vm.runInNewContext(fs.readFileSync(path.join(core, "models/session.js"), "utf8"), {
        define(names, factory) { session = factory({ extend: Object.assign }, ko); },
        window: {
            atob: value => Buffer.from(value, "base64").toString("binary"),
            addEventListener() {},
            localStorage: {
                getItem: key => storage.get(key) ?? null,
                setItem: (key, value) => storage.set(key, value),
                removeItem: key => storage.delete(key)
            }
        }
    });

    const token = (id, version) => "header." + Buffer.from(JSON.stringify({ session_id: id, version })).toString("base64url") + ".signature";
    const response = (id, version) => ({ accessToken: token(id, version), refreshToken: "refresh", expires: "expiry" });
    const generations = [];
    session.generation.subscribe(value => generations.push(value));

    session.start(response("first", 1));
    session.renew(response("first", 2));
    session.impersonate(response("impersonated", 1));
    session.stopImpersonating();
    session.start(response("second", 1));
    session.end();

    assert.deepEqual(generations, [1, 2, 3, 4, 5]);
});

test("stale identity responses cannot end or replace the current session", async () => {
    let generation = 1;
    let ended = 0;
    let impersonated = 0;
    const calls = [];
    for (const action of ["signOut", "signOutAll", "impersonateUser"]) {
        let complete;
        let started;
        const requestStarted = new Promise(resolve => { started = resolve; });
        const request = new Promise(resolve => { complete = resolve; });
        const http = {
            post(path) {
                calls.push(path);
                started();
                return request;
            }
        };
        const session = {
            generation: () => generation,
            prepareIdentityChange: () => Promise.resolve(),
            end() { ended++; },
            impersonate() { impersonated++; }
        };
        const dependencies = {
            "models/http": http,
            "models/session": session,
            "models/user": {},
            "models/i18n": { t: key => key },
            "models/webauthn": {}
        };
        let auth;
        vm.runInNewContext(fs.readFileSync(path.join(core, "models/auth.js"), "utf8"), {
            define(names, factory) { auth = factory(...names.map(name => dependencies[name])); },
            Promise
        });

        const operation = action === "impersonateUser" ? auth[action]("target") : auth[action]();
        await requestStarted;
        generation++;
        complete({ ok: true, data: {} });

        const result = await operation;
        assert.equal(result.ok, false);
        assert.equal(result.message, "");
        assert.equal(ended, 0);
        assert.equal(impersonated, 0);
    }

    assert.deepEqual(calls, ["/sign/out", "/sign/out/all", "/users/target/impersonate"]);
});

test("work subscription ignores stale identity responses and can be toggled", async () => {
    const pending = [];
    const requests = [];
    const session = { isSignedIn: ko.observable(true), generation: ko.observable(1) };
    const http = {
        get(url) {
            requests.push(["get", url]);
            return new Promise(resolve => pending.push(resolve));
        },
        put(url) { requests.push(["put", url]); return Promise.resolve({ ok: true }); },
        delete(url) { requests.push(["delete", url]); return Promise.resolve({ ok: true }); }
    };
    let Button;
    const file = path.resolve(__dirname, "../../src/FanSub/Behind.FanSub.WebApi/Frontend/modules/fansub/components/subscriptionbutton.js");
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define(names, factory) { Button = factory(ko, http, { t: key => key }, session, ""); },
        Promise
    });
    const button = new Button({ workId: "work-1" });
    session.generation(2);
    pending[1]({ ok: true, data: { isSubscribed: false } });
    await new Promise(resolve => setImmediate(resolve));
    pending[0]({ ok: true, data: { isSubscribed: true } });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(button.ready(), true);
    assert.equal(button.subscribed(), false);
    await button.toggle();
    assert.equal(button.subscribed(), true);
    await button.toggle();
    assert.equal(button.subscribed(), false);
    assert.deepEqual(requests.map(request => request[0]), ["get", "get", "put", "delete"]);
    session.isSignedIn(false);
    session.generation(3);
    assert.equal(button.ready(), false);
    assert.equal(button.busy(), false);
    button.dispose();
});

test("work subscription clears busy state on identity change and ignores an old mutation", async () => {
    let finishMutation;
    const reads = [];
    const session = { isSignedIn: ko.observable(true), generation: ko.observable(1) };
    const http = {
        get() { return new Promise(resolve => reads.push(resolve)); },
        put() { return new Promise(resolve => { finishMutation = resolve; }); }
    };
    let Button;
    const file = path.resolve(__dirname, "../../src/FanSub/Behind.FanSub.WebApi/Frontend/modules/fansub/components/subscriptionbutton.js");
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define(names, factory) { Button = factory(ko, http, { t: key => key }, session, ""); },
        Promise
    });
    const button = new Button({ workId: "work-1" });
    reads[0]({ ok: true, data: { isSubscribed: false } });
    await new Promise(resolve => setImmediate(resolve));
    const mutation = button.toggle();
    assert.equal(button.busy(), true);
    session.generation(2);
    assert.equal(button.busy(), false);
    reads[1]({ ok: true, data: { isSubscribed: false } });
    await new Promise(resolve => setImmediate(resolve));
    finishMutation({ ok: true });
    await mutation;
    assert.equal(button.ready(), true);
    assert.equal(button.subscribed(), false);
    assert.equal(button.error(), "");
    button.dispose();
});

test("work subscription retries a failed initial load", async () => {
    let attempts = 0;
    const session = { isSignedIn: ko.observable(true), generation: ko.observable(1) };
    const http = {
        get() {
            attempts++;
            return Promise.resolve(attempts === 1
                ? { ok: false }
                : { ok: true, data: { isSubscribed: true } });
        }
    };
    let Button;
    const file = path.resolve(__dirname, "../../src/FanSub/Behind.FanSub.WebApi/Frontend/modules/fansub/components/subscriptionbutton.js");
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define(names, factory) { Button = factory(ko, http, { t: key => key }, session, ""); },
        Promise
    });
    const button = new Button({ workId: "work-1" });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(button.ready(), false);
    assert.equal(button.error(), "fansub.subscriptions.error");
    await button.refresh();
    assert.equal(button.ready(), true);
    assert.equal(button.subscribed(), true);
    assert.equal(button.error(), "");
    button.dispose();
});

test("account-link moderation reviews observed versions and clears stale identity responses", async () => {
    const reads = [];
    const mutations = [];
    let allowed = true;
    const session = {
        generation: ko.observable(1),
        grants: ko.observableArray([]),
        hasGrant() { this.grants(); return allowed; }
    };
    const http = {
        get(url) { return new Promise(resolve => reads.push({ url, resolve })); },
        post(url, body) {
            mutations.push({ url, body });
            return Promise.resolve({ ok: true, data: {} });
        }
    };
    let component;
    const file = path.resolve(__dirname, "../../src/FanSub/Behind.FanSub.WebApi/Frontend/modules/fansub/components/accountreview.js");
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define(names, factory) {
            component = factory(ko, http, { t: key => key }, session, { current: ko.observable("") }, "");
        },
        Promise
    });
    const review = new component.viewModel();
    const item = { id: "link", version: 3, teamId: "team", memberName: "Member", accountId: "account", status: 3 };
    reads[0].resolve({ ok: true, data: { links: { items: [item], page: 1, pageCount: 1 } } });
    await new Promise(resolve => setImmediate(resolve));
    review.select(review.items().items[0]);
    review.note(" reason ");
    const request = review.review(1);
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(mutations[0].url, "/fansub/manage/team-member-account-links/link/review");
    assert.equal(JSON.stringify(mutations[0].body), JSON.stringify({ expectedVersion: 3, decision: 1, note: "reason" }));
    allowed = false;
    session.grants([]);
    session.generation(2);
    reads[1].resolve({ ok: true, data: { links: { items: [item], page: 1, pageCount: 1 } } });
    await request;
    assert.equal(review.items().items.length, 0);
    assert.equal(review.loading(), false);
    assert.equal(review.busy(), false);
    review.dispose();
});

test("account-link pagination renders only when there are multiple pages", () => {
    const file = path.resolve(__dirname, "../../src/FanSub/Behind.FanSub.WebApi/Frontend/modules/fansub/components/accountreview.html");
    const template = fs.readFileSync(file, "utf8");
    assert.match(template, /<!-- ko if: items\(\)\.pageCount > 1 -->\s*<nav\b[\s\S]*?<\/nav>\s*<!-- \/ko -->/);
});
