const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

function moduleOf(file, deps) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => deps[name])); },
        Promise, encodeURIComponent
    });
    return result;
}

async function main() {
    const messages = new Map([
        ["widgets.fansubSignInRequired", "Please sign in."],
        ["widgets.fansubAccessDenied", "Access denied."],
        ["common.error.generic", "Something went wrong."]
    ]);
    const i18n = {
        t: key => messages.get(key) || key,
        date: value => "date:" + value
    };
    const response = { ok: false, status: 401 };
    const requests = [];
    const http = { get: url => {
        requests.push(url);
        return Promise.resolve(response);
    } };
    const headerWidget = moduleOf("components/headerwidget.js", {
        ko,
        "models/i18n": i18n,
        "text!modules/fansub/components/headerwidget.html": fs.readFileSync(
            path.join(root, "components/headerwidget.html"), "utf8")
    });
    const headerView = new headerWidget.viewModel({ items: [] });
    assert.equal(headerView.t("widgets.fansubHeaderEmpty"), "widgets.fansubHeaderEmpty");
    assert.match(headerWidget.template, /fansubHeaderEmpty/);

    const headerModel = moduleOf("models/widgets.js", {
        ko, "models/http": http, "models/i18n": i18n,
        "modules/fansub/components/headerwidget": headerWidget,
        "modules/fansub/components/authenticatedimage": {}
    });
    await assert.rejects(headerModel.load(), /Please sign in\./);
    response.status = 403;
    await assert.rejects(headerModel.load(), /Access denied\./);
    response.status = 200;
    response.ok = true;
    response.data = { items: [] };
    const emptyHeader = await headerModel.load();
    assert.deepEqual(emptyHeader.component.params.items, []);

    const releaseWidget = moduleOf("components/releasewidget.js", {
        ko,
        "models/i18n": i18n,
        "text!modules/fansub/components/releasewidget.html": fs.readFileSync(
            path.join(root, "components/releasewidget.html"), "utf8")
    });
    const releaseModel = moduleOf("models/releaseswidget.js", {
        ko, "models/http": http, "models/i18n": i18n,
        "modules/fansub/components/releasewidget": releaseWidget
    });
    response.ok = false;
    response.status = 401;
    await assert.rejects(releaseModel.load("fansub.releases", 5), /Please sign in\./);
    response.status = 403;
    await assert.rejects(releaseModel.load("fansub.releases", 5), /Access denied\./);
    response.ok = true;
    response.status = 200;
    response.data = { items: [{
        intellectualPropertyName: "<img src=x>",
        workName: "Work",
        workUnitName: "Chapter",
        locale: "hu-HU",
        createdAt: "2026-12-24T09:00:00Z",
        href: "#/fansub/reader/release-id"
    }] };
    const loaded = await releaseModel.load("fansub.releases", 5);
    assert.equal(requests.at(-1), "/fansub/widgets/releases?limit=5");
    assert.deepEqual(loaded.component.params.items, response.data.items);
    const view = new releaseWidget.viewModel({ items: response.data.items });
    assert.equal(view.items()[0].intellectualPropertyName, "<img src=x>");
    assert.equal(view.date(view.items()[0].createdAt), "date:2026-12-24T09:00:00Z");
    assert.match(releaseWidget.template, /text: intellectualPropertyName/);
    assert.doesNotMatch(releaseWidget.template, /html:/);

    for (const locale of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", locale + ".json"), "utf8")).messages;
        for (const key of [
            "widgets.fansubAccessDenied",
            "widgets.fansubHeaderEmpty",
            "widgets.fansubReleases",
            "widgets.fansubReleasesEmpty",
            "widgets.fansubSignInRequired"
        ]) {
            assert.ok(messages[key], `${locale} is missing ${key}`);
        }
    }
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
