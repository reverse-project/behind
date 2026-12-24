const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const root = process.argv[2];
const ko = require(path.join(root, "libraries/knockout.min.js"));

function load(file, dependencies) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => dependencies[name])); },
        Promise, window: { confirm: () => true }
    }, { filename: file });
    return result;
}

async function main() {
    const calls = [];
    const columns = [{ name: "Id", isKey: true, storeType: "text" }];
    const tables = [
        { name: "Editable", entityName: "Editable entity", isReadOnly: false, rows: 1, columns },
        { name: "Audit", entityName: "Audit entity", isReadOnly: true, rows: 1, columns }
    ];
    const rawDatabase = {
        tables: () => Promise.resolve({ ok: true, data: { tables } }),
        rows: (name, query) => {
            calls.push({ name, query });
            return Promise.resolve({
                ok: true, message: "", data: { page: 1, pageCount: 1, total: 1, items: [{ Id: name + " row" }] }
            });
        }
    };
    const i18n = { t: key => key };
    const pager = load("models/pager.js", { ko, "models/i18n": i18n });
    const Page = load("viewmodels/rawdatabase.js", {
        ko, "models/session": { isSignedIn: ko.observable(true), grants: ko.observable([]), hasGrant: () => true },
        "models/rawdatabase": rawDatabase, "models/pager": pager, "models/i18n": i18n
    });
    const page = new Page();
    await page.activate();
    assert.equal(page.selected(), null);

    for (const [index, writable] of [[0, true], [1, false]]) {
        page.open(page.tables()[index]);
        await new Promise(resolve => setImmediate(resolve));
        assert.equal(page.selectedName(), tables[index].name);
        assert.equal(page.selected().entityName, tables[index].entityName);
        assert.equal(calls[index].name, tables[index].name);
        assert.equal(calls[index].query.page, 1);
        assert.equal(page.rows()[0].cells[0].text, tables[index].name + " row");
        assert.equal(page.canWrite(), writable);
        page.newRow();
        assert.equal(page.editor() !== null, writable);
    }

    page.selectedName("Editable");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(page.selected().name, "Editable");
    assert.equal(page.rows()[0].cells[0].text, "Editable row");
    page.close();
    assert.equal(page.selected(), null);
    assert.equal(page.rows().length, 0);
    console.log("Raw database frontend tests completed");
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
