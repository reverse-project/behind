const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];

async function main() {
    let generation = 1;
    let token = "old";
    let renewals = 0;
    const calls = [];
    let fetchImpl = (url, options) => {
        calls.push({ url, options });
        return Promise.resolve(calls.length === 1
            ? { status: 401, ok: false, text: () => Promise.resolve("") }
            : { status: 201, ok: true, text: () => Promise.resolve('{"id":"page"}') });
    };
    const session = {
        generation: () => generation,
        isSignedIn: () => true,
        accessToken: () => token
    };
    const dependencies = {
        "models/http": { loadSession: () => {
            renewals++;
            token = "new";
            return Promise.resolve({ ok: true, data: { refreshed: true } });
        } },
        "models/session": session,
        "models/contentlocale": { current: () => "hu-HU" }
    };
    let io;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/models/editorio.js"), "utf8"), {
        define: (names, factory) => { io = factory(...names.map(name => dependencies[name])); },
        fetch: (...args) => fetchImpl(...args),
        window: { location: { origin: "https://example.test" } },
        URL, Promise, JSON, Error
    });

    const file = { type: "image/png" };
    const upload = await io.upload("/fansub/teams/t/releases/r/pages", file);
    assert.equal(upload.data.id, "page");
    assert.equal(renewals, 1);
    assert.equal(calls[0].options.headers.Authorization, "Bearer old");
    assert.equal(calls[1].options.headers.Authorization, "Bearer new");
    assert.equal(calls[1].options.headers["X-Content-Locale"], "hu-HU");
    assert.equal(calls[1].options.redirect, "error");
    assert.equal(calls[1].options.body, file);
    await assert.rejects(io.image("https://elsewhere.test/fansub/private"));

    let finish;
    fetchImpl = () => new Promise(resolve => { finish = resolve; });
    const pending = io.image("/fansub/manage/releases/r/pages/p?releaseVersion=1");
    generation++;
    finish({ status: 200, ok: true, blob: () => Promise.resolve("image") });
    assert.equal((await pending).stale, true);

    fetchImpl = () => Promise.resolve({
        status: 403, ok: false, text: () => Promise.resolve('{"reason":"forbidden"}')
    });
    const denied = await io.image("/fansub/manage/releases/r/pages/p?releaseVersion=1");
    assert.equal(denied.status, 403);
    assert.equal(denied.data.reason, "forbidden");
    fetchImpl = (url, options) => {
        assert.equal(url, "https://example.test/fansub/reader/releases/r/archive");
        assert.equal(options.headers.Authorization, "Bearer new");
        assert.equal(options.headers["X-Content-Locale"], "hu-HU");
        return Promise.resolve({ status: 200, ok: true, blob: () => Promise.resolve("zip") });
    };
    assert.equal((await io.download("/fansub/reader/releases/r/archive")).data, "zip");
    fetchImpl = (url, options) => {
        assert.equal(url, "https://example.test/fansub/pages/images/page");
        assert.equal(options.headers.Authorization, "Bearer new");
        return Promise.resolve({ status: 200, ok: true, blob: () => Promise.resolve("page-image") });
    };
    assert.equal((await io.image("/fansub/pages/images/page")).data, "page-image");
    token = "";
    session.isSignedIn = () => false;
    fetchImpl = (url, options) => {
        assert.equal(options.headers.Authorization, undefined);
        return Promise.resolve({ status: 200, ok: true, blob: () => Promise.resolve("public-page") });
    };
    assert.equal((await io.image("/fansub/pages/images/page")).data, "public-page");
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
