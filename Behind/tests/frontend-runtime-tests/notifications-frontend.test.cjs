const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");
const core = path.resolve(__dirname, "../../src/Core/Behind.Core.WebApi/Frontend");
const ko = require(path.join(core, "libraries/knockout.min.js"));
const i18n = { t: key => key, dateTime: value => value || "" };

function load(file, dependencies, globals = {}) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(core, file), "utf8"), {
        define(names, factory) {
            result = factory(...names.map(name => {
                assert.ok(name in dependencies, name);
                return dependencies[name];
            }));
        },
        Promise, URL, Uint8Array, ...globals
    }, { filename: file });
    return result;
}
function deferred() {
    let resolve;
    const promise = new Promise(done => { resolve = done; });
    return { promise, resolve };
}
async function settle() {
    await new Promise(resolve => setImmediate(resolve));
}
function sessionFixture(signedIn = true) {
    const generation = ko.observable(0);
    const signed = ko.observable(signedIn);
    return {
        generation, isSignedIn: signed,
        registerIdentityCleanup(callback) { this.prepareIdentityChange = callback; },
        switch(signedIn = true) { signed(signedIn); generation(generation() + 1); }
    };
}
function inboxFixture(http, poll = false) {
    const session = sessionFixture();
    const invalidation = load("models/invalidation.js", {});
    const pager = load("models/pager.js", { ko, "models/i18n": i18n });
    const timers = new Map();
    const window = {
        location: { origin: "https://behind.test", hash: "" },
        setTimeout(callback) { const id = timers.size + 1; timers.set(id, callback); return id; },
        clearTimeout(id) { timers.delete(id); }
    };
    const model = load("models/notifications.js", {
        ko, "models/http": http, "models/session": session, "models/i18n": i18n,
        "models/pager": pager, "models/invalidation": invalidation,
        "models/webpush": { pollIntervalSeconds: ko.observable(30) }
    }, { window });
    return { state: model.create(poll), model, session, timers, window };
}
const page = (items = [], unreadCount = 0, values = {}) => ({
    ok: true, data: { items, unreadCount, total: items.length, page: 1, pageSize: 20, pageCount: items.length ? 1 : 0, ...values }
});
const item = { id: "notification", version: 7, isRead: false, isArchived: false, link: "#/private-messages/thread", titleKey: "notifications.privateMessage" };

test("opening notifications refreshes push configuration after settings change", async () => {
    let loads = 0;
    let refreshes = 0;
    const state = {
        load: async () => { loads++; },
        push: { refresh: async () => { refreshes++; } }
    };
    const ViewModel = load("viewmodels/notifications.js", {
        ko, "models/notifications": { create: () => state }
    });
    await new ViewModel().activate();
    assert.equal(loads, 1);
    assert.equal(refreshes, 1);
});

test("newer loads win; identity change clears private items and ignores previous account results", async () => {
    const pending = [];
    const fixture = inboxFixture({ get: () => { const value = deferred(); pending.push(value); return value.promise; } });
    const old = fixture.state.load();
    const latest = fixture.state.load();
    pending[1].resolve(page([item], 1));
    await latest;
    pending[0].resolve(page([{ id: "stale" }], 9));
    await old;
    assert.equal(fixture.state.items()[0].id, item.id);
    const previousAccount = fixture.state.load();
    fixture.session.switch();
    assert.equal(fixture.state.items().length, 0);
    assert.equal(fixture.state.unreadCount(), 0);
    pending[2].resolve(page([{ id: "private-old-account" }], 15));
    await previousAccount;
    assert.equal(fixture.state.items().length, 0);
    pending[3].resolve(page([], 0));
    await settle();
    assert.equal(fixture.state.loading(), false);
    fixture.state.dispose();
});

test("archive and restore submit observed versions; page removal clamps and reloads the current folder", async () => {
    const posts = [];
    const gets = [];
    const fixture = inboxFixture({
        get: async url => {
            gets.push(url);
            return url.includes("page=2") ? page([], 0, { page: 2, pageCount: 1, total: 1 }) : page([item], 1);
        },
        post: async (url, body) => { posts.push({ url, body }); return { ok: true, status: 204 }; }
    });
    fixture.state.pager.page(2);
    await fixture.state.archive(item);
    assert.equal(posts[0].url, "/notifications/notification/archive");
    assert.equal(posts[0].body.version, 7);
    assert.equal(fixture.state.pager.page(), 1);
    await fixture.state.selectFolder("archived");
    await fixture.state.restore({ ...item, version: 8, isArchived: true });
    assert.equal(posts[1].url, "/notifications/notification/restore");
    assert.equal(posts[1].body.version, 8);
    assert.ok(gets.at(-1).includes("folder=archived"));
    assert.ok(gets.every(url => !new URL(url, "https://behind.test").searchParams.has("pageSize")));
    assert.equal(fixture.state.busy(), false);
    fixture.state.dispose();
});

test("inbox requests accept the configured backend page size without a client override", async () => {
    const urls = [];
    const fixture = inboxFixture({
        get: async url => { urls.push(url); return page([item], 1, { pageSize: 37 }); }
    });
    await fixture.state.load();
    await fixture.state.selectFolder("archived");
    for (const url of urls) {
        assert.equal(new URL(url, "https://behind.test").searchParams.has("pageSize"), false);
    }
    assert.equal(fixture.state.items()[0].id, item.id);
    fixture.state.dispose();
});

function bellFixture(http) {
    const fixture = inboxFixture(http, true);
    const calls = [];
    const button = {};
    const navigation = { classList: { contains: () => true } };
    let disposed = false;
    const dropdown = {
        hide() { calls.push("hide-preview"); },
        dispose() { calls.push("dispose-preview"); disposed = true; }
    };
    const template = fs.readFileSync(path.join(core, "components/notificationbell.html"), "utf8");
    const component = load("components/notificationbell.js", {
        "models/notifications": { create(poll) { assert.equal(poll, true); return fixture.state; } },
        "models/session": fixture.session,
        bootstrap: {
            Dropdown: { getInstance: element => element === button && !disposed ? dropdown : null },
            Collapse: { getOrCreateInstance: () => ({ hide() { calls.push("hide-navigation"); } }) }
        },
        "text!components/notificationbell.html": template
    });
    const state = component.viewModel.createViewModel({}, {
        element: { querySelector: () => button, closest: () => navigation }
    });
    return { ...fixture, state, template, calls };
}

test("bell preview renders the configured page with safe localized text, dates and accessible states", async () => {
    const items = Array.from({ length: 37 }, (_, index) => ({ ...item, id: "notification-" + index, createdAt: null }));
    const fixture = bellFixture({ get: async () => page(items, 37, { pageSize: 37 }) });
    await settle();
    assert.equal(fixture.state.items().length, 37);
    assert.match(fixture.template, /data-bs-toggle="dropdown"/);
    assert.match(fixture.template, /data-bind="foreach: items"/);
    assert.doesNotMatch(fixture.template, /slice\(|\bhtml\s*:/);
    assert.match(fixture.template, /role="alert" data-bind="visible: error, text: error"/);
    assert.match(fixture.template, /role="status" data-bind="visible: loading/);
    assert.match(fixture.template, /!loading\(\) && !error\(\) && !items\(\)\.length/);
    assert.match(fixture.template, /href="#\/notifications"[^>]*notifications\.openInbox/);
    const titleBinding = fixture.template.match(/data-bind="([^"]*text: \$parent\.t\(titleKey\)[^"]*)"/)[1];
    const hostileText = '<img src=x onerror="alert(1)">';
    const bindings = ko.bindingProvider.instance.parseBindingsString(titleBinding, {
        $data: item, $parent: { ...fixture.state, t: () => hostileText }
    }, { nodeType: 1 });
    assert.equal(bindings.text, hostileText);
    assert.equal(bindings.html, undefined);
    const dateBinding = fixture.template.match(/<time[^>]*data-bind="([^"]*)"/)[1];
    const date = ko.bindingProvider.instance.parseBindingsString(dateBinding, {
        $data: items[0], $parent: fixture.state
    }, { nodeType: 1 });
    assert.equal(date.text, "");
    assert.equal(date.attr.datetime, null);
    fixture.state.dispose();
    assert.equal(fixture.timers.size, 0);
});

test("bell read and archive actions keep the preview open, while successful opens close the preview and mobile navbar", async () => {
    const posts = [];
    const fixture = bellFixture({
        get: async () => page([item], 1),
        post: async (url, body) => { posts.push({ url, body }); return { ok: true, status: 204 }; }
    });
    await settle();
    await fixture.state.read(item);
    await fixture.state.archive(item);
    assert.equal(fixture.calls.length, 0);
    assert.equal(posts[0].url, "/notifications/notification/read");
    assert.equal(posts[1].url, "/notifications/notification/archive");
    assert.ok(posts.every(post => post.body.version === 7));
    await fixture.state.openPreview(item);
    assert.equal(fixture.window.location.hash, "#/private-messages/thread");
    assert.deepEqual(fixture.calls, ["hide-preview", "hide-navigation"]);
    assert.equal(fixture.state.closePreview(), true);
    fixture.state.dispose();
    assert.ok(fixture.calls.includes("dispose-preview"));
});

test("bell errors remain visible in the preview and stale account opens never close a replacement account's menu", async () => {
    const pending = deferred();
    let conflict = true;
    const fixture = bellFixture({
        get: async () => page([item], 1),
        post: () => conflict ? Promise.resolve({ ok: false, status: 409 }) : pending.promise
    });
    await settle();
    await fixture.state.openPreview(item);
    assert.equal(fixture.state.error(), "notifications.conflict");
    assert.equal(fixture.calls.length, 0);
    conflict = false;
    const opening = fixture.state.openPreview(item);
    fixture.session.switch();
    pending.resolve({ ok: true, status: 204 });
    await opening;
    assert.equal(fixture.calls.length, 0);
    fixture.state.dispose();
});

test("conflicts reload without applying stale mutations or navigating; sign out settles busy and polling", async () => {
    const pending = deferred();
    let conflict = true;
    const fixture = inboxFixture({
        get: async () => page([item], 1),
        post: () => conflict ? Promise.resolve({ ok: false, status: 409 }) : pending.promise
    }, true);
    await fixture.state.open(item);
    assert.equal(fixture.window.location.hash, "");
    assert.equal(fixture.state.error(), "notifications.conflict");
    assert.equal(fixture.timers.size, 1);
    conflict = false;
    const action = fixture.state.archive(item);
    fixture.session.switch(false);
    assert.equal(fixture.state.busy(), false);
    assert.equal(fixture.state.loading(), false);
    assert.equal(fixture.timers.size, 0);
    pending.resolve({ ok: true, status: 204 });
    await action;
    assert.equal(fixture.state.items().length, 0);
    fixture.state.dispose();
});

test("disposal cancels polling and drops delayed loads; links cannot leave this application", async () => {
    const pending = deferred();
    const fixture = inboxFixture({ get: () => pending.promise }, true);
    const loading = fixture.state.load();
    fixture.state.dispose();
    pending.resolve(page([item], 1));
    await loading;
    assert.equal(fixture.state.items().length, 0);
    assert.equal(fixture.timers.size, 0);
    for (const link of ["https://evil.test/#/notifications", "javascript:alert(1)", "//evil.test/#/inbox", "/sign/out", "/other#/notifications"]) {
        assert.equal(fixture.model.safeLink(link), "#/notifications");
    }
    assert.equal(fixture.model.safeLink("#/private-messages/thread"), "#/private-messages/thread");
});

function pushFixture(options = {}) {
    const calls = [];
    const session = options.session || sessionFixture(options.signedIn !== false);
    let subscription = options.existing ? makeSubscription("old-endpoint") : null;
    function makeSubscription(endpoint) {
        return {
            endpoint,
            toJSON() { return { endpoint, keys: { p256dh: "key", auth: "auth" } }; },
            async unsubscribe() { calls.push("unsubscribe:" + endpoint); if (subscription === this) { subscription = null; } return true; }
        };
    }
    const worker = {
        active: { postMessage(value) { calls.push(value.type); } },
        pushManager: {
            async getSubscription() { return subscription; },
            async subscribe() { calls.push("subscribe"); subscription = makeSubscription(options.endpoint || "new-endpoint"); return subscription; }
        }
    };
    const navigator = {
        userAgent: options.ios ? "iPhone" : "Firefox",
        standalone: options.standalone === true,
        serviceWorker: {
            async getRegistration() { return worker; },
            async register(url, values) { calls.push({ register: url, scope: values.scope }); return worker; },
            ready: Promise.resolve(worker)
        }
    };
    const http = {
        async get(url) {
            calls.push(url);
            if (url.endsWith("/config")) {
                return options.config ? options.config() : { ok: true, data: { enabled: true, publicKey: "AQID", pollIntervalSeconds: 30 } };
            }
            return { ok: true, data: options.own || [] };
        },
        async post(url, body) { calls.push({ post: url, body }); return options.post ? options.post() : { ok: true, data: { id: "new", version: 1 } }; },
        async delete(url) { calls.push("delete:" + url); return { ok: true, status: 204 }; }
    };
    const window = {
        isSecureContext: options.secure !== false, PushManager: function () {},
        Notification: {
            requestPermission() { calls.push("consent"); return options.permission ? options.permission() : Promise.resolve("granted"); }
        },
        atob: value => Buffer.from(value, "base64").toString("binary"),
        matchMedia: () => ({ matches: options.displayStandalone === true })
    };
    const state = load("models/webpush.js", { ko, "models/http": http, "models/session": session, "models/i18n": i18n }, { window, navigator });
    return { state, session, calls, worker, http, subscription: () => subscription };
}

test("the actual session AMD export owns cleanup hooks, integrates with Web Push, and keeps hooks out of token persistence", async () => {
    const storage = new Map();
    const serialized = [];
    const session = load("models/session.js", { jquery: { extend: Object.assign }, ko }, {
        JSON: {
            parse: JSON.parse,
            stringify(value) {
                if (value && value.accessToken) {
                    serialized.push(Object.keys(value));
                }
                return JSON.stringify(value);
            }
        },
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
    assert.equal(typeof session.registerIdentityCleanup, "function");
    assert.equal(typeof session.prepareIdentityChange, "function");
    await session.prepareIdentityChange();
    session.start({ accessToken: "owner", refreshToken: "refresh", expires: "expiry" });
    const fixture = pushFixture({
        session, existing: true,
        own: [{ id: "ours", endpoint: "old-endpoint", version: 1 }]
    });
    await settle();
    assert.equal(fixture.state.active(), true);
    await session.prepareIdentityChange();
    assert.equal(fixture.subscription(), null);
    assert.equal(fixture.state.active(), false);
    assert.ok(fixture.calls.includes("delete:/notifications/push/subscriptions/ours?version=1"));
    assert.equal(session.accessToken(), "owner");
    session.impersonate({ accessToken: "impersonated", refreshToken: "other-refresh", expires: "other-expiry" });
    session.stopImpersonating();
    session.renew({ accessToken: "renewed", refreshToken: "renewed-refresh", expires: "renewed-expiry" });
    for (const keys of serialized) {
        assert.deepEqual(keys.sort(), ["accessToken", "expires", "refreshToken"]);
    }
    const persisted = JSON.parse(storage.get("behind.session"));
    assert.equal(persisted.accessToken, "renewed");
    assert.equal("registerIdentityCleanup" in persisted, false);
    assert.equal("prepareIdentityChange" in persisted, false);
    session.end();
    await settle();
});

test("startup checks do not request permission or register; consent runs synchronously on explicit enable", async () => {
    const fixture = pushFixture();
    await settle();
    assert.equal(fixture.calls.includes("consent"), false);
    assert.equal(fixture.calls.some(value => value.register), false);
    const enabling = fixture.state.enable();
    assert.equal(fixture.calls.at(-1), "consent");
    await enabling;
    assert.equal(fixture.state.active(), true);
    const registration = fixture.calls.find(value => value.register);
    assert.equal(registration.register, "/notification-worker.js");
    assert.equal(registration.scope, "/");
    const request = fixture.calls.find(value => value.post);
    assert.equal(request.body.endpoint, "new-endpoint");
    assert.equal(request.body.keys.auth, "auth");
});

test("denied or rejected consent, insecure contexts and non-installed iOS never subscribe", async () => {
    for (const options of [{ permission: () => Promise.resolve("denied") }, { permission: () => Promise.reject(Error("blocked")) }, { secure: false }, { ios: true }]) {
        const fixture = pushFixture(options);
        await settle();
        await fixture.state.enable();
        assert.equal(fixture.calls.includes("subscribe"), false);
        assert.equal(fixture.calls.some(value => value.register), false);
        assert.equal(fixture.state.busy(), false);
    }
});

test("API registration conflicts unsubscribe the browser device and surface an error", async () => {
    const fixture = pushFixture({ post: () => ({ ok: false, status: 409 }) });
    await settle();
    await fixture.state.enable();
    assert.equal(fixture.subscription(), null);
    assert.ok(fixture.calls.includes("unsubscribe:new-endpoint"));
    assert.equal(fixture.state.active(), false);
    assert.equal(fixture.state.error(), "notifications.pushFailed");
    assert.equal(fixture.state.busy(), false);
});

test("iOS push support requires installation and remains subject to secure browser API support", async () => {
    for (const options of [
        { ios: true, supported: false },
        { ios: true, standalone: true, supported: true },
        { ios: true, displayStandalone: true, supported: true },
        { ios: true, standalone: true, secure: false, supported: false }
    ]) {
        const fixture = pushFixture(options);
        await settle();
        assert.equal(fixture.state.supported, options.supported);
        await fixture.state.enable();
        assert.equal(fixture.state.active(), options.supported);
    }
});

test("a failed config refresh clears previously enabled device status and delivery", async () => {
    for (const failed of [() => ({ ok: false, status: 503 }), () => { throw Error("offline"); }]) {
        let failure = false;
        const fixture = pushFixture({
            existing: true,
            own: [{ id: "ours", endpoint: "old-endpoint", version: 1 }],
            config: () => failure ? failed() : { ok: true, data: { enabled: true, publicKey: "AQID", pollIntervalSeconds: 30 } }
        });
        await settle();
        assert.equal(fixture.state.active(), true);
        failure = true;
        await fixture.state.refresh();
        assert.equal(fixture.state.active(), false);
        assert.equal(fixture.state.enabled(), false);
        assert.equal(fixture.subscription(), null);
        assert.equal(fixture.state.error(), "notifications.pushFailed");
    }
});

test("reusing the same endpoint after account switching cannot appear enabled when the backend rejects ownership", async () => {
    const fixture = pushFixture({
        existing: true, endpoint: "old-endpoint",
        own: [{ id: "ours", endpoint: "old-endpoint", version: 1 }],
        post: () => ({ ok: false, status: 409 })
    });
    await settle();
    assert.equal(fixture.state.active(), true);
    await fixture.session.prepareIdentityChange();
    fixture.session.switch();
    await settle();
    assert.equal(fixture.state.active(), false);
    await fixture.state.enable();
    assert.equal(fixture.state.active(), false);
    assert.equal(fixture.subscription(), null);
    assert.equal(fixture.state.error(), "notifications.pushFailed");
});

test("failed registration cleans up any server row for this endpoint and API exceptions cannot keep device delivery enabled", async () => {
    const rejected = pushFixture({
        post: () => ({ ok: false, status: 500 }),
        own: [{ id: "partially-saved", endpoint: "new-endpoint", version: 1 }]
    });
    await settle();
    await rejected.state.enable();
    assert.equal(rejected.subscription(), null);
    assert.ok(rejected.calls.includes("delete:/notifications/push/subscriptions/partially-saved?version=1"));

    const disabling = pushFixture({ existing: true, own: [{ id: "ours", endpoint: "old-endpoint", version: 1 }] });
    await settle();
    disabling.http.get = async () => { throw Error("offline"); };
    await disabling.state.disable();
    assert.equal(disabling.subscription(), null);
    assert.equal(disabling.state.active(), false);
    assert.equal(disabling.state.error(), "notifications.pushDisableFailed");
    assert.equal(disabling.state.busy(), false);
});

test("account changes during permission and subscription requests do not activate a stale account", async () => {
    const permission = deferred();
    const fixture = pushFixture({ permission: () => permission.promise });
    await settle();
    const enabling = fixture.state.enable();
    fixture.session.switch();
    permission.resolve("granted");
    await enabling;
    await settle();
    assert.equal(fixture.calls.some(value => value.post), false);
    assert.equal(fixture.state.active(), false);
    assert.equal(fixture.state.busy(), false);

    const post = deferred();
    const second = pushFixture({ post: () => post.promise });
    await settle();
    const request = second.state.enable();
    await settle();
    second.session.switch();
    await settle();
    assert.equal(second.subscription(), null);
    post.resolve({ ok: true, data: { id: "old-user" } });
    await request;
    await settle();
    assert.equal(second.subscription(), null);
    assert.equal(second.state.active(), false);
    assert.equal(second.state.busy(), false);
});

test("pre-switch cleanup removes only this device using the old identity; unknown owner is unsubscribed", async () => {
    const fixture = pushFixture({
        existing: true,
        own: [{ id: "ours", endpoint: "old-endpoint", version: 1 }, { id: "other-device", endpoint: "different", version: 2 }]
    });
    await settle();
    assert.equal(fixture.state.active(), true);
    await fixture.session.prepareIdentityChange();
    assert.ok(fixture.calls.includes("delete:/notifications/push/subscriptions/ours?version=1"));
    assert.ok(!fixture.calls.includes("delete:/notifications/push/subscriptions/other-device?version=2"));
    assert.equal(fixture.subscription(), null);
    const foreign = pushFixture({ existing: true });
    await settle();
    assert.ok(foreign.calls.includes("unsubscribe:old-endpoint"));
    assert.equal(foreign.state.active(), false);
});

test("signed-out startup removes persisted device delivery without requesting consent", async () => {
    const fixture = pushFixture({ existing: true, signedIn: false });
    await settle();
    assert.equal(fixture.subscription(), null);
    assert.equal(fixture.calls.includes("consent"), false);
});

test("stale push config cannot enable a replacement account or its polling", async () => {
    const pending = deferred();
    let first = true;
    const fixture = pushFixture({
        config: () => {
            if (first) {
                first = false;
                return pending.promise;
            }
            return { ok: true, data: { enabled: false, publicKey: "", pollIntervalSeconds: 60 } };
        }
    });
    await settle();
    fixture.session.switch();
    pending.resolve({ ok: true, data: { enabled: true, publicKey: "AQID", pollIntervalSeconds: 1 } });
    await settle();
    assert.equal(fixture.state.enabled(), false);
    assert.equal(fixture.state.pollIntervalSeconds(), 60);
    assert.equal(fixture.calls.includes("consent"), false);
});

test("PM and report successful actions invalidate notifications but failed mutations do not", async () => {
    const invalidation = load("models/invalidation.js", {});
    let count = 0;
    const subscription = invalidation.subscribe("notifications", () => { count++; });
    const api = load("models/privateapi.js", {
        "models/http": { post: async url => ({ ok: url !== "/failure" }) },
        "models/i18n": i18n, "models/invalidation": invalidation
    });
    await api.post("/private-messages/thread/read");
    await api.post("/reports/report/resolve");
    await api.post("/failure");
    assert.equal(count, 2);
    subscription.dispose();
});

test("auth changes wait for device cleanup and never sign out a replacement identity", async () => {
    const cleanup = deferred();
    const session = sessionFixture();
    session.prepareIdentityChange = () => cleanup.promise;
    let signedOut = false;
    session.end = () => { signedOut = true; };
    const calls = [];
    const auth = load("models/auth.js", {
        "models/http": { post: async url => { calls.push(url); return { ok: true }; } },
        "models/session": session, "models/user": {}, "models/i18n": i18n, "models/webauthn": {}
    });
    const pending = auth.signOut();
    assert.equal(calls.length, 0);
    session.switch();
    cleanup.resolve();
    const result = await pending;
    assert.equal(result.ok, false);
    assert.equal(calls.length, 0);
    assert.equal(signedOut, false);
});

test("Core and every site expose localized notification navigation and root PWA scope", () => {
    const english = JSON.parse(fs.readFileSync(path.join(core, "locales/en-US.json"), "utf8")).messages;
    const keys = Object.keys(english).filter(key => key.startsWith("notifications."));
    for (const locale of fs.readdirSync(path.join(core, "locales"))) {
        const messages = JSON.parse(fs.readFileSync(path.join(core, "locales", locale), "utf8")).messages;
        for (const key of keys) {
            assert.ok(messages[key], `${locale}: ${key}`);
        }
    }
    const sites = path.resolve(core, "../../../Sites");
    const shells = [core, ...fs.readdirSync(sites).map(site => path.join(sites, site, "wwwroot")).filter(site => fs.existsSync(site))];
    for (const shell of shells) {
        const manifest = JSON.parse(fs.readFileSync(path.join(shell, "site.webmanifest"), "utf8"));
        assert.equal(manifest.id, "/");
        assert.equal(manifest.scope, "/");
        assert.equal(manifest.start_url, "/");
        const header = fs.readFileSync(path.join(shell, shell === core ? "components/siteheader.html" : "index.html"), "utf8");
        assert.match(header, /data-bind="if: isSignedIn"><notification-bell>/);
    }
});

function workerFixture(windows = []) {
    const handlers = {};
    const navigated = [];
    const shown = [];
    const self = {
        location: { origin: "https://behind.test" },
        addEventListener(name, handler) { handlers[name] = handler; },
        registration: {
            async showNotification(title, options) { shown.push({ title, options }); },
            async getNotifications() { return [{ close() { navigated.push("close-visible"); } }]; }
        },
        clients: {
            async matchAll() { return windows; },
            async openWindow(url) { navigated.push(url); }
        }
    };
    vm.runInNewContext(fs.readFileSync(path.join(core, "notification-worker.js"), "utf8"), { self, URL, Promise });
    async function click(link) {
        let pending;
        handlers.notificationclick({
            notification: { data: { link }, close() { navigated.push("close"); } },
            waitUntil(value) { pending = value; }
        });
        await pending;
    }
    return { handlers, navigated, shown, click };
}

test("worker clicks reject cross-origin, credentials, script and non-app URLs", async () => {
    for (const link of ["https://evil.test/#/notifications", "//evil.test/#/notifications", "javascript:alert(1)", "/sign/out", "https://user:password@behind.test/#/notifications", "/%23/notifications"]) {
        const fixture = workerFixture();
        await fixture.click(link);
        assert.equal(fixture.navigated.at(-1), "https://behind.test/#/notifications");
    }
});

test("worker focuses and safely navigates an existing same-origin window; clear closes visible alerts", async () => {
    const calls = [];
    const fixture = workerFixture([
        { url: "https://evil.test/", navigate() { throw Error("must not navigate"); } },
        { url: "https://behind.test/#/", async navigate(url) { calls.push(url); }, async focus() { calls.push("focus"); } }
    ]);
    await fixture.click("#/notifications");
    assert.deepEqual(calls, ["https://behind.test/#/notifications", "focus"]);
    let pending;
    fixture.handlers.message({ data: { type: "notifications-clear" }, waitUntil(value) { pending = value; } });
    await pending;
    assert.ok(fixture.navigated.includes("close-visible"));
});

test("worker has no API fetch/cache handler and safely handles malformed push payloads", async () => {
    const fixture = workerFixture();
    assert.equal(fixture.handlers.fetch, undefined);
    let pending;
    fixture.handlers.push({ data: { json() { throw Error("bad JSON"); } }, waitUntil(value) { pending = value; } });
    await pending;
    assert.equal(fixture.shown[0].title, "Behind");
    assert.equal(fixture.shown[0].options.data.link, "https://behind.test/#/notifications");
    fixture.handlers.push({ data: { json() { return null; } }, waitUntil(value) { pending = value; } });
    await pending;
    assert.equal(fixture.shown[1].title, "Behind");
});
