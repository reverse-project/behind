const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const skin = fs.readFileSync(
    path.join(__dirname, "../../src/Sites/Behind.Sites.BehindDotHu/wwwroot/js/skin.js"),
    "utf8"
);

function activateSkipLink(main) {
    let click;
    const document = {
        querySelector(selector) {
            assert.equal(selector, ".bh-skip-link");
            return {
                addEventListener(event, handler) {
                    assert.equal(event, "click");
                    click = handler;
                }
            };
        },
        getElementById(id) {
            assert.equal(id, "main-container");
            return main;
        }
    };
    vm.runInNewContext(skin, { document });
    click();
}

test("skip link focuses and scrolls the current content container", () => {
    const calls = [];
    activateSkipLink({
        focus() { calls.push("focus"); },
        scrollIntoView() { calls.push("scroll"); }
    });
    assert.deepEqual(calls, ["focus", "scroll"]);
});

test("skip link tolerates an unavailable content container", () => {
    assert.doesNotThrow(() => activateSkipLink(null));
});
