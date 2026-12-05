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
