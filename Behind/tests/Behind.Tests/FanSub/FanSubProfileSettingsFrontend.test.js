const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = path.resolve(process.argv[2]);
const core = path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend");
const ko = require(path.join(core, "libraries/knockout.min.js"));

async function main() {
    let Profile;
    const values = ko.observable({ "fansub.reader.fit": "screen" });
    const installed = ko.observableArray([{
        userSettings: [{
            key: "fansub.reader.fit",
            name: "fansub.reader.fitSetting",
            defaultValue: "width",
            options: [
                { value: "width", name: "fansub.reader.fitWidth" },
                { value: "screen", name: "fansub.reader.fitScreen" }
            ]
        }]
    }]);
    let fail = false;
    const saves = [];
    const dependencies = {
        ko,
        "models/auth": { loadSession: () => Promise.resolve({ ok: true, data: { user: { id: "user", displayName: "User" } } }) },
        "models/session": { isSignedIn: ko.observable(true), isImpersonating: ko.observable(false) },
        "models/user": { href: id => id, label: user => user.displayName },
        "models/about": { loadLocales: () => Promise.resolve({ items: [] }) },
        "models/usersettings": {
            values,
            locale: () => "",
            load: () => Promise.resolve({ ok: true }),
            save: (key, value) => {
                saves.push([key, value]);
                if (fail) {
                    return Promise.resolve({ ok: false, message: "save failed" });
                }
                values(Object.assign({}, values(), { [key]: value }));
                return Promise.resolve({ ok: true });
            }
        },
        "models/i18n": { t: key => key, remembered: () => "" },
        "models/profilepicture": { get: () => Promise.resolve({ url: null }) },
        "models/profiles": { details: () => Promise.resolve({ ok: true, data: { hideEmail: true } }) },
        "models/profileemails": { load: () => Promise.resolve({ ok: true, data: { items: [] } }) },
        "models/modules": { modules: installed }
    };
    vm.runInNewContext(fs.readFileSync(path.join(core, "viewmodels/profile.js"), "utf8"), {
        define: (names, factory) => { Profile = factory(...names.map(name => dependencies[name])); },
        Promise
    });

    const profile = new Profile();
    await profile.activate();
    assert.equal(profile.moduleSettingsReady(), true);
    let setting = profile.moduleSettings()[0];
    assert.equal(setting.value(), "screen");
    setting.value("width");
    await profile.changeModuleSetting(setting);
    assert.deepEqual(saves, [["fansub.reader.fit", "width"]]);
    assert.equal(values()["fansub.reader.fit"], "width");

    setting = profile.moduleSettings()[0];
    setting.value("screen");
    fail = true;
    await profile.changeModuleSetting(setting);
    assert.equal(setting.value(), "width");
    assert.equal(profile.message(), "save failed");

    installed([]);
    assert.equal(profile.moduleSettings().length, 0);
    const view = fs.readFileSync(path.join(core, "views/profile.html"), "utf8");
    assert.match(view, /foreach: moduleSettings/);
    assert.match(view, /change: \$parent\.changeModuleSetting/);
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
