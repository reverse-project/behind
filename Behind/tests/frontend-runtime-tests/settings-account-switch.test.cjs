const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");

const core = path.resolve(__dirname, "../../src/Core/Behind.Core.WebApi/Frontend");
const ko = require(path.join(core, "libraries/knockout.min.js"));

test("VAPID generation warns, protects unsaved settings, and reloads the generated keys", async () => {
    let publicKey = "";
    let approved = false;
    let permitted = true;
    const confirmations = [];
    const calls = [];
    const fields = () => [
        { path: "Backend:Notifications:WebPush:PublicKey", type: "string", value: publicKey, sensitive: false, editable: true, action: null },
        { path: "Backend:Notifications:WebPush:PrivateKey", type: "string", value: publicKey ? "masked" : "", sensitive: true, editable: true, action: "generate" }
    ];
    const securityFields = () => [
        { path: "Security:Jwt:Issuer", type: "string", value: "issuer", sensitive: false, editable: true, action: null }
    ];
    const settings = {
        load: async () => ({ ok: true, data: { readOnly: false, files: [
            { name: "backend.json", fields: fields() },
            { name: "security.json", fields: securityFields() }
        ] } }),
        generate: async (file, field) => {
            calls.push([file, field]);
            publicKey = "generated-public";
            return { ok: true, message: "done", data: { otpUri: null } };
        }
    };
    const session = { isSignedIn: ko.observable(true), grants: ko.observable([]), hasGrant: grant => grant === "Configuration.Read" || permitted };
    function Editor() {
        this.invalidate = () => {};
        this.key = ko.observable("");
        this.load = async () => ({ ok: true });
        this.canSave = ko.observable(true);
    }
    const dependencies = {
        ko, "models/settings": settings, "models/session": session, "models/i18n": { t: key => key },
        "viewmodels/emailsettings": Editor, "viewmodels/loggingsettings": Editor,
        "viewmodels/opentelemetrysettings": Editor, "viewmodels/forwardedheaderssettings": Editor, "viewmodels/oidcsettings": Editor
    };
    let Settings;
    vm.runInNewContext(fs.readFileSync(path.join(core, "viewmodels/settings.js"), "utf8"), {
        define(names, factory) { Settings = factory(...names.map(name => dependencies[name])); },
        Promise, window: { confirm: message => { confirmations.push(message); return approved; } }
    });
    const view = new Settings();
    await view.refresh();
    let [publicField, privateField] = view.selected().fields;
    publicField.value("unsaved");
    await privateField.perform();
    assert.equal(confirmations.length, 0);
    publicField.value("");
    const securityField = view.files().find(file => file.name === "security.json").fields[0];
    securityField.value("unsaved");
    await privateField.perform();
    assert.equal(confirmations.length, 0);
    securityField.value("issuer");
    await privateField.perform();
    assert.deepEqual(confirmations, ["settings.confirmVapidGenerate"]);
    assert.equal(calls.length, 0);
    approved = true;
    await privateField.perform();
    assert.deepEqual(calls, [["backend.json", "Backend:Notifications:WebPush:PrivateKey"]]);
    [publicField, privateField] = view.selected().fields;
    assert.equal(publicField.value(), "generated-public");
    assert.equal(privateField.value(), "");
    view.readOnly(true);
    await privateField.perform();
    assert.equal(calls.length, 1);
});

test("password sign-in switch follows server state and saves both boolean values", async () => {
    let enabled = false;
    const saved = [];
    const settings = {
        load: async () => ({ ok: true, data: { readOnly: false, files: [{
            name: "backend.json", fields: [{
                path: "Backend:Accounts:Password", type: "boolean", value: String(enabled),
                sensitive: false, editable: true, action: null
            }]
        }, {
            name: "appsettings.json", editor: "logging", fields: [{
                path: "AllowedHosts", type: "string", value: "*",
                sensitive: false, editable: true, action: null
            }]
        }] } }),
        save: async (file, values) => {
            saved.push([file, values["Backend:Accounts:Password"]]);
            enabled = values["Backend:Accounts:Password"];
            return { ok: true, message: "saved" };
        }
    };
    const session = {
        isSignedIn: ko.observable(true), grants: ko.observable([]), hasGrant: () => true
    };
    function Editor() {
        this.invalidate = () => {};
        this.key = ko.observable("");
        this.load = async () => ({ ok: true });
        this.canSave = ko.observable(true);
    }
    const dependencies = {
        ko, "models/settings": settings, "models/session": session, "models/i18n": { t: key => key },
        "viewmodels/emailsettings": Editor, "viewmodels/loggingsettings": Editor,
        "viewmodels/opentelemetrysettings": Editor, "viewmodels/forwardedheaderssettings": Editor, "viewmodels/oidcsettings": Editor
    };
    let Settings;
    vm.runInNewContext(fs.readFileSync(path.join(core, "viewmodels/settings.js"), "utf8"), {
        define(names, factory) { Settings = factory(...names.map(name => dependencies[name])); },
        Promise
    });

    const view = new Settings();
    await view.refresh();
    assert.equal(view.canEdit(), true);
    assert.equal(view.selected().fields[0].value(), false);
    for (const value of [true, false]) {
        const field = view.selected().fields[0];
        field.value(value);
        assert.equal(view.selected().isChanged(), true);
        await view.save();
        assert.equal(view.selected().fields[0].value(), value);
        assert.equal(view.selected().isChanged(), false);
    }
    assert.deepEqual(saved, [["backend.json", true], ["backend.json", false]]);
    await view.choose(view.files()[1]);
    view.selected().fields[0].value("localhost");
    assert.equal(view.selected().isChanged(), true);
    assert.equal(view.selected().isValid(), true);
});

test("structured values reject invalid JSON and module saves reload only after success", async () => {
        let responseOk = false;
        let reloads = 0;
        const saved = [];
        const fields = [
            { path: "Backend:Modules:forum", type: "boolean", value: "true", sensitive: false, editable: true, action: null },
            { path: "ConnectionStrings", type: "object", value: '{"Default":"a-....ue"}', sensitive: true, editable: true, action: null }
        ];
        const settings = {
            load: async () => ({ ok: true, data: { readOnly: false, files: [{ name: "backend.json", fields }] } }),
            save: async (file, values) => {
                saved.push([file, values]);
                return { ok: responseOk, message: "" };
            }
        };
        const session = { isSignedIn: ko.observable(true), grants: ko.observable([]), hasGrant: () => true };
        function Editor() {
            this.invalidate = () => {};
        this.key = ko.observable("");
            this.load = async () => ({ ok: true });
            this.canSave = ko.observable(true);
        }
        const dependencies = {
            ko, "models/settings": settings, "models/session": session, "models/i18n": { t: key => key },
            "viewmodels/emailsettings": Editor, "viewmodels/loggingsettings": Editor,
            "viewmodels/opentelemetrysettings": Editor, "viewmodels/forwardedheaderssettings": Editor,
            "viewmodels/oidcsettings": Editor
        };
        let Settings;
        vm.runInNewContext(fs.readFileSync(path.join(core, "viewmodels/settings.js"), "utf8"), {
            define(names, factory) { Settings = factory(...names.map(name => dependencies[name])); },
            Promise, window: { location: { reload() { reloads++; } } }
        });

        const view = new Settings();
        await view.refresh();
        const [module, map] = view.selected().fields;
        assert.equal(map.value(), '{"Default":"a-....ue"}');
        module.value(false);
        map.value("{");
        assert.equal(view.selected().isValid(), false);
        await view.save();
        assert.equal(saved.length, 0);
        map.value('{"Default":"a-....ue","New":"value"}');
        await view.save();
        assert.equal(reloads, 0);
        assert.equal(saved[0][1].ConnectionStrings.New, "value");
        responseOk = true;
        await view.save();
        assert.equal(reloads, 1);
});
