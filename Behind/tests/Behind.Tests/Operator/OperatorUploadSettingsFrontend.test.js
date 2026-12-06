const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const root = process.argv[2];
const ko = require(path.join(root, "libraries/knockout.min.js"));

async function main() {
    let stored = [], saves = 0, readOnly = false;
    const settings = {
        load: () => Promise.resolve({ ok: true, data: { readOnly, files: [{
            name: "operator.json", editor: null, fields: [{
                path: "OperatorUpload:Sites", type: "array", value: JSON.stringify(stored),
                editable: true, sensitive: false, action: null
            }]
        }] } }),
        save: (file, values) => {
            assert.equal(file, "operator.json");
            stored = values["OperatorUpload:Sites"];
            saves++;
            return Promise.resolve({ ok: true, message: "" });
        }
    };
    const session = { isSignedIn: ko.observable(true), grants: ko.observable([]), hasGrant: () => true };
    const stub = function () {
        this.invalidate = () => {};
        this.canSave = () => true;
        this.load = () => Promise.resolve({ ok: true });
    };
    const dependencies = {
        ko, "models/settings": settings, "models/session": session, "models/i18n": { t: value => value },
        "viewmodels/emailsettings": stub, "viewmodels/loggingsettings": stub,
        "viewmodels/opentelemetrysettings": stub, "viewmodels/oidcsettings": stub,
        "viewmodels/forwardedheaderssettings": stub
    };
    let Settings;
    vm.runInNewContext(fs.readFileSync(path.join(root, "viewmodels/settings.js"), "utf8"), {
        define: (names, factory) => { Settings = factory(...names.map(name => dependencies[name])); },
        Promise, URL, window: { confirm: () => true }
    });
    const page = new Settings();
    await page.refresh();
    let field = page.selected().fields[0];
    assert.equal(field.structured.visual(), true);
    field.structured.toggle();
    const site = { Id: "11111111-1111-4111-8111-111111111111", Name: "Incoming",
        GraphId: "22222222-2222-4222-8222-222222222222", GraphVersion: 1,
        ServiceUserId: "33333333-3333-4333-8333-333333333333", FileInput: "files" };
    field.value(JSON.stringify([site]));
    assert.equal(page.selected().isValid(), true);
    await page.save();
    assert.equal(saves, 1);
    assert.equal(stored[0].Name, "Incoming");
    field = page.selected().fields[0];
    assert.equal(field.structured.visual(), false);
    field.value("[]");
    await page.save();
    assert.equal(saves, 2);
    assert.equal(stored.length, 0);
    readOnly = true;
    await page.refresh();
    field = page.selected().fields[0];
    field.structured.toggle();
    field.value(JSON.stringify([site]));
    await page.save();
    assert.equal(saves, 2);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
