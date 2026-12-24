const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];
const root = path.join(frontend, "modules/fansub");
const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));
let confirm = true;
let confirmCount = 0;
function moduleOf(file, dependencies, globals) {
    let result;
    vm.runInNewContext(fs.readFileSync(path.join(root, file), "utf8"), Object.assign({
        define: (names, factory) => { result = factory(...names.map(name => dependencies[name])); },
        Promise, encodeURIComponent, window: { confirm: () => { confirmCount++; return confirm; } }
    }, globals || {}));
    return result;
}
async function main() {
    const calls = [];
    const file = { name: "cover & #1.png", size: 12, type: "image/png" };
    const io = { upload: (url, body) => { calls.push(["io", url, body]); return Promise.resolve({ ok: true }); } };
    const http = { post: (url, body) => { calls.push(["http", url, body]); return Promise.resolve({ ok: true }); } };
    const api = moduleOf("models/propertymanager.js", {
        "models/http": http, "modules/fansub/models/editorio": io
    });
    await api.uploadHeaderImage("id /&", 4, file);
    assert.deepEqual(calls.shift(), ["io",
        "/fansub/manage/intellectual-properties/id%20%2F%26/header-image?expectedVersion=4&fileName=cover%20%26%20%231.png", file]);
    await api.uploadCoverImage("id /&", 5, file);
    assert.deepEqual(calls.shift(), ["io",
        "/fansub/manage/intellectual-properties/id%20%2F%26/cover-image?expectedVersion=5&fileName=cover%20%26%20%231.png", file]);
    await api.removeCoverImage("id /&", 6);
    assert.deepEqual(calls.shift(), ["http",
        "/fansub/manage/intellectual-properties/id%20%2F%26/cover-image/remove?expectedVersion=6", undefined]);

    const session = { generation: ko.observable(1), grants: ko.observable(["write"]),
        hasGrant: grant => grant === "FanSubCatalogManagement.Write" && session.grants().includes("write") };
    const locale = { current: ko.observable(null) };
    const item = {
        id: "ip/1", version: 4, name: "Original", description: "Description",
        isDeleted: false, lifecycleToken: 1, coverImageUrl: "/cover"
    };
    const other = {
        id: "ip2", version: 8, name: "Other", description: "Other description",
        isDeleted: false, lifecycleToken: 2
    };
    let items = [item, other];
    let result = { ok: true };
    let refreshFails = false;
    let pendingUpload = null;
    let uploadRejects = false;
    api.list = (page, search) => {
        calls.push(["list", page, search]);
        return Promise.resolve(refreshFails ? { ok: false, status: 500 } :
            { ok: true, data: { items: { items, page, pageCount: 3, total: items.length } } });
    };
    api.create = draft => { calls.push(["create", draft]); return Promise.resolve({ ok: true }); };
    api.update = (id, draft) => { calls.push(["update", id, draft]); return Promise.resolve({ ok: true }); };
    api.uploadHeaderImage = (id, version, body) => {
        calls.push(["upload", id, version, body]);
        if (uploadRejects) { return Promise.reject(new Error("network")); }
        return pendingUpload ? new Promise(resolve => { pendingUpload.resolve = resolve; }) : Promise.resolve(result);
    };
    api.uploadCoverImage = (id, version, body) => {
        calls.push(["coverUpload", id, version, body]);
        return Promise.resolve({ ok: true, data: { id: id, version: version } });
    };
    api.removeCoverImage = (id, version) => {
        calls.push(["coverRemove", id, version]);
        return Promise.resolve({ ok: true, data: { id: id, version: version } });
    };
    const i18n = { t: key => key };
    const common = moduleOf("models/catalogmanager.js", {
        ko, "models/i18n": i18n, "models/session": session, "models/contentlocale": locale
    });
    const Manager = moduleOf("components/propertymanager.js", {
        ko, "models/i18n": i18n,
        "modules/fansub/models/catalogmanager": common, "modules/fansub/models/propertymanager": api,
        "text!modules/fansub/components/propertymanager.html": ""
    }).viewModel;
    const manager = new Manager();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(manager.ready(), true);
    const uploads = () => calls.filter(call => call[0] === "upload");
    const mutations = () => calls.filter(call => call[0] === "create" || call[0] === "update");
    function choose(selectedFile = file) {
        const input = { files: selectedFile ? [selectedFile, { name: "ignored.png", size: 1 }] : [], value: "selected" };
        manager.selectFile(null, { target: input });
        assert.equal(input.value, "");
    }
    function chooseCover(selectedFile = file) {
        const input = { files: selectedFile ? [selectedFile, { name: "ignored.png", size: 1 }] : [], value: "selected" };
        manager.selectCoverFile(null, { target: input });
        assert.equal(input.value, "");
    }

    await manager.uploadHeaderImage();
    assert.equal(uploads().length, 0, "selection and file are required");
    manager.select(item);
    chooseCover();
    assert.equal(manager.coverFile(), file);
    const beforeCoverTextSave = mutations().length;
    await manager.save();
    assert.equal(mutations().length, beforeCoverTextSave, "a pending cover cannot be lost by saving text");
    assert.equal(manager.error(), "fansub.properties.imagePending");
    manager.name("Edited");
    await manager.uploadCoverImage();
    assert.equal(calls.filter(call => call[0] === "coverUpload").length, 0, "cover upload requires saved text");
    manager.name(item.name);
    await manager.uploadCoverImage();
    assert.deepEqual(calls.filter(call => call[0] === "coverUpload").at(-1), ["coverUpload", item.id, 4, file]);
    assert.equal(manager.coverFile(), null);
    const beforeCoverRemove = calls.filter(call => call[0] === "coverRemove").length;
    confirm = false;
    await manager.removeCoverImage();
    assert.equal(calls.filter(call => call[0] === "coverRemove").length, beforeCoverRemove, "cover removal requires confirmation");
    confirm = true;
    await manager.removeCoverImage();
    assert.deepEqual(calls.filter(call => call[0] === "coverRemove").at(-1), ["coverRemove", item.id, 4]);
    manager.select(item);
    session.grants([]);
    manager.ready(true);
    manager.selected(item);
    manager.name(item.name);
    manager.description(item.description);
    choose();
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, 0, "write grant is required even if form state is present");
    session.grants(["write"]);
    await manager.find();
    choose();
    assert.equal(manager.file(), null, "a file cannot be selected without a property");
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, 0, "a new property cannot receive an image");
    manager.select(item);
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, 0, "a file is required");
    choose();
    assert.equal(manager.file(), file, "only the first chosen file is stored");
    manager.clearFile();
    assert.ok(!manager.file());
    choose(null);
    assert.ok(!manager.file());
    choose({ name: "empty.png", size: 0, type: "image/png" });
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, 0, "an empty file cannot be uploaded");
    choose();
    manager.name("Edited");
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, 0, "text changes must be saved or discarded first");
    manager.name(item.name);
    manager.description("Edited");
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, 0);
    manager.description(item.description);

    confirm = false;
    const prompts = confirmCount;
    assert.equal(manager.canLeave(), false);
    manager.select(other);
    assert.equal(manager.selected(), item);
    manager.search("search");
    const beforeDiscardList = calls.filter(call => call[0] === "list").length;
    await manager.find();
    await manager.go(2);
    assert.equal(calls.filter(call => call[0] === "list").length, beforeDiscardList);
    assert.equal(manager.file(), file);
    assert.ok(confirmCount >= prompts + 4, "pending image prompts before leaving, selection, search and page changes");
    const beforeSave = mutations().length;
    await manager.save();
    assert.equal(mutations().length, beforeSave, "text save must not silently discard a pending image");
    assert.match(manager.error(), /^fansub\.properties\.image/);
    const imageErrors = new Set([manager.error()]);
    assert.equal(manager.file(), file);
    confirm = true;
    manager.select(other);
    assert.equal(manager.selected(), other);
    assert.ok(!manager.file());
    choose();
    await manager.find();
    assert.equal(manager.selected(), null);
    assert.ok(!manager.file(), "confirmed search discards the pending file");
    manager.select(other);
    choose();
    await manager.go(2);
    assert.equal(manager.selected(), null);
    assert.ok(!manager.file(), "confirmed page change discards the pending file");
    manager.select(item);

    choose();
    result = { ok: false, status: 409, data: { reason: "version-conflict" } };
    await manager.uploadHeaderImage();
    assert.deepEqual(uploads().at(-1), ["upload", item.id, 4, file]);
    assert.equal(manager.error(), "fansub.properties.conflict");
    assert.equal(manager.selected(), item);
    assert.equal(manager.file(), file);
    assert.equal(manager.name(), item.name);
    const statusErrors = [];
    for (const status of [413, 415]) {
        result = { ok: false, status };
        await manager.uploadHeaderImage();
        assert.match(manager.error(), /^fansub\.properties\.image/);
        imageErrors.add(manager.error());
        statusErrors.push(manager.error());
        assert.equal(manager.file(), file);
        assert.equal(manager.ready(), true);
    }
    assert.notEqual(statusErrors[0], statusErrors[1], "size and media type errors must be distinguished");

    result = { ok: false, status: 0 };
    await manager.uploadHeaderImage();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.uncertain");
    const uncertainCount = uploads().length;
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, uncertainCount, "uncertain outcome disables further uploads");
    await manager.find();
    manager.select(item);
    choose();
    result = { ok: false, status: 503 };
    await manager.uploadHeaderImage();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.uncertain");

    await manager.find();
    manager.select(item);
    choose();
    uploadRejects = true;
    await manager.uploadHeaderImage();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.uncertain");
    uploadRejects = false;

    await manager.find();
    await manager.go(2);
    manager.select(item);
    choose();
    result = { ok: true };
    refreshFails = true;
    await manager.uploadHeaderImage();
    assert.equal(manager.ready(), false);
    assert.equal(manager.error(), "fansub.properties.refreshFailed");
    assert.equal(manager.selected(), null);
    assert.ok(!manager.file());
    refreshFails = false;
    await manager.find();
    await manager.go(2);
    manager.select(item);
    choose();
    pendingUpload = {};
    const beforeBusyUpload = uploads().length;
    const uploading = manager.uploadHeaderImage();
    assert.equal(manager.busy(), true);
    assert.deepEqual(uploads().at(-1), ["upload", item.id, 4, file]);
    await manager.uploadHeaderImage();
    assert.equal(uploads().length, beforeBusyUpload + 1, "busy upload cannot be submitted twice");
    const updated = { ...item, version: 5 };
    items = [updated, other];
    pendingUpload.resolve({ ok: true });
    await uploading;
    pendingUpload = null;
    assert.deepEqual(calls.filter(call => call[0] === "list").at(-1), ["list", 2, "search"]);
    assert.equal(manager.ready(), true);
    assert.equal(manager.selected(), null);
    assert.ok(!manager.file());
    assert.equal(manager.items().items[0].version, 5);
    manager.select(updated);
    choose();
    result = { ok: true, stale: true };
    const beforeStaleList = calls.filter(call => call[0] === "list").length;
    await manager.uploadHeaderImage();
    assert.equal(manager.selected(), updated);
    assert.equal(manager.file(), file);
    assert.equal(calls.filter(call => call[0] === "list").length, beforeStaleList);

    result = { ok: true };
    for (const reset of [
        () => session.generation(2),
        () => session.grants([]),
        () => locale.current("hu-HU")
    ]) {
        if (!session.grants().length) { session.grants(["write"]); }
        await manager.find();
        manager.select(updated);
        choose();
        pendingUpload = {};
        const oldUpload = manager.uploadHeaderImage();
        const listCount = calls.filter(call => call[0] === "list").length;
        reset();
        assert.equal(manager.selected(), null);
        assert.ok(!manager.file());
        assert.equal(manager.ready(), false);
        pendingUpload.resolve({ ok: true });
        await oldUpload;
        assert.equal(manager.selected(), null);
        assert.ok(!manager.file());
        assert.equal(manager.ready(), false);
        assert.equal(calls.filter(call => call[0] === "list").length, listCount);
        pendingUpload = null;
    }
    assert.equal(uploads().at(-1)[2], 5, "a refreshed selection uses its newly observed version");
    manager.dispose();

    const imageRequests = [];
    const readers = [];
    const createdObjectUrls = [];
    const revokedObjectUrls = [];
    let objectUrlId = 0;
    class ImageReader {
        constructor() { readers.push(this); }
        readAsDataURL(blob) { this.blob = blob; }
        abort() { this.aborted = true; }
        succeed(result) { this.result = result; this.onload(); }
        fail() { this.onerror(); }
    }
    const authenticatedImage = moduleOf("components/authenticatedimage.js", {
        ko,
        "models/i18n": i18n,
        "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/editorio": {
            image: url => {
                imageRequests.push(url);
                if (url === "/denied") { return Promise.resolve({ ok: false, status: 403 }); }
                return Promise.resolve({ ok: true, data: "protected-image-blob" });
            }
        },
        "text!modules/fansub/components/authenticatedimage.html": ""
    }, {
        FileReader: ImageReader,
        URL: {
            createObjectURL: blob => {
                assert.equal(blob, "protected-image-blob");
                const url = "blob:image-" + (++objectUrlId);
                createdObjectUrls.push(url);
                return url;
            },
            revokeObjectURL: url => revokedObjectUrls.push(url)
        }
    });
    const protectedCoverPath = "/fansub/manage/intellectual-properties/ip/cover-images/cover";
    const source = ko.observable(protectedCoverPath);
    const alt = ko.observable("First title");
    const loadedImages = [];
    const protectedCover = new authenticatedImage.viewModel({
        src: source, alt, className: "img-thumbnail", width: 48, height: 64,
        onLoad: url => loadedImages.push(url)
    });
    alt("Updated title");
    assert.equal(ko.unwrap(protectedCover.alt), "Updated title");
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(imageRequests, [protectedCoverPath]);
    assert.equal(protectedCover.imageUrl(), "blob:image-1");
    protectedCover.imageLoaded(null, { currentTarget: { getAttribute: () => "blob:old" } });
    assert.deepEqual(loadedImages, []);
    protectedCover.imageLoaded(null, { currentTarget: { getAttribute: () => "blob:image-1" } });
    assert.deepEqual(loadedImages, [protectedCoverPath]);
    protectedCover.imageFailed();
    assert.equal(protectedCover.imageUrl(), "");
    assert.deepEqual(revokedObjectUrls, ["blob:image-1"]);
    assert.equal(readers[0].blob, "protected-image-blob");
    readers[0].succeed("data:image/png;base64,cover");
    assert.equal(protectedCover.imageUrl(), "data:image/png;base64,cover");
    assert.equal(protectedCover.error(), "");
    source("/new-cover");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(protectedCover.imageUrl(), "blob:image-2");
    source("/latest-cover");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(protectedCover.imageUrl(), "blob:image-3");
    assert.deepEqual(revokedObjectUrls, ["blob:image-1", "blob:image-2"]);
    protectedCover.imageFailed();
    assert.deepEqual(revokedObjectUrls, ["blob:image-1", "blob:image-2", "blob:image-3"]);
    assert.equal(readers[1].blob, "protected-image-blob");
    source("/final-cover");
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(readers[1].aborted, true);
    readers[1].succeed("data:image/png;base64,stale");
    assert.equal(protectedCover.imageUrl(), "blob:image-4");
    protectedCover.dispose();
    assert.equal(protectedCover.imageUrl(), "");
    protectedCover.imageLoaded(null, { currentTarget: { getAttribute: () => "" } });
    assert.deepEqual(loadedImages, [protectedCoverPath]);
    assert.deepEqual(revokedObjectUrls, ["blob:image-1", "blob:image-2", "blob:image-3", "blob:image-4"]);
    assert.deepEqual(createdObjectUrls, ["blob:image-1", "blob:image-2", "blob:image-3", "blob:image-4"]);

    locale.current(null);
    const localeImage = new authenticatedImage.viewModel({
        src: "/fansub/catalog/intellectual-properties/ip/header-images/image"
    });
    await new Promise(resolve => setImmediate(resolve));
    locale.current("hu-HU");
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(imageRequests.slice(-2), [
        "/fansub/catalog/intellectual-properties/ip/header-images/image",
        "/fansub/catalog/intellectual-properties/ip/header-images/image"
    ]);
    assert.equal(localeImage.imageUrl(), "blob:image-6");
    localeImage.dispose();
    assert.deepEqual(revokedObjectUrls.slice(-2), ["blob:image-5", "blob:image-6"]);

    const headerWidgetMarkup = fs.readFileSync(path.join(root, "components/headerwidget.html"), "utf8");
    const headerImageModel = moduleOf("components/headerwidget.js", {
        ko,
        "models/i18n": { t: key => key },
        "text!modules/fansub/components/headerwidget.html": headerWidgetMarkup
    });
    const headerWidget = new headerImageModel.viewModel({ items: [
        { imageUrl: "/protected-image" }, { title: "No image", href: "#/fansub/catalog/other" }
    ] });
    assert.equal(headerWidget.items().length, 2);
    assert.equal(headerWidget.items()[1].imageUrl, undefined);

    const deniedCover = new authenticatedImage.viewModel({
        src: "/denied"
    });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(deniedCover.error(), "fansub.covers.previewDenied");
    deniedCover.dispose();
    const deniedPage = new authenticatedImage.viewModel({
        src: "/denied", deniedKey: "fansub.reader.imageDenied", unavailableKey: "fansub.reader.imageError"
    });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(deniedPage.error(), "fansub.reader.imageDenied");
    deniedPage.imageFailed();
    assert.equal(deniedPage.error(), "fansub.reader.imageError");
    deniedPage.dispose();
    const propertyMarkup = fs.readFileSync(path.join(root, "components/propertymanager.html"), "utf8");
    const workMarkup = fs.readFileSync(path.join(root, "components/workmanager.html"), "utf8");
    const catalogLinksMarkup = fs.readFileSync(path.join(root, "components/cataloglinksmanager.html"), "utf8");
    const authenticatedImageScript = fs.readFileSync(path.join(root, "components/authenticatedimage.js"), "utf8");
    assert.match(propertyMarkup, /fansub-authenticated-image/);
    assert.match(workMarkup, /fansub-authenticated-image/);
    assert.match(headerWidgetMarkup, /<!-- ko if: \$data\.imageUrl -->/);
    assert.match(headerWidgetMarkup, /fansub-authenticated-image params="src: imageUrl/);
    assert.match(catalogLinksMarkup, /<!-- ko if: deleted\(\) && selected\(\) && canRestore\(\) -->[\s\S]*<!-- \/ko -->\s*<!-- \/ko -->\s*<\/fieldset>/);

    const registeredComponents = new Map();
    const componentRegistry = {
        isRegistered: name => registeredComponents.has(name),
        register: (name, component) => registeredComponents.set(name, component)
    };
    const headerComponent = { viewModel: function () {}, template: "header" };
    const imageComponent = { viewModel: function () {}, template: "image" };
    let widgetPath = "";
    const widgets = moduleOf("models/widgets.js", {
        ko: { components: componentRegistry },
        "models/http": {
            get: path => {
                widgetPath = path;
                return Promise.resolve({ ok: true, data: { items: [
                    { title: "Featured", href: "#/fansub/catalog/ip", imageUrl: "/fansub/header-image" }
                ] } });
            }
        },
        "models/i18n": i18n,
        "modules/fansub/components/headerwidget": headerComponent,
        "modules/fansub/components/authenticatedimage": imageComponent
    });
    const widgetData = await widgets.load();
    assert.equal(widgetPath, "/fansub/widgets/header");
    assert.equal(registeredComponents.get("fansub-header-widget"), headerComponent);
    assert.equal(registeredComponents.get("fansub-authenticated-image"), imageComponent);
    assert.equal(widgetData.component.name, "fansub-header-widget");
    assert.equal(widgetData.component.params.items[0].imageUrl, "/fansub/header-image");

    const markup = fs.readFileSync(path.join(root, "components/propertymanager.html"), "utf8");
    const script = fs.readFileSync(path.join(root, "components/propertymanager.js"), "utf8");
    assert.match(markup, /type=["']file["']/);
    for (const binding of ["selectFile", "clearFile", "uploadHeaderImage", "selectCoverFile", "clearCoverFile", "uploadCoverImage", "removeCoverImage"]) {
        assert.ok(markup.includes(binding), `missing ${binding} binding`);
    }
    for (const match of markup.matchAll(/data-bind="([^"]+)"/g)) {
        assert.doesNotThrow(() => new Function("$context", "$data", "with($context){with($data || {}){return ({" + match[1] + "});}}"));
    }
    const keys = new Set([...imageErrors].filter(key => key.startsWith("fansub.properties.image")));
    for (const match of (markup + script).matchAll(/['"](fansub\.properties\.image[^'"]+)['"]/g)) { keys.add(match[1]); }
    for (const match of (markup + script + authenticatedImageScript).matchAll(/['"](fansub\.covers\.[^'"]+)['"]/g)) { keys.add(match[1]); }
    assert.ok(keys.size >= 3, "image controls and errors must be localized");
    for (const language of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(root, "locales", language + ".json"), "utf8")).messages;
        for (const key of keys) { assert.ok(messages[key], `${language}: ${key}`); }
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });
