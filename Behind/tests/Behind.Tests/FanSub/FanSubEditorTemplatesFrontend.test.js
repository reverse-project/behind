const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const locales = ["en-US", "hu-HU"].map(name =>
    JSON.parse(fs.readFileSync(path.join(root, "locales", name + ".json"), "utf8")).messages);

for (const name of ["propertymanager", "workmanager", "unitmanager"]) {
    const markup = fs.readFileSync(path.join(root, "components", name + ".html"), "utf8");
    assert.match(markup, /class="container-fluid behind-full"/);
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data",
            "with($context){with($data || {}){return ({" + match[1] + "});}}"), name + ": " + match[1]);
    }
    for (const match of markup.matchAll(/['"](fansub\.catalogUi\.[^'"]+)['"]/g)) {
        for (const locale of locales) {
            assert.ok(locale[match[1]], name + ": missing translation " + match[1]);
        }
    }
}

for (const name of ["releaseeditor", "releasereview", "draftpreview"]) {
    const markup = fs.readFileSync(path.join(root, "components", name + ".html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components", name + ".js"), "utf8");
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data",
            "with($context){with($data || {}){return ({" + match[1] + "});}}"), name + ": " + match[1]);
    }
    for (const match of (markup + script).matchAll(/['"]((?:fansub\.editor|fansub\.review)\.[^'"]+)['"]/g)) {
        for (const locale of locales) {
            assert.ok(locale[match[1]], name + ": missing translation " + match[1]);
        }
    }

    const releaseEditor = fs.readFileSync(path.join(root, "components", "releaseeditor.html"), "utf8");
    assert.match(releaseEditor, /data-bind="t: 'fansub\.editor\.formatLimit'"/);
    assert.match(releaseEditor, /options: localeOptions, optionsText: 'label', optionsValue: 'code'/);
    assert.doesNotMatch(releaseEditor, /textInput: locale/);
    assert.match(releaseEditor, /class="badge" data-bind="css: \{ 'bg-secondary': status === 0, 'bg-success': status !== 0 \}/);
    assert.match(releaseEditor, /class="badge" data-bind="css: \{ 'bg-secondary': isDraft\(\), 'bg-success': !isDraft\(\) \}/);
    assert.match(releaseEditor, /isDraft\(\) \? 'fansub\.editor\.saveDraft' : 'fansub\.editor\.editPublished'/);
    assert.match(releaseEditor, /fansub\.editor\.revisionInstructions/);
    assert.match(releaseEditor, /fansub\.editor\.replacePageInstructions/);
    const submittedMessage = releaseEditor.indexOf("'fansub.editor.alreadySubmitted'");
    const completeAction = releaseEditor.indexOf("click: submit");
    const lockedEditor = releaseEditor.indexOf('<fieldset data-bind="disable: submitted">');
    const endLockedEditor = releaseEditor.indexOf("</fieldset>", lockedEditor);
    assert.ok(submittedMessage >= 0 && completeAction > endLockedEditor,
        "the single completion action must remain accessible outside the locked fieldset");
    assert.match(releaseEditor, /submitted\(\) \? \(canPublishImmediately\(\) \? 'fansub\.editor\.publishDirect' : 'fansub\.editor\.publish'\)/);
    assert.match(releaseEditor, /submitted\(\) && supportsDeliveries\(\) && !supportsPages\(\) && !deliveries\(\)\.length/);
    assert.match(releaseEditor, /accept="\.srt,\.zip,\.torrent" multiple/);
    assert.match(releaseEditor, /accept="image\/png,image\/jpeg,image\/webp,image\/gif,application\/zip,\.[^"]*" multiple/);
    for (const locale of locales) {
        assert.ok(locale["fansub.delivery.requiredForPublication"]);
        assert.ok(locale["fansub.delivery.submittedWithoutVisibleFiles"]);
        assert.ok(locale["fansub.delivery.pendingUpload"]);
        assert.ok(locale["fansub.delivery.uploaded"]);
    }
    assert.equal((releaseEditor.match(/click: submit/g) || []).length, 1);
    assert.doesNotMatch(releaseEditor, /click: uploadDelivery|click: publish/);
    assert.ok(releaseEditor.indexOf("value: teamId") > releaseEditor.indexOf("'fansub.editor.teams'"));
    assert.ok(releaseEditor.indexOf("value: teamId") < releaseEditor.indexOf("'fansub.editor.checklist'"));
    assert.equal((releaseEditor.match(/value: teamId/g) || []).length, 1);
    for (const locale of locales) {
        assert.ok(locale["fansub.editor.formatLimit"]);
        assert.ok(locale["fansub.editor.noLanguages"]);
        assert.ok(locale["fansub.editor.selectLanguage"]);
    }
}
