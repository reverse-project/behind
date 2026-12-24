const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const source = fs.readFileSync(
    path.join(__dirname, "../../src/Core/Behind.Core.WebApi/Frontend/controllers/home.js"),
    "utf8"
);

function controller(routeResult, siteResult, follow) {
    const calls = [];
    const sites = {
        loadIndexRoute: () => Promise.resolve(routeResult),
        loadIndex: () => {
            calls.push("loadIndex");
            return Promise.resolve(siteResult);
        }
    };
    const makeController = name => function (context) {
        this.exec = () => calls.push({ name, context });
    };
    let HomeController;
    vm.runInNewContext(source, {
        console: { error: (...args) => calls.push(args) },
        define: (_, factory) => {
            HomeController = factory(
                { extend: Object.assign },
                makeController("welcome"),
                makeController("site"),
                sites
            );
        }
    });
    const context = {
        follow: route => {
            calls.push(route);
            return follow;
        }
    };
    return { calls, context, run: () => new HomeController(context).exec() };
}

test("configured route is followed without loading a site", async () => {
    const subject = controller({ ok: true, data: "#/news" }, null, true);
    await subject.run();
    assert.deepEqual(subject.calls, ["#/news"]);
});

test("an absent or unavailable route preserves the published site and welcome fallbacks", async () => {
    for (const route of [{ ok: true, data: "" }, { ok: true, data: "#/missing" }]) {
        const subject = controller(route, { ok: true, data: { title: "Home" } }, false);
        await subject.run();
        assert.equal(subject.calls.at(-1).name, "site");
        assert.equal(subject.calls.at(-1).context.loaded.data.title, "Home");
    }
    const subject = controller({ ok: true, data: "" }, { ok: false }, false);
    await subject.run();
    assert.equal(subject.calls.at(-1).name, "welcome");
});

test("route endpoint failures are logged and retain the existing fallback", async () => {
    const subject = controller({ ok: false, status: 500 }, { ok: false }, false);
    await subject.run();
    assert.equal(subject.calls[0][1], 500);
    assert.equal(subject.calls.at(-1).name, "welcome");
});
