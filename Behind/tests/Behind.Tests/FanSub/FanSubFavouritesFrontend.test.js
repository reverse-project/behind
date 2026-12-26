const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];

function observable(initial) {
    let value = initial;
    return function (next) {
        if (arguments.length) {
            value = next;
        }
        return value;
    };
}

function load(file, dependencies) {
    let result;
    const define = (names, factory) => { result = factory(...names.map(name => dependencies[name])); };
    vm.runInNewContext(fs.readFileSync(path.join(frontend, file), "utf8"), { define, Promise },
        { filename: file });
    return result;
}

async function main() {
    let sessionChanged;
    let changes = 0;
    let failed = false;
    let registered;
    const signedIn = observable(true);
    const calls = [];
    const session = {
        isSignedIn: signedIn,
        generation: {
            subscribe: callback => {
                sessionChanged = callback;
                return { dispose() {} };
            }
        }
    };
    const http = {
        get: url => {
            calls.push(["GET", url]);
            return Promise.resolve({ ok: true, data: { isFavourite: false } });
        },
        put: url => {
            calls.push(["PUT", url]);
            return Promise.resolve({ ok: !failed });
        },
        delete: url => {
            calls.push(["DELETE", url]);
            return Promise.resolve({ ok: !failed });
        }
    };
    const ko = {
        observable,
        observableArray: observable,
        pureComputed: getter => getter,
        unwrap: value => value,
        components: {
            isRegistered: () => false,
            register: (name, value) => { registered = [name, value]; }
        }
    };
    const Button = load("modules/fansub/components/favouritebutton.js", {
        ko, "models/http": http, "models/i18n": { t: key => key },
        "models/session": session, "text!modules/fansub/components/favouritebutton.html": "template"
    });
    assert.equal(registered[0], "fansub-favourite-button");
    const button = new Button({ kind: "ip", targetId: "123", label: "label", onChanged: () => { changes++; } });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(button.ready(), true);
    await button.toggle();
    assert.equal(button.selected(), true);
    assert.equal(changes, 1);
    failed = true;
    await button.toggle();
    assert.equal(button.selected(), true);
    assert.equal(button.error(), "fansub.favourites.error");
    failed = false;
    await button.toggle();
    assert.equal(button.selected(), false);
    assert.deepEqual(calls.map(call => call[0]), ["GET", "PUT", "DELETE", "DELETE"]);
    signedIn(false);
    sessionChanged();
    assert.equal(button.ready(), false);
    button.dispose();

    const pages = [];
    const Catalog = load("modules/fansub/viewmodels/catalog.js", {
        ko,
        "models/i18n": { t: key => key },
        "modules/fansub/models/languages": { label: code => code },
        "modules/fansub/models/catalog": {
            get: () => Promise.resolve({ id: "123", name: "Example" }),
            likers: (_, page) => {
                pages.push(page);
                return Promise.resolve({ items: [{ userId: "u", displayName: "User" }], page, pageCount: 2, total: 21 });
            }
        }
    });
    const catalog = new Catalog({ params: { id: "123" } });
    await catalog.activate();
    assert.equal(catalog.property().name, "Example");
    assert.equal(catalog.likers().items[0].displayName, "User");
    await catalog.nextLikers();
    await catalog.previousLikers();
    assert.deepEqual(pages, [1, 2, 1]);
    const filteredCatalog = new Catalog({ params: { id: "123", workId: "work", teamId: "team/id" } });
    assert.equal(filteredCatalog.workHref("work"), "#/fansub/catalog/123/works/work?teamId=team%2Fid");
    assert.equal(filteredCatalog.groupCatalogHref, "#/fansub/catalog/123/works/work/volumes?teamId=team%2Fid");
    assert.equal(filteredCatalog.groupHref("group"), "#/fansub/catalog/123/works/work/volumes/group?teamId=team%2Fid");
    assert.equal(filteredCatalog.propertyHref, "#/fansub/catalog/123?teamId=team%2Fid");
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
