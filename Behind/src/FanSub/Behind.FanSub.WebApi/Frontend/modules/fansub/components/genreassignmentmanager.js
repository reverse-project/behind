define(["ko", "models/i18n", "models/session", "models/contentlocale",
    "modules/fansub/models/genreassignmentmanager", "modules/fansub/models/genremanager",
    "text!modules/fansub/components/genreassignmentmanager.html"],
function (ko, i18n, session, contentLocale, api, genres, template) {
    function GenreAssignmentManager(params) {
        var self = this;
        params = params || {};
        var propertyId = params.propertyId;
        var workId = params.workId;
        var workScoped = workId !== undefined && workId !== null && workId !== "";
        var ownerId = workScoped ? workId : propertyId;
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        var generation = 0;
        var disposed = false;
        var appliedSearch = "";
        var directFilter = { search: "", letter: "" };
        var effectiveFilter = { search: "", letter: "" };

        function emptyPage() {
            return { items: [], page: 1, pageCount: 0, total: 0 };
        }

        function isPage(value) {
            return value && Array.isArray(value.items);
        }

        function current(ticket) {
            return !disposed && ticket === generation;
        }

        function clearPages() {
            self.directItems(emptyPage());
            self.effectiveItems(emptyPage());
            self.choices(emptyPage());
            self.searched(false);
        }

        self.t = i18n.t;
        self.workScoped = workScoped;
        self.ownerId = ownerId || "";
        self.propertyName = params.propertyName || "";
        self.workName = params.workName || "";
        self.backUrl = workScoped
            ? "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId) + "/works"
                + (self.propertyName ? "?propertyName=" + encodeURIComponent(self.propertyName) : "")
            : "#/manage/fansub/intellectual-properties";
        self.directItems = ko.observable(emptyPage());
        self.effectiveItems = ko.observable(emptyPage());
        self.choices = ko.observable(emptyPage());
        self.search = ko.observable("");
        self.directSearch = ko.observable("");
        self.directLetter = ko.observable("");
        self.effectiveSearch = ko.observable("");
        self.effectiveLetter = ko.observable("");
        self.letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ#".split("");
        self.searched = ko.observable(false);
        self.showDeleted = ko.observable(false);
        self.busy = ko.observable(false);
        self.ready = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.canWrite = ko.pureComputed(function () {
            return session.hasGrant("FanSubCatalogManagement.Write");
        });
        self.canDelete = ko.pureComputed(function () {
            return session.hasGrant("FanSubCatalogManagement.Delete");
        });
        self.canRestore = ko.pureComputed(function () {
            return session.hasGrant("RawDatabase.Manage");
        });

        function resetState() {
            generation++;
            self.busy(false);
            self.ready(false);
            clearPages();
            self.search("");
            self.directSearch("");
            self.directLetter("");
            self.effectiveSearch("");
            self.effectiveLetter("");
            appliedSearch = "";
            directFilter = { search: "", letter: "" };
            effectiveFilter = { search: "", letter: "" };
            self.showDeleted(false);
            self.error("");
            self.notice("");
        }

        function resetAndLoad() {
            resetState();
            load(1, 1);
        }

        function deniedOrInvalid() {
            if (!self.canWrite()) {
                self.error(i18n.t("fansub.genreAssignments.denied"));
                return true;
            }
            if (!guid.test(propertyId || "") || (workScoped && !guid.test(workId || ""))) {
                self.error(i18n.t("fansub.genreAssignments.invalidOwner"));
                return true;
            }
            return false;
        }

        function handleStale(response, ticket) {
            if (!response.stale || !current(ticket)) {
                return false;
            }
            self.ready(false);
            clearPages();
            self.notice("");
            self.error(i18n.t("fansub.genreAssignments.loadFailed"));
            return true;
        }

        function handleForbidden(response) {
            if (!response || response.status !== 403) {
                return false;
            }
            self.ready(false);
            clearPages();
            self.notice("");
            self.error(i18n.t("fansub.genreAssignments.denied"));
            return true;
        }

        function directPage(response) {
            return response && response.data && response.data.items;
        }

        function effectivePage(response) {
            return response && response.data && response.data.genres;
        }

        function refreshAll(directPageNumber, effectivePageNumber, ticket, afterMutation) {
            var requests = [api.direct(propertyId, workScoped ? workId : null, directPageNumber,
                directFilter.search, directFilter.letter, self.showDeleted())];
            if (workScoped) {
                requests.push(api.effective(workId, effectivePageNumber, effectiveFilter.search, effectiveFilter.letter));
            }
            return Promise.all(requests).then(function (responses) {
                if (!current(ticket)) {
                    return false;
                }
                if (responses.some(function (response) { return response.stale; })) {
                    handleStale({ stale: true }, ticket);
                    return false;
                }
                var direct = directPage(responses[0]);
                var effective = workScoped ? effectivePage(responses[1]) : null;
                if (!responses[0].ok || !isPage(direct)
                    || (workScoped && (!responses[1].ok || !isPage(effective)))) {
                    self.ready(false);
                    clearPages();
                    self.notice("");
                    if (responses.some(handleForbidden)) {
                        return false;
                    }
                    self.error(i18n.t(afterMutation
                        ? "fansub.genreAssignments.refreshFailed"
                        : "fansub.genreAssignments.loadFailed"));
                    return false;
                }
                if (direct.items.some(function (item) {
                    return !item || item.isDeleted !== self.showDeleted()
                        || !Number.isSafeInteger(item.version) || item.version < 1
                        || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0;
                })) {
                    throw new Error("Invalid genre assignment management list response.");
                }
                self.directItems(direct);
                if (workScoped) {
                    self.effectiveItems(effective);
                }
                self.ready(true);
                return true;
            }).catch(function () {
                if (current(ticket)) {
                    self.ready(false);
                    clearPages();
                    self.notice("");
                    self.error(i18n.t(afterMutation
                        ? "fansub.genreAssignments.refreshFailed"
                        : "fansub.genreAssignments.loadFailed"));
                }
                return false;
            });
        }

        function load(directPageNumber, effectivePageNumber) {
            if (self.busy()) {
                return Promise.resolve();
            }
            var ticket = ++generation;
            self.ready(false);
            self.error("");
            self.notice("");
            if (deniedOrInvalid()) {
                self.busy(false);
                return Promise.resolve();
            }
            self.busy(true);
            return refreshAll(directPageNumber, effectivePageNumber, ticket, false).finally(function () {
                if (current(ticket)) {
                    self.busy(false);
                }
            });
        }

        self.reload = function () {
            if (self.busy()) {
                return Promise.resolve();
            }
            return load(self.directItems().page || 1, self.effectiveItems().page || 1);
        };

        self.goDirect = function (page, applyFilter) {
            if (self.busy()) {
                return Promise.resolve();
            }
            if (!self.canWrite()) {
                self.error(i18n.t("fansub.genreAssignments.denied"));
                return Promise.resolve();
            }
            if (!self.ready()) { return Promise.resolve(); }
            var ticket = ++generation;
            self.error("");
            self.notice("");
            self.busy(true);
            var filter = applyFilter ? { search: self.directSearch().trim(), letter: self.directLetter() } : directFilter;
            return api.direct(propertyId, workScoped ? workId : null, page, filter.search, filter.letter,
                self.showDeleted()).then(function (response) {
                if (!current(ticket) || handleStale(response, ticket)) {
                    return;
                }
                var result = directPage(response);
                if (!response.ok || !isPage(result)) {
                    if (!handleForbidden(response)) {
                        self.error(i18n.t("fansub.genreAssignments.loadFailed"));
                    }
                    return;
                }
                if (result.items.some(function (item) {
                    return !item || item.isDeleted !== self.showDeleted()
                        || !Number.isSafeInteger(item.version) || item.version < 1
                        || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0;
                })) {
                    throw new Error("Invalid genre assignment management list response.");
                }
                directFilter = filter;
                self.directItems(result);
            }).catch(function () {
                if (current(ticket)) {
                    self.error(i18n.t("fansub.genreAssignments.loadFailed"));
                }
            }).finally(function () {
                if (current(ticket)) {
                    self.busy(false);
                }
            });
        };

        self.toggleDeleted = function () {
            if (self.busy() || !self.canRestore()) {
                return Promise.resolve();
            }
            self.showDeleted(!self.showDeleted());
            return load(1, self.effectiveItems().page || 1);
        };

        self.lifecycle = function (item, action) {
            var isDelete = action === "delete";
            var isRestore = action === "restore";
            var isHardDelete = action === "hard/delete";
            var confirmationKey = isDelete
                ? "fansub.genreAssignments.confirmDelete"
                : isRestore
                    ? "fansub.genreAssignments.confirmRestore"
                    : isHardDelete
                        ? "fansub.genreAssignments.confirmHardDelete"
                        : null;
            if (!item || !confirmationKey || self.busy() || !self.ready()
                || !self.canWrite()
                || (isDelete && (!self.canDelete() || self.showDeleted() || item.isDeleted))
                || ((isRestore || isHardDelete) && (!self.canRestore() || !self.showDeleted() || !item.isDeleted))
                || !Number.isSafeInteger(item.version) || item.version < 1
                || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0
                || !window.confirm(i18n.t(confirmationKey))) {
                return Promise.resolve();
            }
            var ticket = ++generation;
            var page = self.directItems().page || 1;
            self.busy(true);
            self.error("");
            self.notice("");
            return api.lifecycle(workScoped ? workId : null, item.id, action, item.version, item.lifecycleToken)
                .then(function (response) {
                    if (!current(ticket) || handleStale(response, ticket)) {
                        return;
                    }
                    if (!response.ok) {
                        var message = response.status === 409
                            ? "fansub.genreAssignments.lifecycleConflict"
                            : response.status === 403
                                ? "fansub.genreAssignments.denied"
                                : response.status === 404
                                    ? "fansub.genreAssignments.lifecycleMissing"
                                    : response.status === 0 || response.status >= 500
                                        ? "fansub.genreAssignments.lifecycleUncertain"
                                        : "fansub.genreAssignments.lifecycleError";
                        self.error(i18n.t(message));
                        self.ready(false);
                        return refreshAll(page, self.effectiveItems().page || 1, ticket, true);
                    }
                    self.ready(false);
                    self.notice(i18n.t("fansub.genreAssignments.lifecycleSaved"));
                    return refreshAll(page, self.effectiveItems().page || 1, ticket, true);
                }).catch(function () {
                    if (current(ticket)) {
                        self.ready(false);
                        self.error(i18n.t("fansub.genreAssignments.lifecycleUncertain"));
                    }
                }).finally(function () {
                    if (current(ticket)) {
                        self.busy(false);
                    }
                });
        };

        self.goEffective = function (page, applyFilter) {
            if (self.busy() || !workScoped) {
                return Promise.resolve();
            }
            if (!self.canWrite()) {
                self.error(i18n.t("fansub.genreAssignments.denied"));
                return Promise.resolve();
            }
            if (!self.ready()) { return Promise.resolve(); }
            var ticket = ++generation;
            self.error("");
            self.notice("");
            self.busy(true);
            var filter = applyFilter ? { search: self.effectiveSearch().trim(), letter: self.effectiveLetter() } : effectiveFilter;
            return api.effective(workId, page, filter.search, filter.letter).then(function (response) {
                if (!current(ticket) || handleStale(response, ticket)) {
                    return;
                }
                var result = effectivePage(response);
                if (!response.ok || !isPage(result)) {
                    if (!handleForbidden(response)) {
                        self.error(i18n.t("fansub.genreAssignments.loadFailed"));
                    }
                    return;
                }
                effectiveFilter = filter;
                self.effectiveItems(result);
            }).catch(function () {
                if (current(ticket)) {
                    self.error(i18n.t("fansub.genreAssignments.loadFailed"));
                }
            }).finally(function () {
                if (current(ticket)) {
                    self.busy(false);
                }
            });
        };

        self.searchGenres = function (page, newSearch) {
            if (self.busy()) {
                return Promise.resolve();
            }
            if (!self.canWrite()) {
                self.error(i18n.t("fansub.genreAssignments.denied"));
                return Promise.resolve();
            }
            if (!self.ready()) { return Promise.resolve(); }
            if (newSearch) {
                appliedSearch = self.search().trim();
            }
            var ticket = ++generation;
            self.busy(true);
            self.choices(emptyPage());
            self.searched(false);
            self.error("");
            self.notice("");
            return genres.list(page, appliedSearch).then(function (response) {
                if (!current(ticket) || handleStale(response, ticket)) {
                    return;
                }
                if (!response.ok || !response.data || !isPage(response.data.items)) {
                    if (!handleForbidden(response)) {
                        self.error(i18n.t("fansub.genreAssignments.pickerFailed"));
                    }
                    return;
                }
                self.choices(response.data.items);
                self.searched(true);
            }).catch(function () {
                if (current(ticket)) {
                    self.error(i18n.t("fansub.genreAssignments.pickerFailed"));
                }
            }).finally(function () {
                if (current(ticket)) {
                    self.busy(false);
                }
            });
        };

        self.isAssigned = function (genre) {
            var id = String(genre.id || "").toLowerCase();
            return self.directItems().items.some(function (assignment) {
                return String(assignment.genreId || "").toLowerCase() === id;
            });
        };

        function conflictMessage(response) {
            var reason = String(response && response.data && response.data.reason || "").toLowerCase();
            if (reason.indexOf("duplicate") >= 0 || reason.indexOf("already assigned") >= 0) {
                return "fansub.genreAssignments.duplicate";
            }
            return "fansub.genreAssignments.conflict";
        }

        function mutationError(response) {
            if (response.status === 409) {
                return conflictMessage(response);
            }
            if (response.status === 403) {
                return "fansub.genreAssignments.denied";
            }
            if (response.status === 400) {
                return "fansub.genreAssignments.invalid";
            }
            if (response.status === 0 || response.status >= 500) {
                return "fansub.genreAssignments.uncertain";
            }
            return "fansub.genreAssignments.addFailed";
        }

        function requireReload(message) {
            self.ready(false);
            clearPages();
            self.notice("");
            self.error(i18n.t(message));
        }

        self.assign = function (genre) {
            if (self.busy()) {
                return Promise.resolve();
            }
            if (!self.canWrite()) {
                self.error(i18n.t("fansub.genreAssignments.denied"));
                return Promise.resolve();
            }
            if (!self.ready()) { return Promise.resolve(); }
            if (!genre || !guid.test(genre.id || "")) {
                self.error(i18n.t("fansub.genreAssignments.invalid"));
                return Promise.resolve();
            }
            if (self.isAssigned(genre)) {
                self.error(i18n.t("fansub.genreAssignments.duplicate"));
                return Promise.resolve();
            }

            var ticket = ++generation;
            self.busy(true);
            self.error("");
            self.notice("");
            return api.assign(propertyId, workScoped ? workId : null, genre.id).then(function (response) {
                if (!current(ticket) || handleStale(response, ticket)) {
                    return;
                }
                if (!response.ok) {
                    var message = mutationError(response);
                    if (response.status === 409) {
                        requireReload(message);
                        return;
                    }
                    if (handleForbidden(response)) {
                        return;
                    }
                    if (message === "fansub.genreAssignments.uncertain") {
                        requireReload(message);
                        return;
                    }
                    self.error(i18n.t(message));
                    return;
                }
                self.notice(i18n.t("fansub.genreAssignments.added"));
                return refreshAll(self.directItems().page || 1, self.effectiveItems().page || 1,
                    ticket, true);
            }).catch(function () {
                if (!current(ticket)) {
                    return;
                }
                requireReload("fansub.genreAssignments.uncertain");
            }).finally(function () {
                if (current(ticket)) {
                    self.busy(false);
                }
            });
        };

        self.canLeave = function () {
            return !self.busy();
        };

        var identity = session.generation.subscribe(resetAndLoad);
        var grants = session.grants.subscribe(resetAndLoad);
        var locale = contentLocale.current.subscribe(resetAndLoad);
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
            self.canWrite.dispose();
            self.canDelete.dispose();
            self.canRestore.dispose();
        };

        load(1, 1);
    }

    return { viewModel: GenreAssignmentManager, template: template };
});
