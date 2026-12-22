const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

async function settled() {
    await new Promise(resolve => setImmediate(resolve));
}

async function main() {
    const calls = [];
    const landscapePages = new Set();
    let serial = 0;
    let now = Date.now();
    const pending = [];
    let hold = false;
    const editor = { previewUrl: (releaseId, releaseVersion, pageId) => {
        calls.push([releaseId, releaseVersion, pageId]);
        if (hold) {
            return new Promise(resolve => { pending.push(resolve); });
        }
        return Promise.resolve({
            ok: true,
            data: {
                imageUrl: "/fansub/pages/draft-preview/" + pageId + "-" + (++serial),
                expiresAt: new Date(now + 60000).toISOString()
            }
        });
    } };
    const generation = ko.observable(1);
    let pageLayout;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/models/pagelayout.js"), "utf8"), {
        define: (_, factory) => { pageLayout = factory(); }, Promise
    });
    const dependencies = {
        ko, "models/i18n": { t: key => key },
        "models/session": { isSignedIn: () => true, generation },
        "modules/fansub/models/editor": editor,
        "modules/fansub/models/pagelayout": pageLayout,
        "text!modules/fansub/components/draftpreview.html": ""
    };
    let component;
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/components/draftpreview.js"), "utf8"), {
        define: (names, factory) => { component = factory(...names.map(name => dependencies[name])); },
        Image: class {
            set src(url) {
                this.naturalWidth = Array.from(landscapePages).some(pageId => url.includes("/" + pageId + "-"))
                    ? 1600 : 800;
                this.naturalHeight = 1200;
                Promise.resolve().then(() => this.onload());
            }
        },
        Promise, Error, Date: { now: () => now, parse: Date.parse }, URL, window: { location: { origin: "https://behind.test" } }
    });
    const pages = ko.observableArray([
        { id: "p1", fileName: "1.png" },
        { id: "p2", fileName: "2.png" },
        { id: "p3", fileName: "3.png" }
    ]);
    const preview = new component.viewModel({ releaseId: "r", releaseVersion: 4, pages });
    await settled();
    assert.deepEqual(calls[0], ["r", 4, "p1"]);
    assert.match(preview.images()[0].url, /\/fansub\/pages\/draft-preview\/p1-1$/);
    const originalPageUrl = preview.images()[0].url;
    preview.imageFailed(null, { target: { src: preview.images()[0].url } });
    assert.equal(preview.error(), "fansub.editor.previewError");
    await preview.setMode("spread");
    await settled();
    assert.equal(preview.blankLeft(), false);
    await preview.next();
    await settled();
    assert.equal(preview.images().length, 2);
    assert.equal(preview.images()[0].fileName, "2.png");
    assert.equal(preview.images()[1].fileName, "3.png");
    assert.equal(preview.hasNext(), false);

    now += 60000;
    await preview.previous();
    await settled();
    assert.notEqual(preview.images()[0].url, originalPageUrl);
    await preview.next();
    await settled();

    hold = true;
    generation(2);
    generation(3);
    const before = preview.images().length;
    pending[0]({
        ok: true,
        data: { imageUrl: "/fansub/pages/draft-preview/stale", expiresAt: new Date(now + 60000).toISOString() }
    });
    await settled();
    assert.equal(preview.images().length, before);
    pending[1]({
        ok: true,
        data: { imageUrl: "/fansub/pages/draft-preview/current", expiresAt: new Date(now + 60000).toISOString() }
    });
    await settled();
    assert.match(preview.images()[0].url, /\/current$/);
    pages([]);
    assert.equal(preview.blankLeft(), false);
    assert.equal(preview.images().length, 0);
    preview.dispose();
    assert.equal(preview.images().length, 0);

    hold = false;
    pages([
        { id: "p1", fileName: "1.png" },
        { id: "p2", fileName: "2.png" },
        { id: "p3", fileName: "spread.png" },
        { id: "p4", fileName: "4.png" }
    ]);
    landscapePages.add("p3");
    const mixed = new component.viewModel({ releaseId: "r", releaseVersion: 4, pages });
    await settled();
    await mixed.setMode("spread");
    await mixed.next();
    await settled();
    assert.deepEqual(Array.from(mixed.images(), image => image.fileName), ["2.png"]);
    await mixed.next();
    await settled();
    assert.deepEqual(Array.from(mixed.images(), image => image.fileName), ["spread.png"]);
    await mixed.next();
    await settled();
    assert.deepEqual(Array.from(mixed.images(), image => image.fileName), ["4.png"]);
    await mixed.previous();
    await settled();
    assert.deepEqual(Array.from(mixed.images(), image => image.fileName), ["spread.png"]);
    mixed.dispose();

    editor.previewUrl = () => Promise.resolve({
        ok: true,
        data: { imageUrl: "/fansub/pages/draft-preview/expired", expiresAt: new Date(now - 1000).toISOString() }
    });
    const empty = new component.viewModel({ releaseId: "r", releaseVersion: 4, pages });
    await settled();
    assert.equal(empty.error(), "fansub.editor.previewError");
    assert.equal(empty.images().length, 0);
    empty.dispose();
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
