const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

function load(file, dependencies, globals = {}) {
    let exported;
    vm.runInNewContext(fs.readFileSync(file, "utf8"), {
        define: (names, factory) => { exported = factory(...names.map(name => dependencies[name])); },
        Promise,
        ...globals
    });
    return exported;
}

function observable(initial) {
    let value = initial;
    return function (next) {
        if (arguments.length) value = next;
        return value;
    };
}

async function main() {
    const root = process.argv[2];
    const moduleRoot = process.argv[3];
    const results = load(path.join(root, "models/results.js"), {
        "models/i18n": { tOr: (key, fallback) => fallback }
    });
    let status = { state: "Running", stage: "copy", rowsCopied: 2, error: null };
    const model = load(path.join(moduleRoot, "models/databasemigrator.js"), {
        "models/results": results,
        "models/http": {
            get: () => Promise.resolve({ ok: true, data: status }),
            post: () => Promise.resolve({ ok: true })
        }
    });
    let poll;
    const ko = {
        observable,
        pureComputed: fn => Object.assign(fn, { dispose() {} })
    };
    const ViewModel = load(path.join(moduleRoot, "viewmodels/databasemigrator.js"), {
        ko,
        "models/session": { isSignedIn: () => true, hasGrant: () => true },
        "modules/database-migrator/models/databasemigrator": model
    }, { window: {
        setTimeout: fn => { poll = fn; return 1; },
        clearTimeout: () => { poll = undefined; }
    } });
    const viewModel = new ViewModel();
    await viewModel.refresh();
    assert.equal(viewModel.state(), "Running");
    assert.equal(viewModel.rowsCopied(), 2);
    assert.equal(typeof poll, "function");
    status = { state: "Failed", stage: "copy", rowsCopied: 2, error: "ContactForms missing" };
    await viewModel.refresh();
    assert.equal(viewModel.state(), "Failed");
    assert.equal(viewModel.error(), "ContactForms missing");
    assert.equal(poll, undefined);
    viewModel.dispose();
}

main().catch(error => { console.error(error); process.exitCode = 1; });
