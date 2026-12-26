const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

async function main() {
    const requests = [];
    const downloads = [];
    const revoked = [];
    const session = { generation: ko.observable(1), grants: ko.observable([]) };
    const locale = { current: ko.observable(null) };
    const dependencies = {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/editorio": {
            download: url => new Promise((resolve, reject) => requests.push({ url, resolve, reject }))
        },
        "text!modules/fansub/components/releasearchive.html": ""
    };
    let component;
    vm.runInNewContext(fs.readFileSync(path.join(root, "components/releasearchive.js"), "utf8"), {
        define: (names, factory) => { component = factory(...names.map(name => dependencies[name])); },
        Promise, encodeURIComponent,
        URL: { createObjectURL: blob => { assert.equal(blob, "zip"); return "blob:test"; },
            revokeObjectURL: url => revoked.push(url) },
        document: {
            createElement: () => ({ click() { downloads.push({ href: this.href, name: this.download }); },
                remove() {} }),
            body: { appendChild() {} }
        },
        setTimeout: action => action()
    });
    const view = new component.viewModel({ releaseId: "release-id" });
    const first = view.download();
    assert.equal(requests[0].url, "/fansub/reader/releases/release-id/archive");
    assert.equal(view.busy(), true);
    await view.download();
    assert.equal(requests.length, 1);
    requests[0].resolve({ ok: true, data: "zip" });
    await first;
    assert.deepEqual(downloads, [{ href: "blob:test", name: "release-release-id.zip" }]);
    assert.deepEqual(revoked, ["blob:test"]);
    assert.equal(view.busy(), false);
    for (const [status, message] of [
        [403, "fansub.reader.archiveDenied"], [404, "fansub.reader.archiveUnavailable"],
        [413, "fansub.reader.archiveTooLarge"], [500, "fansub.reader.archiveError"]
    ]) {
        const request = view.download();
        requests.at(-1).resolve({ ok: false, status });
        await request;
        assert.equal(view.error(), message);
    }
    const failed = view.download();
    requests.at(-1).reject(new Error("network"));
    await failed;
    assert.equal(view.error(), "fansub.reader.archiveError");
    for (const change of [() => session.generation(2), () => session.grants(["read"]), () => locale.current("hu-HU")]) {
        const pending = view.download();
        const request = requests.at(-1);
        change();
        assert.equal(view.busy(), false);
        assert.equal(view.error(), "");
        request.resolve({ ok: true, data: "zip" });
        await pending;
        assert.equal(downloads.length, 1);
    }
    const pending = view.download();
    const last = requests.at(-1);
    view.dispose();
    last.resolve({ ok: true, data: "zip" });
    await pending;
    assert.equal(downloads.length, 1);
    const markup = fs.readFileSync(path.join(root, "components/releasearchive.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/releasearchive.js"), "utf8");
    const reader = fs.readFileSync(path.join(root, "views/reader.html"), "utf8");
    assert.match(reader, /<fansub-release-archive params="releaseId: release\(\)\.id">/);
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const match of (markup + script).matchAll(/['"](fansub\.reader\.archive[^'"]+|fansub\.reader\.download[^'"]+)['"]/g)) {
            assert.ok(messages[match[1]], match[1]);
        }
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
