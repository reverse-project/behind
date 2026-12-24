define(["ko", "models/i18n", "models/session", "modules/fansub/models/editor",
    "modules/fansub/models/pagelayout", "text!modules/fansub/components/draftpreview.html"],
function (ko, i18n, session, editor, pageLayout, template) {
    function DraftPreview(params) {
        var self = this, request = 0, layoutGeneration = 0, cacheGeneration = 0, disposed = false;
        var images = new Map(), dimensions = new Map();
        var back = [], forward = [], scope = "";
        self.mode = ko.observable("single");
        self.frame = ko.observable({ start: 0, count: 1 });
        self.images = ko.observableArray([]);
        self.loading = ko.observable(false);
        self.layoutBusy = ko.observable(false);
        self.error = ko.observable("");
        self.t = i18n.t;

        var pages = ko.pureComputed(function () { return ko.unwrap(params.pages) || []; });
        self.hasPages = ko.pureComputed(function () { return pages().length > 0; });
        self.hasPrevious = ko.pureComputed(function () { return self.frame().start > 0; });
        self.hasNext = ko.pureComputed(function () {
            return self.frame().start + self.frame().count < pages().length;
        });
        self.blankLeft = ko.pureComputed(function () { return false; });

        function imageData(page) {
            var cached = images.get(page.id);
            if (cached && (cached.expiresAt === null || cached.expiresAt > Date.now() + 3000)) {
                return cached.promise;
            }
            if (cached) {
                images.delete(page.id);
                dimensions.delete(page.id);
            }

            var ticket = cacheGeneration;
            var entry = { promise: null, expiresAt: null };
            entry.promise = editor.previewUrl(
                ko.unwrap(params.releaseId),
                ko.unwrap(params.releaseVersion),
                page.id).then(function (response) {
                if (disposed || ticket !== cacheGeneration) { throw new Error("Draft page request is stale."); }
                if (!response.ok || response.stale || !response.data
                    || typeof response.data.imageUrl !== "string"
                    || typeof response.data.expiresAt !== "string") {
                    throw new Error("Draft page preview URL could not be loaded.");
                }
                var url = new URL(response.data.imageUrl, window.location.origin);
                var expiresAt = Date.parse(response.data.expiresAt);
                if (url.origin !== window.location.origin
                    || !url.pathname.includes("/fansub/pages/draft-preview/")
                    || !Number.isFinite(expiresAt)
                    || expiresAt <= Date.now()) {
                    throw new Error("Draft page preview URL is invalid or expired.");
                }
                entry.expiresAt = expiresAt;
                return { url: url.href, expiresAt: expiresAt };
            }).catch(function (error) {
                if (images.get(page.id) === entry) { images.delete(page.id); }
                throw error;
            });
            images.set(page.id, entry);
            while (images.size > 3) {
                var oldest = images.keys().next().value;
                images.delete(oldest);
                dimensions.delete(oldest);
            }
            return entry.promise;
        }
        function landscape(page) {
            return imageData(page).then(function (preview) {
                var cached = dimensions.get(page.id);
                if (cached && cached.url === preview.url) { return cached.promise; }

                var entry = { url: preview.url, promise: null };
                entry.promise = new Promise(function (resolve, reject) {
                    var image = new Image();
                    image.onload = function () {
                        if (!image.naturalWidth || !image.naturalHeight) {
                            reject(new Error("Page dimensions are unavailable."));
                        } else {
                            resolve(image.naturalWidth > image.naturalHeight);
                        }
                    };
                    image.onerror = function () { reject(new Error("Draft page could not be loaded.")); };
                    image.src = preview.url;
                }).catch(function (error) {
                    if (dimensions.get(page.id) === entry) { dimensions.delete(page.id); }
                    throw error;
                });
                dimensions.set(page.id, entry);
                return entry.promise;
            });
        }
        function navigate(next) {
            if (self.layoutBusy() || !(next ? self.hasNext() : self.hasPrevious())) { return Promise.resolve(); }
            var old = self.frame(), source = next ? forward : back;
            var target = source.length ? Promise.resolve(source[source.length - 1])
                : next ? pageLayout.at(pages(), old.start + old.count, self.mode(), landscape)
                    : pageLayout.before(pages(), old.start, self.mode(), landscape);
            var ticket = ++layoutGeneration;
            self.layoutBusy(true); self.error("");
            return target.then(function (frame) {
                if (disposed || ticket !== layoutGeneration) { return; }
                if (source.length) { source.pop(); }
                (next ? back : forward).push(old);
                self.frame(frame);
            }).catch(function () {
                if (!disposed && ticket === layoutGeneration) { self.error(i18n.t("fansub.editor.previewError")); }
            }).finally(function () {
                if (!disposed && ticket === layoutGeneration) { self.layoutBusy(false); }
            });
        }
        self.previous = function () { return navigate(false); };
        self.next = function () { return navigate(true); };
        self.imageFailed = function (_, event) {
            if (self.images().some(function (image) { return image.url === event.target.src; })) {
                self.error(i18n.t("fansub.editor.previewError"));
            }
        };
        self.setMode = function (mode) {
            if (self.layoutBusy() || mode === self.mode() || mode !== "single" && mode !== "spread") {
                return Promise.resolve();
            }
            var ticket = ++layoutGeneration;
            self.layoutBusy(true); self.error("");
            var target = pages().length ? pageLayout.at(pages(), self.frame().start, mode, landscape)
                : Promise.resolve({ start: 0, count: 1 });
            return target.then(function (frame) {
                if (disposed || ticket !== layoutGeneration) { return; }
                back = []; forward = []; self.mode(mode); self.frame(frame);
            }).catch(function () {
                if (!disposed && ticket === layoutGeneration) { self.error(i18n.t("fansub.editor.previewError")); }
            }).finally(function () {
                if (!disposed && ticket === layoutGeneration) { self.layoutBusy(false); }
            });
        };

        function clear() {
            self.images([]);
        }
        function invalidate() {
            layoutGeneration++;
            cacheGeneration++;
            self.layoutBusy(false);
            back = []; forward = []; images.clear(); dimensions.clear();
        }
        function refresh() {
            var ticket = ++request;
            clear(); self.error("");
            var all = pages();
            var currentScope = JSON.stringify([ko.unwrap(params.releaseId), ko.unwrap(params.releaseVersion),
                session.generation(), all.map(function (page) { return [page.id, page.version]; })]);
            if (scope !== currentScope) {
                scope = currentScope; invalidate();
                if (self.frame().start !== 0 || self.frame().count !== 1) {
                    self.frame({ start: 0, count: 1 });
                    return;
                }
            }
            var current = self.frame();
            var selected = all.slice(current.start, current.start + current.count);
            if (!selected.length || !session.isSignedIn()) {
                self.loading(false);
                return;
            }
            self.loading(true);
            Promise.all(selected.map(function (page) {
                return imageData(page).then(function (preview) {
                    return { fileName: page.fileName, url: preview.url };
                });
            })).then(function (results) {
                if (disposed || ticket !== request) { return; }
                self.images(results);
            }).catch(function () {
                if (!disposed && ticket === request) { self.error(i18n.t("fansub.editor.previewError")); }
            }).finally(function () {
                if (!disposed && ticket === request) { self.loading(false); }
            });
        }

        var selection = ko.pureComputed(function () {
            return [ko.unwrap(params.releaseId), ko.unwrap(params.releaseVersion), pages(), self.frame()];
        });
        var selectionSubscription = selection.subscribe(refresh);
        var sessionSubscription = session.generation.subscribe(refresh);
        self.dispose = function () {
            disposed = true; request++; invalidate();
            selectionSubscription.dispose(); sessionSubscription.dispose(); selection.dispose(); pages.dispose();
            self.hasPages.dispose(); self.hasPrevious.dispose(); self.hasNext.dispose(); self.blankLeft.dispose();
            clear();
        };
        refresh();
    }

    return { viewModel: DraftPreview, template: template };
});
