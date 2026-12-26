const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = path.resolve(process.argv[2]);
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

function moduleOf(file, deps) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => deps[name])); },
        Promise, Set, URL
    });
    return result;
}

async function main() {
    const calls = [];
    const teamId = "12345678-1234-1234-1234-123456789abc";
    const requestId = "abcdefab-1234-1234-1234-123456789abc";
    let response = { ok: true, data: { teamId, teamVersion: 3, requestId, requestVersion: 1 } };
    const http = {
        post: (url, body) => {
            calls.push([url, body]);
            return Promise.resolve(response);
        }
    };
    const api = moduleOf("models/teamregistration.js", { "models/http": http });
    const profile = {
        fullName: "Team",
        shortCode: "TEAM_1",
        members: ["Alice"],
        websiteUrl: null,
        description: "About"
    };
    assert.deepEqual(await api.submit(profile), response);
    assert.deepEqual(calls[0], ["/fansub/team-registration-requests", profile]);
    response = { ok: true, data: { teamId, teamVersion: 0, requestId, requestVersion: 1 } };
    await assert.rejects(api.submit(profile), /Invalid team registration response/);

    const signedIn = ko.observable(false);
    const i18n = { t: key => key, tOr: (key, fallback) => key + ":" + fallback };
    const Registration = moduleOf("components/teamregistration.js", {
        ko, "models/i18n": i18n, "models/session": { isSignedIn: signedIn },
        "modules/fansub/models/teamregistration": api,
        "text!modules/fansub/components/teamregistration.html": ""
    }).viewModel;
    const registration = new Registration();
    assert.equal(registration.canSubmit(), false);
    await registration.submit();
    assert.equal(calls.length, 2, "anonymous users cannot submit");

    signedIn(true);
    registration.fullName(" Team ");
    registration.shortCode("TEAM_1");
    registration.description(" Description ");
    registration.websiteUrl(" ");
    registration.newMember(" Alice ");
    registration.addMember();
    assert.deepEqual(JSON.parse(JSON.stringify(registration.members())), [{ name: "Alice", status: "Active" }]);
    registration.newMember("alice");
    registration.addMember();
    assert.match(registration.error(), /fansub\.teamRegistration\.memberInvalid/);
    registration.newMember("Bob");
    registration.addMember();
    registration.members()[1].status = "Inactive";

    response = { ok: true, data: { teamId, teamVersion: 3, requestId, requestVersion: 1 } };
    await registration.submit();
    assert.deepEqual(JSON.parse(JSON.stringify(calls.at(-1)[1])), {
        fullName: "Team",
        shortCode: "TEAM_1",
        members: [{ name: "Alice", status: "Active" }, { name: "Bob", status: "Inactive" }],
        websiteUrl: null,
        description: "Description"
    });
    assert.deepEqual(JSON.parse(JSON.stringify(registration.submitted())), {
        teamId, teamVersion: 3, requestId, requestVersion: 1
    });
    assert.match(registration.notice(), /submitted for review/);
    assert.equal(registration.canSubmit(), false, "successful submission cannot be repeated from the same form");
    const callCount = calls.length;
    await registration.submit();
    assert.equal(calls.length, callCount);

    signedIn(false);
    assert.equal(registration.canSubmit(), false);
    registration.dispose?.();

    const rejectedRegistration = new Registration();
    signedIn(true);
    rejectedRegistration.fullName("Team");
    rejectedRegistration.shortCode("TEAM");
    rejectedRegistration.description("Description");
    response = { ok: false, status: 409, data: { reason: "duplicate" } };
    await rejectedRegistration.submit();
    assert.match(rejectedRegistration.error(), /fansub\.teamRegistration\.rejected/);
    response = { ok: false, status: 0 };
    await rejectedRegistration.submit();
    assert.match(rejectedRegistration.error(), /fansub\.teamRegistration\.uncertain/);

    const markup = fs.readFileSync(path.join(root, "components/teamregistration.html"), "utf8");
    assert.match(markup, /fansub\.teamRegistration\.teamVersion/);
    assert.match(markup, /fansub\.teamRegistration\.requestVersion/);
    const statusBinding = markup.match(/data-bind="([^"]*memberStatusOptions[^"]*)"/)[1];
    const evaluateBinding = new Function("$context", "$data",
        "with($context){with($data || {}){return ({" + statusBinding + "});}}");
    assert.equal(evaluateBinding({ $root: {}, $parent: registration }, { status: "Active" }).options,
        registration.memberStatusOptions);
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }

    const catalogMarkup = fs.readFileSync(path.join(root, "components/catalogindex.html"), "utf8");
    assert.match(catalogMarkup, /href="#\/fansub\/register-team"/);
    assert.equal(moduleOf("controllers/teamregistration.js", {
        ko: { components: { isRegistered: () => false, register: () => {} } },
        "controllers/controller": (view, init) => ({ view, init }),
        "text!modules/fansub/views/teamregistration.html": "view",
        "modules/fansub/components/teamregistration": {}
    }).view, "view");
}

main().catch(error => { console.error(error); process.exitCode = 1; });
