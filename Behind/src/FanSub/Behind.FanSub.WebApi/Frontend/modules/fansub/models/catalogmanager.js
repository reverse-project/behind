define(["ko", "models/i18n", "models/session", "models/contentlocale"],
function (ko, i18n, session, contentLocale) {
    return function CatalogManager(self, options) {
        var generation = 0;
        var disposed = false;
        var appliedSearch = "";
        var appliedLetter = "";
        var hasDescription = options.hasDescription !== false;
        var listVerified = false;
        var recentlySaved = null;
        var childGuards = [];
        function emptyPage() { return { items: [], page: 1, pageCount: 0, total: 0 }; }
        self.t = i18n.t;
        self.search = ko.observable("");
        self.letter = ko.observable("");
        self.formOpen = ko.observable(false);
        self.items = ko.observable(emptyPage());
        self.selected = ko.observable(null);
        self.name = ko.observable("");
        self.description = ko.observable("");
        self.busy = ko.observable(false);
        self.ready = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.canWrite = ko.pureComputed(function () { return session.hasGrant("FanSubCatalogManagement.Write"); });
        self.registerChildGuard = function (guard) {
            childGuards.push(guard);
            return function () {
                childGuards = childGuards.filter(function (candidate) { return candidate !== guard; });
            };
        };
        options.initialize(self);
        self.dirty = ko.pureComputed(function () {
            var selected = self.selected();
            return selected ? self.name() !== selected.name || (hasDescription && self.description() !== selected.description)
                    || !options.unchanged(self, selected)
                : !!self.name() || !!self.description() || !options.unchanged(self, null);
        });
        self.canProceed = ko.pureComputed(function () {
            var selected = self.selected();
            return !!selected && typeof selected.id === "string" && !!selected.id && listVerified
                && (self.items().items.indexOf(selected) !== -1 || selected === recentlySaved)
                && self.ready() && !self.busy() && self.canWrite() && !self.dirty();
        });
        function clearForm() {
            recentlySaved = null;
            self.formOpen(false);
            self.selected(null);
            self.name("");
            self.description("");
            options.clear(self);
        }
        function mayDiscard() {
            return childGuards.every(function (guard) { return guard(); })
                && (!self.dirty() || window.confirm(i18n.t("fansub.properties.confirmDiscard")));
        }
        function reset() {
            generation++;
            listVerified = false;
            self.busy(false);
            self.ready(false);
            self.items(emptyPage());
            self.error("");
            self.notice("");
            clearForm();
        }
        function failure(response) {
            return i18n.t(response.status === 409 ? response.data && response.data.reason === "version-conflict"
                ? "fansub.properties.conflict" : "fansub.properties.rejected"
                : response.status === 403 ? "fansub.properties.denied"
                    : response.status === 400 ? options.invalidMessage || "fansub.properties.invalid" : "fansub.properties.error");
        }
        function refresh(page, ticket, afterMutation) {
            return options.list(page, appliedSearch, appliedLetter).then(function (response) {
                if (disposed || ticket !== generation) { return; }
                if (response.stale) {
                    if (options.journey) {
                        listVerified = false;
                        self.ready(false);
                        self.error(i18n.t(afterMutation ? "fansub.properties.refreshFailed" : "fansub.properties.error"));
                    }
                    return;
                }
                if (!response.ok) {
                    self.ready(false);
                    self.items(emptyPage());
                    self.notice("");
                    self.error(afterMutation ? i18n.t("fansub.properties.refreshFailed") : failure(response));
                    return;
                }
                self.items(response.data.items);
                listVerified = true;
                self.ready(true);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.ready(false);
                    self.items(emptyPage());
                    self.notice("");
                    self.error(i18n.t(afterMutation ? "fansub.properties.refreshFailed" : "fansub.properties.error"));
                }
            });
        }
        function load(page) {
            var ticket = ++generation;
            listVerified = false;
            self.ready(false);
            self.items(emptyPage());
            clearForm();
            self.error("");
            self.notice("");
            var error = !self.canWrite() ? "fansub.properties.denied" : options.loadError();
            if (error) {
                self.busy(false);
                self.error(i18n.t(error));
                return Promise.resolve();
            }
            self.busy(true);
            return refresh(page, ticket, false).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        }
        self.findWith = function (apply) {
            if (self.busy() || !mayDiscard()) { return Promise.resolve(); }
            if (apply) { apply(); }
            appliedSearch = self.search().trim();
            return load(1);
        };
        self.find = function () { return self.findWith(); };
        self.go = function (page) {
            if (self.busy() || !mayDiscard()) { return Promise.resolve(); }
            return load(page);
        };
        self.chooseLetter = function (letter) {
            if (self.busy() || !mayDiscard()) { return Promise.resolve(); }
            appliedLetter = letter;
            self.letter(letter);
            return load(1);
        };
        self.canLeave = function () { return !self.busy() && mayDiscard(); };
        self.select = function (item) {
            if (self.busy() || !self.ready() || !mayDiscard()) { return; }
            recentlySaved = null;
            self.selected(item);
            self.formOpen(true);
            self.name(item.name);
            self.description(hasDescription ? item.description : "");
            options.select(self, item);
            self.error("");
            self.notice("");
        };
        self.newItem = function () {
            if (self.busy() || !mayDiscard()) { return; }
            clearForm();
            self.formOpen(true);
            self.error("");
            self.notice("");
        };
        function restoreSaved(saved, ticket, searchName, draft, previous) {
            if (!saved || typeof saved.id !== "string" || !saved.id
                || typeof saved.version !== "number" || !Number.isFinite(saved.version)) {
                self.notice(i18n.t("fansub.journey.savedNotVisible"));
                return Promise.resolve();
            }
            function match(page) {
                return page.items.find(function (item) {
                    return item.id === saved.id && typeof item.version === "number" && item.version >= saved.version;
                });
            }
            function choose(item) {
                self.selected(item);
                self.formOpen(true);
                self.name(item.name);
                self.description(hasDescription ? item.description : "");
                options.select(self, item);
            }
            var found = match(self.items());
            if (found) {
                choose(found);
                return Promise.resolve();
            }
            if (options.useSavedResult && draft
                && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(saved.id)
                && Number.isSafeInteger(saved.version) && saved.version > 0) {
                var savedItem = Object.assign({}, previous || {}, draft, { id: saved.id, version: saved.version });
                delete savedItem.expectedVersion;
                recentlySaved = savedItem;
                choose(savedItem);
                return Promise.resolve();
            }
            if (!options.searchable || typeof searchName !== "string" || !searchName.trim()
                || (self.items().page === 1 && appliedSearch === searchName && !appliedLetter)) {
                self.notice(i18n.t("fansub.journey.savedNotVisible"));
                return Promise.resolve();
            }
            function recoveryFailed() {
                listVerified = false;
                self.ready(false);
                self.items(emptyPage());
                self.error(i18n.t("fansub.properties.refreshFailed"));
                self.notice(i18n.t("fansub.journey.savedNotVisible"));
            }
            return Promise.resolve().then(function () {
                return options.list(1, searchName, "");
            }).then(function (response) {
                if (disposed || ticket !== generation) { return; }
                if (response.stale || !response.ok) {
                    recoveryFailed();
                    return;
                }
                var result = response.data.items;
                var item = match(result);
                appliedSearch = searchName;
                appliedLetter = "";
                self.letter("");
                self.search(searchName);
                self.items(result);
                if (item) {
                    choose(item);
                } else {
                    self.notice(i18n.t("fansub.journey.savedNotVisible"));
                }
            }).catch(function () {
                if (!disposed && ticket === generation) { recoveryFailed(); }
            });
        }
        self.runMutation = function (request, specificFailure, expectedId, searchName, draft, previous) {
            if (self.busy() || !self.ready() || !self.canWrite()
                || !childGuards.every(function (guard) { return guard(); })) { return Promise.resolve(); }
            var ticket = generation;
            self.busy(true);
            self.error("");
            self.notice("");
            var operation;
            try {
                operation = Promise.resolve(request());
            } catch (error) {
                operation = Promise.reject(error);
            }
            return operation
                .then(function (response) {
                    if (disposed || ticket !== generation) { return; }
                    if (response.stale) {
                        if (options.journey) {
                            listVerified = false;
                            self.ready(false);
                            self.error(i18n.t("fansub.properties.uncertain"));
                        }
                        return;
                    }
                    if (!response.ok) {
                        if (response.status === 409 || response.status === 403 || response.status === 404) {
                            listVerified = false;
                        }
                        if (response.status === 0 || response.status >= 500) {
                            self.ready(false);
                            self.error(i18n.t("fansub.properties.uncertain"));
                        } else {
                            var key = specificFailure && specificFailure(response);
                            self.error(key ? i18n.t(key) : failure(response));
                        }
                        return;
                    }
                    clearForm();
                    self.ready(false);
                    self.notice(i18n.t("fansub.properties.saved"));
                    return refresh(self.items().page, ticket, true).then(function () {
                        if (options.journey && !disposed && ticket === generation && self.ready()) {
                            return restoreSaved(expectedId && (!response.data || response.data.id !== expectedId)
                                ? null : response.data, ticket, searchName, draft, previous);
                        }
                    });
                }).catch(function () {
                    if (!disposed && ticket === generation) {
                        self.ready(false);
                        self.error(i18n.t("fansub.properties.uncertain"));
                    }
                }).finally(function () {
                    if (!disposed && ticket === generation) { self.busy(false); }
                });
        };
        self.save = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            var selected = self.selected();
            var draft = { name: self.name().trim() };
            if (hasDescription) { draft.description = self.description(); }
            if (!draft.name || draft.name.length > 200 || (hasDescription && draft.description.length > 8000) || !options.addFields(self, draft)) {
                self.error(i18n.t(options.invalidMessage || "fansub.properties.invalid"));
                return Promise.resolve();
            }
            if (selected) { draft.expectedVersion = selected.version; }
            return self.runMutation(function () {
                return selected ? options.update(selected.id, draft) : options.create(draft);
            }, null, selected && selected.id, draft.name, draft, selected);
        };
        var identity = session.generation.subscribe(reset);
        var grants = session.grants.subscribe(reset);
        var locale = contentLocale.current.subscribe(reset);
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose(); grants.dispose(); locale.dispose();
            self.canProceed.dispose(); self.dirty.dispose(); self.canWrite.dispose();
        };
        load(1);
    };
});
