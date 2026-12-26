const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

test("site shell links to its root-scoped manifest and available shared icons", () => {
    const root = path.join(__dirname, "../../src/Sites/Behind.Sites.BehindDotHu/wwwroot");
    const core = path.join(__dirname, "../../src/Core/Behind.Core.WebApi/Frontend");
    const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
    const manifest = JSON.parse(fs.readFileSync(path.join(root, "site.webmanifest"), "utf8"));
    assert.match(html, /<link rel="manifest" href="\/site\.webmanifest">/);
    assert.equal(manifest.id, "/");
    assert.equal(manifest.start_url, "/");
    assert.equal(manifest.scope, "/");
    for (const icon of manifest.icons) {
        assert.ok(fs.existsSync(path.join(core, icon.src.slice(1))));
    }
});

const skin = fs.readFileSync(
    path.join(__dirname, "../../src/Sites/Behind.Sites.BehindDotHu/wwwroot/js/skin.js"),
    "utf8"
);

function activateSkipLink(main, window) {
    let click;
    const link = {
        addEventListener(event, handler) {
            assert.equal(event, "click");
            click = handler;
        }
    };
    const document = {
        querySelector(selector) {
            assert.equal(selector, ".bh-skip-link");
            return link;
        },
        getElementById(id) {
            assert.equal(id, "main-container");
            return main;
        }
    };
    vm.runInNewContext(skin, window ? { document, window } : { document });
    if (click) {
        click();
    }
    return link;
}

test("skip link focuses and scrolls the current content container", () => {
    const calls = [];
    const i18n = {};
    let bindingTarget;
    const link = activateSkipLink({
        focus() { calls.push("focus"); },
        scrollIntoView() { calls.push("scroll"); }
    }, {
        require(dependencies, callback) {
            if (dependencies[0] === "config") {
                callback();
            } else {
                callback({
                    applyBindings(model, target) {
                        assert.equal(model, i18n);
                        bindingTarget = target;
                    }
                }, i18n);
            }
        }
    });
    assert.deepEqual(calls, ["focus", "scroll"]);
    assert.equal(bindingTarget, link);
});

test("skip link tolerates an unavailable content container", () => {
    assert.doesNotThrow(() => activateSkipLink(null));
});
