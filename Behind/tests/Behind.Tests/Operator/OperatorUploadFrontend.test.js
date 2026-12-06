const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const core = process.argv[2], operator = process.argv[3];
const ko = require(path.join(core, "libraries/knockout.min.js"));

async function main() {
    const grants = ko.observable(["OperatorUploads.Read", "OperatorUploads.Write"]);
    const session = {
        isSignedIn: ko.observable(true), grants,
        generation: ko.observable(0),
        hasGrant: grant => grants().includes(grant)
    };
    const input = { value: "selected" };
    const requests = [];
    class FormData {
        constructor() { this.items = []; }
        append(...args) { this.items.push(args); }
    }
    const http = {
        get: () => Promise.resolve({ ok: true, data: [{ id: "site" }] }),
        post: (url, form) => {
            requests.push({ url, form });
            return Promise.resolve({ ok: true, data: { runId: "run" } });
        }
    };
    let ViewModel;
    vm.runInNewContext(fs.readFileSync(path.join(operator, "viewmodels/uploads.js"), "utf8"), {
        define: (_, factory) => { ViewModel = factory(ko, http, session, { t: value => value }); },
        document: { getElementById: () => input }, FormData, Promise, JSON, Array, Error, encodeURIComponent
    });
    const model = new ViewModel();
    model.activate();
    await new Promise(resolve => setImmediate(resolve));
    model.chooseFiles(null, { target: { files: [{ name: "a" }, { name: "b" }] } });
    await model.submit();
    assert.equal(requests.length, 1);
    assert.equal(requests[0].url, "/operator/upload-sites/site/runs");
    assert.equal(requests[0].form.items.filter(item => item[0] === "files").length, 2);
    assert.equal(input.value, "");
    assert.equal(model.files().length, 0);
    input.value = "selected again";
    model.chooseFiles(null, { target: { files: [{ name: "a" }] } });
    session.generation(1);
    assert.equal(input.value, "");
    assert.equal(model.files().length, 0);
    model.dispose();
}
main().catch(error => { console.error(error); process.exitCode = 1; });
