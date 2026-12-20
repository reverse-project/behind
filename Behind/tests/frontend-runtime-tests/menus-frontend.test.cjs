const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const core = path.resolve(__dirname, "../../src/Core/Behind.Core.WebApi/Frontend");
const ko = require(path.join(core, "libraries/knockout.min.js"));

test("menu names are limited to the server limit before saving", async () => {
    let ViewModel;
    const saved = [];
    const list = { busy: ko.observable(false), perform: action => action(), activate: () => {} };
    const dependencies = {
        ko,
        "models/session": {
            isSignedIn: ko.observable(true),
            grants: ko.observable([]),
            hasGrant: () => true
        },
        "models/menus": {
            create: async fields => { saved.push(fields); return { ok: true }; }
        },
        "models/managedlist": () => list,
        "models/i18n": { t: key => key }
    };
    vm.runInNewContext(fs.readFileSync(path.join(core, "viewmodels/menus.js"), "utf8"), {
        define(names, factory) { ViewModel = factory(...names.map(name => dependencies[name])); },
        Promise
    });
    const view = new ViewModel();
    view.title("Title");
    view.name("a".repeat(101));
    assert.equal(view.canSave(), false);
    await view.save();
    assert.equal(saved.length, 0);
    view.name("a".repeat(100));
    assert.equal(view.canSave(), true);
    await view.save();
    assert.equal(saved.length, 1);
    assert.match(fs.readFileSync(path.join(core, "views/menus.html"), "utf8"),
        /id="menu-name"[^>]*maxlength="100"/);
});
