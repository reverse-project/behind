const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));

function moduleOf(file, deps, globals = {}) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), {
        define: (names, factory) => { result = factory(...names.map(name => deps[name])); },
        Promise, encodeURIComponent, ...globals
    });
    return result;
}

async function settled() {
    await new Promise(resolve => setImmediate(resolve));
}

async function main() {
    const calls = [];
    const http = {
        get: url => { calls.push(["GET", url]); return Promise.resolve({ ok: true }); },
        post: (url, body) => { calls.push(["POST", url, body]); return Promise.resolve({ ok: true }); }
    };
    const model = moduleOf("models/wiki.js", { "models/http": http });
    const id = "72659bbf-fadd-4af4-9bcb-55a8ce2bf94b";
    const title = "A ] \\ page <script>";
    const token = model.link({ id, title });
    const segments = model.segments("Before " + token + " after");
    assert.equal(segments.length, 3);
    assert.equal(segments[1].text, title);
    assert.equal(segments[1].href, "#/fansub/wiki/" + id);
    assert.equal(model.segments("[[javascript:alert(1)|unsafe]]")[0].href, null);
    assert.equal(model.parts("Before " + token + " after").map(part => part.token || part.text).join(""),
        "Before " + token + " after");
    assert.equal(model.parts("[[invalid|page]]")[0].text, "[[invalid|page]]");
    await model.list(2, "hello & world");
    await model.publish(id, 4);
    await model.remove(id, "hard/delete", 4, 9);
    await model.properties(2, "fan & art");
    await model.property(id);
    await model.works(3, "manga", id);
    await model.work(id);
    assert.equal(calls[0][1], "/fansub/wiki/pages?page=2&pageSize=20&search=hello%20%26%20world");
    assert.equal(calls[1][2].expectedVersion, 4);
    assert.equal(calls[2][1], "/fansub/manage/wiki/pages/" + id + "/hard/delete/observed");
    assert.equal(calls[2][2].expectedVersion, 4);
    assert.equal(calls[2][2].expectedLifecycleToken, 9);
    assert.equal(calls[3][1], "/fansub/manage/wiki/catalog/properties?page=2&pageSize=20&search=fan%20%26%20art");
    assert.equal(calls[4][1], "/fansub/manage/wiki/catalog/properties/" + id);
    assert.equal(calls[5][1], "/fansub/manage/wiki/catalog/works?page=3&pageSize=20&search=manga&intellectualPropertyId=" + id);
    assert.equal(calls[6][1], "/fansub/manage/wiki/catalog/works/" + id);

    class Delta {
        constructor() { this.ops = []; }
        insert(value) { this.ops.push({ insert: value }); return this; }
        retain(value) { this.ops.push({ retain: value }); return this; }
        delete(value) { this.ops.push({ delete: value }); return this; }
    }
    class Quill {
        static import(name) { return name === "delta" ? Delta : class {}; }
        static register() {}
        constructor(element, options) {
            this.options = options;
            this.root = {
                attributes: {},
                setAttribute(name, value) { this.attributes[name] = value; },
                removeAttribute(name) { delete this.attributes[name]; }
            };
            this.clipboard = { addMatcher: (_, matcher) => { this.matcher = matcher; } };
            this.controls = [{ disabled: false, setAttribute: () => {} }];
            this.toolbar = { container: {
                querySelectorAll: () => this.controls,
                classList: { add: () => {} },
                setAttribute: () => {}
            } };
            this.handlers = {};
            this.contents = new Delta().insert("\n");
            Quill.instance = this;
        }
        on(name, handler) { this.handlers[name] = handler; }
        getModule() { return this.toolbar; }
        enable(enabled) { this.enabled = enabled; }
        getContents() { return this.contents; }
        setContents(contents) { this.contents = contents; }
        setText(value) { this.text = value; }
        getLength() {
            return this.contents.ops.reduce((length, op) =>
                length + (typeof op.insert === "string" ? op.insert.length : 1), 0);
        }
        getSelection() { return null; }
        getLines() { return this.inCodeBlock ? [{}] : []; }
        getIndex() { return 0; }
        getFormat() { return { "code-block": "plain" }; }
        updateContents(change) { this.change = change; }
        setSelection(index, length) { this.selection = { index, length }; }
        focus() {}
    }
    const bodyEditor = moduleOf("components/wikibody.js", {
        ko, quill: Quill, "models/i18n": { t: key => key }, "modules/fansub/models/wiki": model
    });
    const bodyElement = {};
    const originalBody = "start\r\n" + token + "\r" + token + "\n";
    const bodyOptions = { value: ko.observable(originalBody), enabled: ko.observable(true), invalid: ko.observable(false) };
    ko.bindingHandlers.fansubWikiBody.init(bodyElement, () => bodyOptions);
    ko.bindingHandlers.fansubWikiBody.update(bodyElement, () => bodyOptions);
    assert.equal(Quill.instance.options.theme, "snow");
    assert.ok(Quill.instance.options.modules.toolbar.length);
    assert.equal(Quill.instance.matcher({ getAttribute: () => token }).ops[0].insert.fansubWikiLink, token);
    assert.equal(Quill.instance.matcher({ getAttribute: () => "", textContent: "text" }).ops[0].insert, "text");
    Quill.instance.handlers["text-change"]();
    const encoded = bodyOptions.value();
    assert.ok(encoded.startsWith("fansub-wiki-delta-v1:"));
    const roundTrip = JSON.parse(encoded.slice("fansub-wiki-delta-v1:".length)).ops.map(op =>
        typeof op.insert === "string" ? op.insert : op.insert.fansubWikiLink || "\r").join("").slice(0, -1);
    assert.equal(roundTrip, originalBody);
    bodyOptions.value(encoded);
    ko.bindingHandlers.fansubWikiBody.update(bodyElement, () => bodyOptions);
    assert.deepEqual(JSON.parse(JSON.stringify(Quill.instance.getContents().ops)),
        JSON.parse(encoded.slice("fansub-wiki-delta-v1:".length)).ops);
    Quill.instance.contents = { ops: [
        { insert: "Bold", attributes: { bold: true } }, { insert: "\n", attributes: { header: 2 } },
        { insert: { fansubWikiLink: token } }, { insert: "\n", attributes: { "code-block": "javascript" } }
    ] };
    Quill.instance.handlers["text-change"]();
    const formattedBody = bodyOptions.value();
    assert.equal(JSON.parse(formattedBody.slice("fansub-wiki-delta-v1:".length)).ops[0].attributes.bold, true);
    Quill.instance.handlers["selection-change"]({ index: 1, length: 2 });
    assert.equal(bodyEditor.insert(bodyElement, { id, title }), true);
    assert.equal(Quill.instance.change.ops[0].retain, 1);
    assert.equal(Quill.instance.change.ops[1].delete, 2);
    assert.equal(Quill.instance.change.ops[2].insert.fansubWikiLink, token);
    Quill.instance.inCodeBlock = true;
    assert.equal(bodyEditor.insert(bodyElement, { id, title }), false);
    Quill.instance.inCodeBlock = false;
    bodyOptions.enabled(false);
    ko.bindingHandlers.fansubWikiBody.update(bodyElement, () => bodyOptions);
    assert.equal(Quill.instance.enabled, false);
    assert.equal(Quill.instance.controls[0].disabled, true);
    const display = {};
    ko.bindingHandlers.fansubWikiDisplay.init(display);
    const viewer = Quill.instance;
    assert.equal(viewer.options.theme, "snow");
    ko.bindingHandlers.fansubWikiDisplay.update(display, () => formattedBody);
    assert.equal(viewer.contents.ops[0].attributes.bold, true);
    assert.equal(viewer.contents.ops[2].insert.fansubWikiLink, token);
    assert.equal(viewer.contents.ops[3].attributes["code-block"], "javascript");
    const unsafe = "fansub-wiki-delta-v1:" + JSON.stringify({ ops: [
        { insert: { image: "javascript:alert(1)" } }, { insert: "\n" }
    ] });
    ko.bindingHandlers.fansubWikiDisplay.update(display, () => unsafe);
    assert.equal(viewer.root.attributes.role, "alert");
    assert.equal(viewer.text, "fansub.wiki.invalidBody");
    const unsafeFormatting = "fansub-wiki-delta-v1:" + JSON.stringify({ ops: [
        { insert: "link", attributes: { link: "javascript:alert(1)" } }, { insert: "\n" }
    ] });
    ko.bindingHandlers.fansubWikiDisplay.update(display, () => unsafeFormatting);
    assert.equal(viewer.root.attributes.role, "alert");
    ko.bindingHandlers.fansubWikiDisplay.update(display, () => "fansub-wiki-delta-v1:{");
    assert.equal(viewer.root.attributes.role, "alert");
    ko.bindingHandlers.fansubWikiDisplay.update(display, () => formattedBody);
    assert.equal(viewer.root.attributes.role, undefined);
    bodyOptions.value(unsafe);
    ko.bindingHandlers.fansubWikiBody.update(bodyElement, () => bodyOptions);
    assert.equal(bodyOptions.invalid(), true);

    const page = { id, version: 4, lifecycleToken: 9, title: "Original", body: "abc", status: 0,
        intellectualPropertyId: null, workId: null, coreArticleUrl: null, isDeleted: false };
    const collection = { items: [page], page: 1, pageCount: 1 };
    let current = page;
    let pending;
    let failRefresh = false;
    const api = {
        ...model,
        manage: () => pending ? new Promise(resolve => { pending.resolve = resolve; })
            : Promise.resolve({ ok: true, data: { items: collection } }),
        getDraft: () => Promise.resolve(failRefresh ? { ok: false, status: 500 } : { ok: true, data: current }),
        list: () => Promise.resolve({ ok: true, data: { items: collection } }),
        update: (pageId, body) => {
            calls.push(["update", pageId, body]);
            current = { ...page, version: 5, title: body.title, body: body.body };
            return Promise.resolve({ ok: true, data: { id: pageId, version: 5 } });
        },
        publish: (pageId, version) => {
            calls.push(["publish", pageId, version]);
            return Promise.resolve({ ok: true, data: { id: pageId, version: version + 1 } });
        },
        remove: (pageId, action, version, lifecycleToken) => {
            calls.push(["lifecycle", pageId, action, version, lifecycleToken]);
            return Promise.resolve({ ok: false, status: 409 });
        }
    };
    const session = { generation: ko.observable(1), grants: ko.observable([]), hasGrant: () => true };
    const locale = { current: ko.observable(null) };
    const input = {
        selectionStart: 1, selectionEnd: 2,
        focus: () => {}, setSelectionRange: () => {}
    };
    let linkInCodeBlock = false;
    const deps = {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale, "modules/fansub/models/wiki": api,
        "modules/fansub/components/wikibody": {
            insert: (element, selected) => {
                assert.equal(element, input);
                if (linkInCodeBlock) { return false; }
                const text = view.body();
                view.body(text.slice(0, input.selectionStart) + model.link(selected) + text.slice(input.selectionEnd));
            }
        },
        "text!modules/fansub/components/wikieditor.html": ""
    };
    const editor = moduleOf("components/wikieditor.js", deps, { window: { confirm: () => true } });
    const view = editor.viewModel.createViewModel(null, { element: { querySelector: () => input } });
    await settled();
    await view.select(page);
    assert.equal(view.blocked(), false, view.error());
    await view.findLinks(1);
    view.insertLink({ id, title });
    assert.equal(view.body(), "a" + token + "c");
    linkInCodeBlock = true;
    view.insertLink({ id, title });
    assert.equal(view.error(), "fansub.wiki.linkInCodeBlock");
    assert.equal(view.body(), "a" + token + "c");
    linkInCodeBlock = false;
    const linkedBody = view.body();
    view.body("x".repeat(100001));
    await view.save();
    assert.equal(view.error(), "fansub.wiki.bodyTooLong");
    assert.equal(calls.filter(call => call[0] === "update").length, 0);
    view.body(linkedBody);
    await view.publish();
    assert.equal(calls.filter(call => call[0] === "publish").length, 0);
    await view.save();
    assert.equal(calls.find(call => call[0] === "update")[2].expectedVersion, 4);
    assert.equal(view.selected().version, 5);
    assert.equal(view.dirty(), false);
    await view.publish();
    assert.equal(calls.find(call => call[0] === "publish")[2], 5);
    await view.lifecycle("delete");
    assert.deepEqual(calls.find(call => call[0] === "lifecycle").slice(3), [5, 9]);
    assert.equal(view.error(), "fansub.wiki.conflict");
    assert.equal(view.selected(), null);
    failRefresh = true;
    await view.save();
    assert.equal(view.blocked(), true);
    assert.equal(view.error(), "fansub.wiki.refreshFailed");
    pending = {};
    locale.current("hu-HU");
    assert.equal(view.selected(), null);
    assert.equal(view.body(), "");
    view.dispose();
    pending.resolve({ ok: true, data: { items: collection } });
    await settled();
    assert.equal(view.pages().items.length, 0);

    pending = null;
    failRefresh = false;
    const propertyId = "11111111-1111-1111-1111-111111111111";
    const workId = "22222222-2222-2222-2222-222222222222";
    const property = { id: propertyId, name: "Series" };
    const work = { id: workId, name: "Manga", intellectualPropertyId: propertyId, intellectualPropertyName: "Series" };
    current = { ...page, intellectualPropertyId: propertyId, workId };
    api.property = () => Promise.resolve({ ok: true, data: property });
    api.work = () => Promise.resolve({ ok: true, data: work });
    api.properties = (pageNumber, term) => {
        calls.push(["properties", pageNumber, term]);
        return Promise.resolve({ ok: true, data: { items: { items: [property], page: pageNumber, pageCount: 2 } } });
    };
    api.works = (pageNumber, term, parent) => {
        calls.push(["works", pageNumber, term, parent]);
        return Promise.resolve({ ok: true, data: { items: { items: [work], page: pageNumber, pageCount: 2 } } });
    };
    const linked = editor.viewModel.createViewModel(null, { element: { querySelector: () => input } });
    await settled();
    await linked.select(page);
    assert.equal(linked.propertyChoice().name, "Series");
    assert.equal(linked.workChoice().name, "Manga");
    assert.equal(linked.dirty(), false);
    linked.propertySearch("Series");
    await linked.findProperties(1, true);
    linked.propertySearch("changed");
    await linked.findProperties(2, false);
    assert.deepEqual(calls.filter(call => call[0] === "properties").at(-1), ["properties", 2, "Series"]);
    linked.workSearch("Manga");
    await linked.findWorks(1, true);
    assert.deepEqual(calls.filter(call => call[0] === "works").at(-1), ["works", 1, "Manga", propertyId]);
    linked.chooseWork({ ...work, intellectualPropertyId: id });
    assert.equal(linked.error(), "fansub.wiki.referenceMismatch");
    assert.equal(linked.workId(), workId);
    linked.chooseProperty({ id, name: "Other" });
    assert.equal(linked.workId(), "");
    assert.equal(linked.propertyId(), id);
    linked.removeProperty();
    assert.equal(linked.propertyId(), "");
    linked.chooseWork(work);
    assert.equal(linked.workId(), workId);
    linked.removeWork();
    assert.equal(linked.workId(), "");
    linked.propertyId(id.toUpperCase());
    linked.chooseWork({ ...work, intellectualPropertyId: id });
    assert.equal(linked.workId(), workId);
    linked.chooseProperty({ id, name: "Same series" });
    assert.equal(linked.workId(), workId);
    current = { ...page, intellectualPropertyId: id, workId: id };
    api.property = () => Promise.resolve({ ok: true, data: { id, name: "Series" } });
    api.work = () => Promise.resolve({ ok: true, data: { ...work, id, intellectualPropertyId: id } });
    await linked.select(page);
    linked.propertyId(id.toUpperCase());
    linked.workId(id.toUpperCase());
    assert.equal(linked.dirty(), false);
    current = { ...page, intellectualPropertyId: propertyId, workId };
    api.property = () => Promise.resolve({ ok: false, status: 404 });
    await linked.select(page);
    assert.equal(linked.propertyId(), propertyId);
    assert.equal(linked.propertyChoice(), null);
    assert.equal(linked.error(), "fansub.wiki.referenceUnavailable");
    linked.dispose();

    const requests = [];
    api.get = () => new Promise(resolve => requests.push(resolve));
    const readerDeps = {
        ...deps,
        "text!modules/fansub/components/wiki.html": ""
    };
    const reader = moduleOf("components/wiki.js", readerDeps);
    const readerView = new reader.viewModel({ id });
    locale.current("en-US");
    requests[1]({ ok: false, status: 404 });
    await settled();
    assert.equal(readerView.error(), "fansub.wiki.unavailable");
    requests[0]({ ok: true, data: page });
    await settled();
    assert.equal(readerView.page(), null);
    readerView.page({ ...page, coreArticleUrl: "javascript:alert(1)" });
    assert.equal(readerView.articleHref(), null);
    readerView.page({ ...page, coreArticleUrl: "#/articles/" + id });
    assert.equal(readerView.articleHref(), "#/articles/" + id);
    readerView.dispose();

    for (const name of ["wiki", "wikieditor"]) {
        const markup = fs.readFileSync(path.join(root, "components", name + ".html"), "utf8");
        const script = fs.readFileSync(path.join(root, "components", name + ".js"), "utf8");
        const locales = ["en-US", "hu-HU"].map(lang =>
            JSON.parse(fs.readFileSync(path.join(root, "locales", lang + ".json"), "utf8")).messages);
        for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
            assert.doesNotThrow(() => new Function("$context", "$data",
                "with($context){with($data || {}){return ({" + match[1] + "});}}"), name + ": " + match[1]);
        }
        for (const match of (markup + script).matchAll(/['"](fansub\.wiki\.[^'"]+)['"]/g)) {
            for (const translations of locales) {
                assert.ok(translations[match[1]], name + ": missing translation " + match[1]);
            }
        }
    }
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
