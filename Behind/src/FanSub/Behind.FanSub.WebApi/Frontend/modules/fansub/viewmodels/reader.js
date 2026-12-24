define(["ko", "models/i18n", "models/session", "models/contentlocale", "models/usersettings",
    "modules/fansub/models/reader", "modules/fansub/models/pagelayout", "modules/fansub/models/editorio",
    "modules/fansub/models/catalog"],
function (ko, i18n, session, contentLocale, userSettings, reader, pageLayout, io, catalog) {
    var preferenceKey = "fansub.reader.mode";
    var fitPreferenceKey = "fansub.reader.fit";

    return function ReaderViewModel(context) {
        var self = this;
        var touchStart = null;
        var releaseId = context.params.releaseId;
        var measured = new Map();
        var measuredScope = "";
        var back = [], forward = [], layoutGeneration = 0;
        var activeLayout = null;
        var activationGeneration = 0;
        var pendingScrollPages = new Set();
        var scrollGeneration = 0;
        var readerElement = null;
        var stageElement = null;
        var disposed = false;

        self.loading = ko.observable(true);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.release = ko.observable(null);
        self.groupId = ko.observable(null);
        self.groupLinksError = ko.observable("");
        self.mode = ko.observable("single");
        self.fitScreen = ko.observable(false);
        self.pageStartIndex = ko.observable(0);
        self.pageCount = ko.observable(1);
        self.layoutBusy = ko.observable(false);
        self.preferenceReady = ko.observable(false);
        self.savingPreference = ko.observable(false);

        function invalidateLayout() {
            var layout = activeLayout;
            activeLayout = null;
            layoutGeneration++;
            self.cancelPendingScroll();
            self.layoutBusy(false);
            if (layout) {
                layout.cancel();
            }
        }
        function ownedStage() {
            if (disposed || !readerElement || readerElement.isConnected === false) {
                return null;
            }
            var stage = readerElement.querySelector(".fansub-reader__stage");
            if (!stage || stage.isConnected === false || !readerElement.contains(stage)) {
                return null;
            }
            if (stageElement !== stage) {
                stageElement = stage;
                ko.utils.domNodeDisposal.addDisposeCallback(stage, function () {
                    var ownsStage = stageElement === stage || activeLayout && activeLayout.stage === stage;
                    if (stageElement === stage) {
                        stageElement = null;
                    }
                    if (ownsStage) {
                        invalidateLayout();
                    }
                });
            }
            return stage;
        }
        function stageIsCurrent(stage) {
            if (disposed || !stage) {
                return false;
            }
            if (!readerElement) {
                return false;
            }
            return stageElement === stage && stage.isConnected !== false
                && readerElement.isConnected !== false && readerElement.contains(stage);
        }
        function beginLayout(stage) {
            var cancel;
            var cancelled = new Promise(function (resolve) { cancel = resolve; });
            var layout = { ticket: ++layoutGeneration, stage: stage, cancelled: cancelled, cancel: cancel };
            activeLayout = layout;
            return layout;
        }
        function waitForLayout(layout, result) {
            return Promise.race([Promise.resolve(result), layout.cancelled]).then(function (frame) {
                if (layout.ticket !== layoutGeneration || !stageIsCurrent(layout.stage)) {
                    return null;
                }
                return frame;
            });
        }

        var pages = ko.pureComputed(function () {
            var value = self.release();
            return value && Array.isArray(value.pages) ? value.pages : [];
        });

        self.hasPages = ko.pureComputed(function () {
            return pages().length > 0;
        });
        self.deliveries = ko.pureComputed(function () {
            var value = self.release();
            return value && Array.isArray(value.deliveries) ? value.deliveries : [];
        });
        self.hasPrevious = ko.pureComputed(function () {
            return self.pageStartIndex() > 0;
        });
        self.hasNext = ko.pureComputed(function () {
            var count = pages().length;
            var start = self.pageStartIndex();

            return start + self.pageCount() < count;
        });
        self.leftPage = ko.pureComputed(function () {
            if (self.pageCount() !== 2) {
                return null;
            }

            return pages()[self.pageStartIndex()] || null;
        });
        self.rightPage = ko.pureComputed(function () {
            var start = self.pageStartIndex();

            if (self.pageCount() !== 2) {
                return pages()[start] || null;
            }

            return pages()[start + 1] || null;
        });
        self.showBlankLeft = ko.pureComputed(function () {
            return false;
        });
        self.pageLabel = ko.pureComputed(function () {
            var start = self.pageStartIndex();
            var count = pages().length;

            if (self.pageCount() === 2) {
                return i18n.t("fansub.reader.pages", [start + 1, start + 2, count]);
            }

            return i18n.t("fansub.reader.page", [start + 1, count]);
        });

        function landscape(page) {
            if (!page || typeof page.imageUrl !== "string" || !page.imageUrl) {
                return Promise.reject(new Error("Missing page image URL."));
            }
            var scope = JSON.stringify([session.generation(), session.grants(), contentLocale.current()]);
            if (measuredScope !== scope) {
                measured.clear();
                measuredScope = scope;
            }
            if (!measured.has(page.imageUrl)) {
                var result = io.image(page.imageUrl).then(function (response) {
                    if (!response.ok || response.stale) {
                        throw new Error("Page image could not be loaded.");
                    }
                    return createImageBitmap(response.data);
                }).then(function (image) {
                    var width = image.width;
                    var height = image.height;
                    image.close();
                    if (scope !== JSON.stringify([session.generation(), session.grants(), contentLocale.current()])) {
                        throw new Error("Page image request is stale.");
                    }
                    if (!width || !height) {
                        throw new Error("Page dimensions are unavailable.");
                    }
                    return width > height;
                }).catch(function (error) {
                    if (measured.get(page.imageUrl) === result) {
                        measured.delete(page.imageUrl);
                    }
                    throw error;
                });
                measured.set(page.imageUrl, result);
            }
            return measured.get(page.imageUrl);
        }
        function currentFrame() { return { start: self.pageStartIndex(), count: self.pageCount() }; }
        function applyFrame(frame) { self.pageStartIndex(frame.start); self.pageCount(frame.count); }
        function scrollToStage(stage) {
            if (stageIsCurrent(stage)) {
                stage.scrollIntoView({ block: "start", inline: "nearest", behavior: "instant" });
            }
        }
        self.cancelPendingScroll = function () {
            scrollGeneration++;
            pendingScrollPages.clear();
            return true;
        };
        self.onPageImageLoad = function (imageUrl) {
            var stage = ownedStage();
            if (stage && pendingScrollPages.delete(imageUrl)) {
                scrollToStage(stage);
            }
        };
        function navigate(next) {
            if (self.layoutBusy() || !(next ? self.hasNext() : self.hasPrevious())) {
                return Promise.resolve();
            }
            var old = currentFrame();
            var source = next ? forward : back;
            var stage = ownedStage();
            var scrollTicket = scrollGeneration;
            var layout = beginLayout(stage);
            self.layoutBusy(true); self.notice("");
            var target = Promise.resolve().then(function () {
                if (layout.ticket !== layoutGeneration) {
                    return null;
                }
                return source.length ? Promise.resolve(source[source.length - 1])
                    : next ? pageLayout.at(pages(), old.start + old.count, self.mode(), landscape)
                        : pageLayout.before(pages(), old.start, self.mode(), landscape);
            });
            return waitForLayout(layout, target).then(function (frame) {
                if (!frame || layout.ticket !== layoutGeneration) {
                    return;
                }
                if (source.length) {
                    source.pop();
                }
                (next ? back : forward).push(old);
                if (scrollTicket === scrollGeneration) {
                    pendingScrollPages = new Set(pages().slice(frame.start, frame.start + frame.count)
                        .map(function (page) { return page.imageUrl; }));
                    scrollToStage(stage);
                }
                applyFrame(frame);
            }).catch(function () {
                if (layout.ticket === layoutGeneration) {
                    self.notice(i18n.t("fansub.reader.layoutError"));
                }
            }).finally(function () {
                if (activeLayout === layout) {
                    activeLayout = null;
                }
                if (layout.ticket === layoutGeneration) {
                    self.layoutBusy(false);
                }
            });
        }

        var loadPreference = function () {
            if (!session.isSignedIn()) {
                self.notice(i18n.t("fansub.reader.preferenceSignIn"));
                self.preferenceReady(true);
                return Promise.resolve();
            }

            return userSettings.load().then(function (result) {
                if (!result.ok) {
                    self.notice(i18n.t("fansub.reader.preferenceLoadFailed"));
                    return;
                }

                self.mode(userSettings.values()[preferenceKey] === "spread" ? "spread" : "single");
                self.fitScreen(userSettings.values()[fitPreferenceKey] === "screen");
            }).catch(function () {
                self.notice(i18n.t("fansub.reader.preferenceLoadFailed"));
            }).finally(function () {
                self.preferenceReady(true);
            });
        };

        self.setMode = function (mode) {
            if (!self.preferenceReady() || self.savingPreference() || self.layoutBusy() || mode !== "single" && mode !== "spread" || self.mode() === mode) {
                return Promise.resolve();
            }
            self.cancelPendingScroll();
            var stage = ownedStage();
            var layout = beginLayout(stage);
            self.layoutBusy(true); self.notice("");
            var frame = Promise.resolve().then(function () {
                if (layout.ticket !== layoutGeneration) {
                    return null;
                }
                return pages().length
                    ? pageLayout.at(pages(), self.pageStartIndex(), mode, landscape)
                    : { start: 0, count: 1 };
            });
            return waitForLayout(layout, frame).then(function (result) {
                if (!result || layout.ticket !== layoutGeneration) {
                    return;
                }
                self.mode(mode); applyFrame(result); back = []; forward = [];
                if (!session.isSignedIn()) {
                    self.notice(i18n.t("fansub.reader.preferenceSignIn"));
                    return;
                }
                self.savingPreference(true);
                return userSettings.save(preferenceKey, mode).then(function (saved) {
                    if (!saved.ok) {
                        self.notice(saved.message);
                    }
                }).catch(function () {
                    self.notice(i18n.t("fansub.reader.preferenceSaveFailed"));
                }).finally(function () { self.savingPreference(false); });
            }).catch(function () {
                if (layout.ticket === layoutGeneration) {
                    self.notice(i18n.t("fansub.reader.layoutError"));
                }
            }).finally(function () {
                if (activeLayout === layout) {
                    activeLayout = null;
                }
                if (layout.ticket === layoutGeneration) {
                    self.layoutBusy(false);
                }
            });
        };

        self.toggleFitScreen = function () {
            if (!self.preferenceReady() || self.savingPreference()) {
                return Promise.resolve();
            }

            self.cancelPendingScroll();
            var fit = !self.fitScreen();
            self.fitScreen(fit);
            self.notice("");
            if (!session.isSignedIn()) {
                self.notice(i18n.t("fansub.reader.preferenceSignIn"));
                return Promise.resolve();
            }

            self.savingPreference(true);
            return userSettings.save(fitPreferenceKey, fit ? "screen" : "width").then(function (saved) {
                if (!saved.ok) {
                    self.notice(saved.message || i18n.t("fansub.reader.preferenceSaveFailed"));
                }
            }).catch(function () {
                self.notice(i18n.t("fansub.reader.preferenceSaveFailed"));
            }).finally(function () { self.savingPreference(false); });
        };

        self.previous = function () {
            return navigate(false);
        };
        self.next = function () {
            return navigate(true);
        };
        self.onKeyDown = function (_, event) {
            self.cancelPendingScroll();
            if (event.key === "ArrowLeft") {
                self.previous();
                event.preventDefault();
            } else if (event.key === "ArrowRight") {
                self.next();
                event.preventDefault();
            }

            return true;
        };
        self.onTouchStart = function (_, event) {
            self.cancelPendingScroll();
            var touch = event.changedTouches && event.changedTouches[0];
            touchStart = touch ? { x: touch.clientX, y: touch.clientY } : null;
            return true;
        };
        self.onTouchEnd = function (_, event) {
            var touch = event.changedTouches && event.changedTouches[0];
            if (!touch || !touchStart) {
                touchStart = null;
                return true;
            }

            var deltaX = touch.clientX - touchStart.x;
            var deltaY = touch.clientY - touchStart.y;
            touchStart = null;

            if (Math.abs(deltaX) >= 60 && Math.abs(deltaX) > Math.abs(deltaY)) {
                if (deltaX < 0) {
                    self.next();
                } else {
                    self.previous();
                }
            }

            return true;
        };

        self.activate = function () {
            self.cancelPendingScroll();
            var ticket = ++activationGeneration;
            self.loading(true);
            self.error("");
            self.release(null);
            self.groupId(null);
            self.groupLinksError("");

            if (typeof document !== "undefined") {
                readerElement = document.querySelector(".fansub-reader");
                if (readerElement) {
                    readerElement.focus({ preventScroll: true });
                    ko.utils.domNodeDisposal.addDisposeCallback(readerElement, function () {
                        disposed = true;
                        activationGeneration++;
                        invalidateLayout();
                        stageElement = null;
                        readerElement = null;
                    });
                }
            }

            var releaseTask = reader.get(releaseId).then(function (value) {
                if (ticket !== activationGeneration) {
                    return;
                }
                self.release(value);
                var scope = JSON.stringify([session.generation(), session.grants(), contentLocale.current()]);
                return catalog.get(value.intellectualPropertyId).then(function (property) {
                    if (ticket !== activationGeneration) {
                        return;
                    }
                    if (scope !== JSON.stringify([session.generation(), session.grants(), contentLocale.current()])) {
                        throw new Error("Catalog request is stale.");
                    }
                    var work = property.works.find(function (item) {
                        return item.id === value.workId;
                    });
                    if (!work || !work.units.some(function (unit) { return unit.id === value.workUnitId; })) {
                        throw new Error("Reader chapter is unavailable in the catalog.");
                    }
                    var group = work.groups.find(function (item) {
                        return item.units.some(function (unit) { return unit.id === value.workUnitId; });
                    });
                    self.groupId(group ? group.id : null);
                }).catch(function () {
                    if (ticket === activationGeneration) {
                        self.groupLinksError(i18n.t("fansub.catalogLinks.error"));
                    }
                });
            }).catch(function (error) {
                if (ticket === activationGeneration) {
                    self.error(error.message || i18n.t("common.error.generic"));
                }
            }).finally(function () {
                if (ticket === activationGeneration) {
                    self.loading(false);
                }
            });

            return Promise.all([releaseTask, loadPreference()]);
        };
    };
});
