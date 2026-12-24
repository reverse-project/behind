const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const frontend = process.argv[2];

function observable(initial) {
    let value = initial;
    function result(next) {
        if (arguments.length) {
            value = next;
            return result;
        }
        return value;
    }
    return result;
}

function loadViewModel(dependencies) {
    let exported;
    const define = (names, factory) => {
        exported = factory(...names.map(name => dependencies[name]));
    };
    vm.runInNewContext(
        fs.readFileSync(path.join(frontend, "modules/fansub/viewmodels/reader.js"), "utf8"),
        { define, Promise, createImageBitmap: dependencies.createImageBitmap, document: dependencies.document },
        { filename: "modules/fansub/viewmodels/reader.js" });
    return exported;
}

async function main() {
    let layout;
    vm.runInNewContext(
        fs.readFileSync(path.join(frontend, "modules/fansub/models/pagelayout.js"), "utf8"),
        { define: (_, factory) => { layout = factory(); }, Promise });
    const landscape = new Set();
    const failed = new Set();
    const imageRequests = [];
    let closed = 0;
    const pages = Array.from({ length: 5 }, (_, index) => ({
        position: index + 1,
        fileName: "page-" + (index + 1) + ".jpg",
        imageUrl: "/page/" + (index + 1)
    }));
    const saved = [];
    const scrolls = [];
    const values = observable({ "fansub.reader.mode": "spread" });
    const disposalCallbacks = new WeakMap();
    function makeReaderRoot() {
        const stage = {
            isConnected: true,
            scrolls: [],
            scrollIntoView: options => {
                stage.scrolls.push(options);
                scrolls.push(options);
            }
        };
        return {
            isConnected: true,
            stage,
            focus: () => {},
            querySelector: selector => selector === ".fansub-reader__stage" ? stage : null,
            contains: element => element === stage
        };
    }
    let activeReaderRoot = makeReaderRoot();
    function disposeNode(node) {
        (disposalCallbacks.get(node) || []).forEach(callback => callback());
    }
    const dependencies = {
        document: {
            querySelector: selector => selector === ".fansub-reader" ? activeReaderRoot : null
        },
        ko: {
            observable,
            pureComputed: getter => getter,
            utils: {
                domNodeDisposal: {
                    addDisposeCallback: (node, callback) => {
                        const callbacks = disposalCallbacks.get(node) || [];
                        callbacks.push(callback);
                        disposalCallbacks.set(node, callbacks);
                    }
                }
            }
        },
        "models/i18n": { t: (key, args) => key + (args ? args.join(",") : "") },
        "models/session": { isSignedIn: observable(true), generation: observable(1), grants: observable(["read"]) },
        "models/contentlocale": { current: observable("en-US") },
        "models/usersettings": {
            values,
            load: () => Promise.resolve({ ok: true }),
            save: (key, value) => {
                saved.push([key, value]);
                return Promise.resolve({ ok: true });
            }
        },
        createImageBitmap: url => failed.has(url)
            ? Promise.reject(new Error("invalid image"))
            : Promise.resolve({ width: landscape.has(url) ? 1600 : 800, height: 1200, close: () => { closed++; } }),
        "modules/fansub/models/editorio": { image: url => {
            imageRequests.push(url);
            return Promise.resolve({ ok: true, data: url });
        } },
        "modules/fansub/models/pagelayout": layout,
        "modules/fansub/models/reader": {
            get: () => Promise.resolve({ pages, intellectualPropertyId: "ip", workId: "work", workUnitId: "unit" })
        },
        "modules/fansub/models/catalog": {
            get: () => Promise.resolve({ works: [{
                id: "work", units: [{ id: "unit" }],
                groups: [{ id: "volume", units: [{ id: "unit" }] }]
            }] })
        }
    };
    const ReaderViewModel = loadViewModel(dependencies);
    const viewModel = new ReaderViewModel({ params: { releaseId: "release-id" } });

    await viewModel.activate();
    assert.equal(viewModel.groupId(), "volume");
    assert.equal(viewModel.groupLinksError(), "");
    assert.equal(viewModel.mode(), "spread");
    assert.equal(viewModel.preferenceReady(), true);
    assert.equal(viewModel.showBlankLeft(), false);
    assert.equal(viewModel.rightPage().position, 1);
    assert.equal(viewModel.leftPage(), null);
    await viewModel.previous();
    assert.equal(scrolls.length, 0);

    await viewModel.next();
    assert.equal(scrolls.length, 1);
    assert.equal(scrolls[0].block, "start");
    assert.equal(scrolls[0].behavior, "instant");
    assert.equal(viewModel.leftPage().position, 2);
    assert.equal(viewModel.rightPage().position, 3);
    viewModel.onPageImageLoad("/page/2");
    assert.equal(scrolls.length, 2);
    viewModel.cancelPendingScroll();
    viewModel.onPageImageLoad("/page/3");
    assert.equal(scrolls.length, 2);
    assert.deepEqual(imageRequests.slice(0, 2), ["/page/2", "/page/3"]);
    assert.equal(closed, 2);
    await viewModel.toggleFitScreen();
    assert.equal(viewModel.fitScreen(), true);
    assert.deepEqual(saved, [["fansub.reader.fit", "screen"]]);
    await viewModel.next();
    assert.equal(viewModel.fitScreen(), true);
    assert.equal(viewModel.leftPage().position, 4);
    assert.equal(viewModel.rightPage().position, 5);
    await viewModel.previous();
    assert.equal(viewModel.pageStartIndex(), 1);

    const beforeModeChange = scrolls.length;
    await viewModel.setMode("single");
    assert.equal(scrolls.length, beforeModeChange);
    viewModel.onPageImageLoad("/page/2");
    assert.equal(scrolls.length, beforeModeChange);
    assert.equal(viewModel.rightPage().position, 2);
    assert.deepEqual(saved, [["fansub.reader.fit", "screen"], ["fansub.reader.mode", "single"]]);
    assert.equal(viewModel.fitScreen(), true);

    values({ "fansub.reader.mode": "spread", "fansub.reader.fit": "screen" });
    const restored = new ReaderViewModel({ params: { releaseId: "restored" } });
    await restored.activate();
    assert.equal(restored.fitScreen(), true);
    await restored.toggleFitScreen();
    assert.equal(restored.fitScreen(), false);
    assert.deepEqual(saved[saved.length - 1], ["fansub.reader.fit", "width"]);
    values({ "fansub.reader.mode": "spread" });

    let prevented = 0;
    const beforeKeyboard = scrolls.length;
    viewModel.onKeyDown(null, { key: "ArrowRight", preventDefault: () => prevented++ });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(viewModel.pageStartIndex(), 2);
    assert.equal(scrolls.length, beforeKeyboard + 1);
    viewModel.onTouchStart(null, { changedTouches: [{ clientX: 120, clientY: 40 }] });
    viewModel.onTouchEnd(null, { changedTouches: [{ clientX: 30, clientY: 42 }] });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(viewModel.pageStartIndex(), 3);
    assert.equal(scrolls.length, beforeKeyboard + 2);
    viewModel.onTouchStart(null, { changedTouches: [{ clientX: 20, clientY: 20 }] });
    viewModel.onPageImageLoad("/page/4");
    assert.equal(scrolls.length, beforeKeyboard + 2);
    viewModel.onKeyDown(null, { key: "ArrowLeft", preventDefault: () => prevented++ });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(viewModel.pageStartIndex(), 2);
    assert.equal(prevented, 2);

    landscape.add("/page/3");
    const mixed = new ReaderViewModel({ params: { releaseId: "mixed" } });
    await mixed.activate();
    await mixed.next();
    assert.equal(mixed.rightPage().position, 2);
    assert.equal(mixed.leftPage(), null, "a portrait must not be paired with a landscape image");
    await mixed.next();
    assert.equal(mixed.rightPage().position, 3);
    assert.equal(mixed.leftPage(), null, "a landscape image is a complete spread");
    await mixed.next();
    assert.equal(mixed.leftPage().position, 4);
    assert.equal(mixed.rightPage().position, 5);
    await mixed.previous();
    assert.equal(mixed.rightPage().position, 3);
    await mixed.previous();
    assert.equal(mixed.rightPage().position, 2);
    await mixed.next();
    assert.equal(mixed.rightPage().position, 3);

    const failing = new ReaderViewModel({ params: { releaseId: "failed" } });
    await failing.activate();
    failed.add("/page/2");
    const beforeFailure = scrolls.length;
    await failing.next();
    assert.equal(failing.pageStartIndex(), 0);
    assert.equal(failing.notice(), "fansub.reader.layoutError");
    assert.equal(scrolls.length, beforeFailure);
    failed.delete("/page/2");
    await failing.next();
    assert.equal(failing.pageStartIndex(), 1);

    const scoped = new ReaderViewModel({ params: { releaseId: "scope" } });
    await scoped.activate();
    await scoped.next();
    await scoped.previous();
    dependencies["models/session"].generation(2);
    await scoped.setMode("single");
    await scoped.setMode("spread");
    const countBefore = imageRequests.length;
    await scoped.next();
    assert.equal(imageRequests.length, countBefore + 2, "identity changes invalidate cached dimensions");

    const denied = new ReaderViewModel({ params: { releaseId: "denied" } });
    await denied.activate();
    const image = dependencies["modules/fansub/models/editorio"].image;
    dependencies["modules/fansub/models/editorio"].image = () => Promise.resolve({ ok: false, status: 403 });
    await denied.next();
    assert.equal(denied.pageStartIndex(), 0);
    assert.equal(denied.notice(), "fansub.reader.layoutError");
    dependencies["modules/fansub/models/editorio"].image = image;
    await denied.next();
    assert.equal(denied.pageStartIndex(), 1);

    const stale = new ReaderViewModel({ params: { releaseId: "stale" } });
    await stale.activate();
    const pendingImages = [];
    dependencies["modules/fansub/models/editorio"].image = url => new Promise(resolve => {
        pendingImages.push(() => resolve({ ok: true, data: url }));
    });
    const navigation = stale.next();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(pendingImages.length, 2);
    dependencies["models/contentlocale"].current("hu-HU");
    pendingImages.forEach(resolve => resolve());
    await navigation;
    assert.equal(stale.pageStartIndex(), 0);
    assert.equal(stale.notice(), "fansub.reader.layoutError");
    dependencies["modules/fansub/models/editorio"].image = image;
    await stale.next();
    assert.equal(stale.pageStartIndex(), 1);

    const ownedRoot = makeReaderRoot();
    activeReaderRoot = ownedRoot;
    const owned = new ReaderViewModel({ params: { releaseId: "owned-stage" } });
    await owned.activate();
    const ownerPendingImages = [];
    dependencies["modules/fansub/models/editorio"].image = url => new Promise(resolve => {
        ownerPendingImages.push(() => resolve({ ok: true, data: url }));
    });
    const ownedNavigation = owned.next();
    await new Promise(resolve => setImmediate(resolve));
    activeReaderRoot = makeReaderRoot();
    ownerPendingImages.forEach(resolve => resolve());
    await ownedNavigation;
    assert.equal(owned.pageStartIndex(), 1, "a completed pending layout applies its frame");
    assert.equal(ownedRoot.stage.scrolls.length, 1, "navigation scrolls only its own stage");
    assert.equal(activeReaderRoot.stage.scrolls.length, 0, "navigation does not scroll another reader's stage");

    const scrollCancelledRoot = makeReaderRoot();
    activeReaderRoot = scrollCancelledRoot;
    const scrollCancelled = new ReaderViewModel({ params: { releaseId: "scroll-cancelled" } });
    await scrollCancelled.activate();
    const scrollCancelPendingImages = [];
    dependencies["modules/fansub/models/editorio"].image = url => new Promise(resolve => {
        scrollCancelPendingImages.push(() => resolve({ ok: true, data: url }));
    });
    const scrollCancelledNavigation = scrollCancelled.next();
    await new Promise(resolve => setImmediate(resolve));
    scrollCancelled.cancelPendingScroll();
    scrollCancelPendingImages.forEach(resolve => resolve());
    await scrollCancelledNavigation;
    assert.equal(scrollCancelled.pageStartIndex(), 1, "cancelling scroll does not cancel the page layout");
    assert.equal(scrollCancelledRoot.stage.scrolls.length, 0, "a cancelled scroll does not move the stage");
    scrollCancelled.onPageImageLoad("/page/2");
    assert.equal(scrollCancelledRoot.stage.scrolls.length, 0, "cancelled navigation does not arm image-load scrolling");

    const removedRoot = makeReaderRoot();
    activeReaderRoot = removedRoot;
    const removedStage = new ReaderViewModel({ params: { releaseId: "removed-stage" } });
    await removedStage.activate();
    const removalPendingImages = [];
    dependencies["modules/fansub/models/editorio"].image = url => new Promise(resolve => {
        removalPendingImages.push(() => resolve({ ok: true, data: url }));
    });
    const removedNavigation = removedStage.next();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(removalPendingImages.length, 2);
    removedRoot.stage.isConnected = false;
    disposeNode(removedRoot.stage);
    await removedNavigation;
    assert.equal(removedStage.pageStartIndex(), 0, "removing the stage cancels pending layout");
    assert.equal(removedStage.layoutBusy(), false, "cancellation settles the layout state");
    removalPendingImages.forEach(resolve => resolve());
    dependencies["modules/fansub/models/editorio"].image = image;

    activeReaderRoot = null;
    const noStage = new ReaderViewModel({ params: { releaseId: "no-stage" } });
    await noStage.activate();
    assert.doesNotThrow(() => noStage.onPageImageLoad("/page/1"));
    activeReaderRoot = makeReaderRoot();

    dependencies["models/session"].isSignedIn(false);
    const guest = new ReaderViewModel({ params: { releaseId: "guest" } });
    await guest.activate();
    const saveCount = saved.length;
    await guest.toggleFitScreen();
    await guest.next();
    assert.equal(guest.fitScreen(), true);
    assert.equal(saved.length, saveCount);
    assert.equal(guest.notice(), "");
    dependencies["models/session"].isSignedIn(true);

    const save = dependencies["models/usersettings"].save;
    dependencies["models/usersettings"].save = () => Promise.reject(new Error("network"));
    const failedSave = new ReaderViewModel({ params: { releaseId: "failed-save" } });
    await failedSave.activate();
    await failedSave.toggleFitScreen();
    assert.equal(failedSave.fitScreen(), true);
    assert.equal(failedSave.notice(), "fansub.reader.preferenceSaveFailed");
    dependencies["models/usersettings"].save = save;

    const catalogGet = dependencies["modules/fansub/models/catalog"].get;
    dependencies["modules/fansub/models/catalog"].get = () => Promise.resolve({ works: [{
        id: "work", units: [{ id: "unit" }], groups: []
    }] });
    const ungrouped = new ReaderViewModel({ params: { releaseId: "ungrouped" } });
    await ungrouped.activate();
    assert.equal(ungrouped.groupId(), null);
    assert.equal(ungrouped.groupLinksError(), "");
    dependencies["modules/fansub/models/catalog"].get = () => Promise.reject(new Error("network"));
    const catalogFailed = new ReaderViewModel({ params: { releaseId: "catalog-failed" } });
    await catalogFailed.activate();
    assert.equal(catalogFailed.groupId(), null);
    assert.equal(catalogFailed.groupLinksError(), "fansub.catalogLinks.error");
    assert.ok(catalogFailed.release(), "a catalog failure must not prevent reading");
    let resolveCatalog;
    dependencies["modules/fansub/models/catalog"].get = () => new Promise(resolve => { resolveCatalog = resolve; });
    const staleCatalog = new ReaderViewModel({ params: { releaseId: "stale-catalog" } });
    const staleCatalogLoad = staleCatalog.activate();
    await new Promise(resolve => setImmediate(resolve));
    dependencies["models/contentlocale"].current("en-US");
    resolveCatalog({ works: [{ id: "work", units: [{ id: "unit" }], groups: [{ id: "hidden", units: [{ id: "unit" }] }] }] });
    await staleCatalogLoad;
    assert.equal(staleCatalog.groupId(), null);
    assert.equal(staleCatalog.groupLinksError(), "fansub.catalogLinks.error");
    dependencies["modules/fansub/models/catalog"].get = catalogGet;

    let readerModel;
    let pageResponse = { ok: false, status: 404 };
    let deliveryResponse = { ok: true, data: {
        release: { id: "release-id", version: 3 },
        items: [{ id: "file", name: "subtitles.srt" }]
    } };
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/models/reader.js"), "utf8"), {
        define: (_, factory) => { readerModel = factory({
            get: url => Promise.resolve(url.endsWith("/deliveries") ? deliveryResponse : pageResponse)
        }, { t: key => key }); }
    });
    const fileRelease = await readerModel.get("release-id");
    assert.equal(fileRelease.pages.length, 0);
    assert.equal(fileRelease.deliveries[0].name, "subtitles.srt");
    pageResponse = { ok: true, data: { version: 2, pages: [] } };
    await assert.rejects(readerModel.get("release-id"), /common.error.generic/);
    pageResponse = { ok: false, status: 404 };
    deliveryResponse = { ok: true, data: { release: { version: 3 }, items: [] } };
    await assert.rejects(readerModel.get("release-id"), /fansub.reader.notFound/);

    const ko = require(path.resolve(frontend, "../../../Core/Behind.Core.WebApi/Frontend/libraries/knockout.min.js"));
    let downloadResult = { ok: false, status: 403 };
    let clicked = 0;
    let removed = 0;
    let revoked = 0;
    const session = { generation: ko.observable(1), grants: ko.observable([]) };
    const locale = { current: ko.observable("en-US") };
    let deliveryComponent;
    const componentDeps = {
        ko, "models/i18n": { t: key => key }, "models/session": session,
        "models/contentlocale": locale,
        "modules/fansub/models/editorio": { download: () => Promise.resolve(downloadResult) },
        "text!modules/fansub/components/deliverylist.html": ""
    };
    vm.runInNewContext(fs.readFileSync(path.join(frontend, "modules/fansub/components/deliverylist.js"), "utf8"), {
        define: (names, factory) => { deliveryComponent = factory(...names.map(name => componentDeps[name])); },
        URL: { createObjectURL: () => "blob:test", revokeObjectURL: () => { revoked++; } },
        document: { createElement: () => ({ click: () => { clicked++; }, remove: () => { removed++; } }),
            body: { appendChild: () => {} } },
        setTimeout: callback => callback(),
        Promise
    });
    const deliveries = new deliveryComponent.viewModel({ items: ko.observableArray([]) });
    assert.equal(deliveries.validLink({ kind: 1, address: "https://example.org/file" }), true);
    assert.equal(deliveries.validLink({ kind: 2, address: "magnet:?xt=urn:btih:example" }), true);
    assert.equal(deliveries.validLink({ kind: 1, address: "javascript:alert(1)" }), false);
    await deliveries.download({ name: "file.srt", downloadUrl: "/fansub/file" });
    assert.equal(deliveries.error(), "fansub.delivery.downloadFailed");
    downloadResult = { ok: true, data: {} };
    await deliveries.download({ name: "file.srt", downloadUrl: "/fansub/file" });
    assert.equal(deliveries.error(), "");
    assert.equal(clicked, 1);
    assert.equal(removed, 1);
    assert.equal(revoked, 1);
    downloadResult = { ok: false, stale: true };
    await deliveries.download({ name: "file.srt", downloadUrl: "/fansub/file" });
    assert.equal(deliveries.error(), "");
    deliveries.dispose();

    const markup = fs.readFileSync(path.join(frontend, "modules/fansub/views/reader.html"), "utf8");
    const controller = fs.readFileSync(path.join(frontend, "modules/fansub/controllers/reader.js"), "utf8");
    assert.equal([...markup.matchAll(/<fansub-authenticated-image\b/g)].length, 2);
    assert.doesNotMatch(markup, /<img[^>]+src:\s*imageUrl/);
    assert.match(controller, /ko\.components\.register\("fansub-authenticated-image", authenticatedImage\)/);
    assert.match(markup, /'aria-pressed': fitScreen/);
    assert.match(markup, /fansub-reader__stage--fit/);
    assert.equal([...markup.matchAll(/onLoad: \$parent\.onPageImageLoad/g)].length, 2);
    assert.match(markup, /wheel: cancelPendingScroll, pointerdown: cancelPendingScroll/);
    assert.match(markup, /ownerKind: 'group', ownerId: groupId\(\)/);
    for (const locale of ["en-US", "hu-HU"]) {
        const messages = JSON.parse(fs.readFileSync(path.join(frontend, "modules/fansub/locales", locale + ".json"), "utf8")).messages;
        assert.ok(messages["fansub.reader.imageDenied"]);
        assert.ok(messages["fansub.reader.imageError"]);
    }
}

main().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
