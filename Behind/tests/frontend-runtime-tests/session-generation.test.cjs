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
