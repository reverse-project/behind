define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/wiki",
    "modules/fansub/components/wikibody",
    "text!modules/fansub/components/wikieditor.html"],
function (ko, i18n, session, contentLocale, wiki, wikiBody, template) {
    function WikiEditor(element) {
        var self = this;
        var generation = 0;
        var disposed = false;
        self.t = i18n.t;
        self.busy = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.blocked = ko.observable(false);
        self.pages = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.choices = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.search = ko.observable("");
        self.linkSearch = ko.observable("");
        self.selected = ko.observable(null);
        self.title = ko.observable("");
        self.body = ko.observable("");
        self.invalidBody = ko.observable(false);
        self.bodyTooLong = ko.pureComputed(function () { return self.body().length > 100000; });
        self.propertyId = ko.observable("");
        self.workId = ko.observable("");
        self.propertyChoice = ko.observable(null);
        self.workChoice = ko.observable(null);
        self.propertySearch = ko.observable("");
        self.workSearch = ko.observable("");
        self.propertyChoices = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.workChoices = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.propertySearched = ko.observable(false);
        self.workSearched = ko.observable(false);
        var propertyTerm = "";
        var workTerm = "";
        self.articleUrl = ko.observable("");
        self.canDelete = ko.pureComputed(function () { return session.hasGrant("FanSubWikiManagement.Delete"); });
        self.canRestore = ko.pureComputed(function () { return session.hasGrant("RawDatabase.Manage"); });
        self.deleted = ko.observable(false);
        function sameId(left, right) {
            return (left || "").toLowerCase() === (right || "").toLowerCase();
        }
        self.dirty = ko.pureComputed(function () {
            var page = self.selected();
            return !page || self.title().trim() !== page.title || self.body() !== page.body
                || !sameId(self.propertyId().trim(), page.intellectualPropertyId)
                || !sameId(self.workId().trim(), page.workId)
                || self.articleUrl().trim() !== (page.coreArticleUrl || "");
        });

        function emptyForm() {
            self.selected(null);
            self.title("");
            self.body("");
            self.propertyId("");
            self.workId("");
            self.propertyChoice(null);
            self.workChoice(null);
            self.propertySearch("");
            self.workSearch("");
            self.propertyChoices({ items: [], page: 1, pageCount: 0 });
            self.workChoices({ items: [], page: 1, pageCount: 0 });
            self.propertySearched(false);
            self.workSearched(false);
            propertyTerm = "";
            workTerm = "";
            self.articleUrl("");
            self.blocked(false);
        }
        function mayDiscard() {
            return (self.selected() && self.selected().isDeleted) || !self.dirty()
                || (!self.selected() && !self.title() && !self.body()
                    && !self.propertyId() && !self.workId() && !self.articleUrl())
                || window.confirm(i18n.t("fansub.wiki.confirmDiscard"));
        }
        function failure(response) {
            return i18n.t(response.status === 409 ? "fansub.wiki.conflict"
                : response.status === 403 ? "fansub.wiki.denied"
                : response.status === 404 ? "fansub.wiki.unavailable"
                : response.status === 400 ? "fansub.wiki.invalid" : "fansub.wiki.error");
        }
        function run(action, after, recover) {
            if (self.busy()) {
                return Promise.resolve();
            }
            var ticket = generation;
            var completed = false;
            self.busy(true);
            self.error("");
            self.notice("");
            return action().then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(failure(response));
                    return recover ? recover(response, ticket) : undefined;
                }
                completed = true;
                return after(response.data, ticket);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    if (completed) {
                        self.blocked(true);
                    }
                    self.error(i18n.t(completed ? "fansub.wiki.refreshFailed" : "fansub.wiki.error"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.busy(false);
                }
            });
        }
        function loadPages(page, ticket) {
            return wiki.manage(page, self.search().trim(), self.deleted()).then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(i18n.t("fansub.wiki.refreshFailed"));
                    return;
                }
                self.pages(response.data.items);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.wiki.refreshFailed"));
                }
            });
        }
        function resolveReferences(page, ticket) {
            self.propertyChoice(null);
            self.workChoice(null);
            var requests = [
                page.intellectualPropertyId ? wiki.property(page.intellectualPropertyId) : Promise.resolve(null),
                page.workId ? wiki.work(page.workId) : Promise.resolve(null)
            ];
            return Promise.all(requests).then(function (responses) {
                if (disposed || ticket !== generation) {
                    return;
                }
                if (responses.some(function (response) { return response && (!response.ok || response.stale); })) {
                    self.error(i18n.t("fansub.wiki.referenceUnavailable"));
                }
                if (responses[0] && responses[0].ok && !responses[0].stale) {
                    self.propertyChoice(responses[0].data);
                }
                if (responses[1] && responses[1].ok && !responses[1].stale) {
                    self.workChoice(responses[1].data);
                }
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.wiki.referenceUnavailable"));
                }
            });
        }
        self.load = function (page) {
            return run(function () { return wiki.manage(page, self.search().trim(), self.deleted()); },
                function (data) { self.pages(data.items); });
        };
        self.newPage = function () {
            if (!mayDiscard()) {
                return;
            }
            emptyForm();
            self.error("");
            self.notice("");
        };
        self.changeDeleted = function () {
            if (!mayDiscard()) {
                self.deleted(!self.deleted());
                return;
            }
            emptyForm();
            return self.load(1);
        };
        self.select = function (item) {
            if (!mayDiscard()) {
                return Promise.resolve();
            }
            if (item.isDeleted) {
                emptyForm();
                self.selected(item);
                return Promise.resolve();
            }
            return run(function () { return wiki.getDraft(item.id); }, function (page) {
                self.blocked(false);
                self.selected(page);
                self.title(page.title);
                self.body(page.body);
                self.propertyId(page.intellectualPropertyId || "");
                self.workId(page.workId || "");
                self.articleUrl(page.coreArticleUrl || "");
                self.propertyChoices({ items: [], page: 1, pageCount: 0 });
                self.workChoices({ items: [], page: 1, pageCount: 0 });
                self.propertySearched(false);
                self.workSearched(false);
                return resolveReferences(page, generation);
            });
        };
        self.findProperties = function (page, newSearch) {
            if (self.busy() || self.blocked()) { return Promise.resolve(); }
            if (newSearch) { propertyTerm = self.propertySearch().trim(); }
            self.propertySearched(false);
            self.propertyChoices({ items: [], page: 1, pageCount: 0 });
            return run(function () { return wiki.properties(page, propertyTerm); }, function (data) {
                self.propertyChoices(data.items);
                self.propertySearched(true);
            });
        };
        self.findWorks = function (page, newSearch) {
            if (self.busy() || self.blocked()) { return Promise.resolve(); }
            if (newSearch) { workTerm = self.workSearch().trim(); }
            self.workSearched(false);
            self.workChoices({ items: [], page: 1, pageCount: 0 });
            return run(function () { return wiki.works(page, workTerm, self.propertyId()); }, function (data) {
                self.workChoices(data.items);
                self.workSearched(true);
            });
        };
        self.chooseProperty = function (choice) {
            if (self.busy() || self.blocked()) { return; }
            if (self.workId() && (!self.workChoice()
                || !sameId(self.workChoice().intellectualPropertyId, choice.id))
                && !window.confirm(i18n.t("fansub.wiki.confirmReplaceProperty"))) { return; }
            if (self.workId() && (!self.workChoice()
                || !sameId(self.workChoice().intellectualPropertyId, choice.id))) {
                self.workId("");
                self.workChoice(null);
            }
            self.propertyId(choice.id);
            self.propertyChoice(choice);
            self.propertyChoices({ items: [], page: 1, pageCount: 0 });
            self.propertySearched(false);
            self.workChoices({ items: [], page: 1, pageCount: 0 });
            self.workSearched(false);
        };
        self.chooseWork = function (choice) {
            if (self.busy() || self.blocked()) { return; }
            if (self.propertyId() && !sameId(self.propertyId(), choice.intellectualPropertyId)) {
                self.error(i18n.t("fansub.wiki.referenceMismatch"));
                return;
            }
            self.workId(choice.id);
            self.workChoice(choice);
            self.workChoices({ items: [], page: 1, pageCount: 0 });
            self.workSearched(false);
        };
        self.removeProperty = function () {
            if (!self.busy() && !self.blocked()) {
                self.propertyId("");
                self.propertyChoice(null);
                self.workChoices({ items: [], page: 1, pageCount: 0 });
                self.workSearched(false);
            }
        };
        self.removeWork = function () {
            if (!self.busy() && !self.blocked()) {
                self.workId("");
                self.workChoice(null);
            }
        };
        self.save = function () {
            if (self.blocked() || self.invalidBody()) {
                return Promise.resolve();
            }
            if (self.bodyTooLong()) {
                self.error(i18n.t("fansub.wiki.bodyTooLong"));
                return Promise.resolve();
            }
            var selected = self.selected();
            var draft = {
                title: self.title().trim(), body: self.body(),
                intellectualPropertyId: self.propertyId().trim() || null,
                workId: self.workId().trim() || null,
                coreArticleUrl: self.articleUrl().trim() || null
            };
            if (selected) {
                draft.expectedVersion = selected.version;
            }
            return run(function () {
                return selected ? wiki.update(selected.id, draft) : wiki.create(draft);
            }, function (result, ticket) {
                return wiki.getDraft(result.id).then(function (response) {
                    if (disposed || ticket !== generation || response.stale) {
                        return;
                    }
                    if (!response.ok) {
                        self.blocked(true);
                        self.error(i18n.t("fansub.wiki.refreshFailed"));
                        return;
                    }
                    self.selected(response.data);
                    self.title(response.data.title);
                    self.notice(i18n.t("fansub.wiki.saved"));
                    return loadPages(self.pages().page, ticket);
                });
            });
        };
        self.publish = function () {
            var selected = self.selected();
            if (!selected || self.invalidBody() || self.dirty() || !window.confirm(i18n.t("fansub.wiki.confirmPublish"))) {
                return Promise.resolve();
            }
            return run(function () { return wiki.publish(selected.id, selected.version); }, function (_, ticket) {
                return wiki.getDraft(selected.id).then(function (response) {
                    if (disposed || ticket !== generation || response.stale) {
                        return;
                    }
                    if (!response.ok) {
                        self.blocked(true);
                        self.error(i18n.t("fansub.wiki.refreshFailed"));
                        return;
                    }
                    self.selected(response.data);
                    self.notice(i18n.t("fansub.wiki.published"));
                    return loadPages(self.pages().page, ticket);
                });
            });
        };
        self.lifecycle = function (action) {
            var selected = self.selected();
            var key = {
                "delete": "fansub.wiki.confirmDelete",
                "restore": "fansub.wiki.confirmRestore",
                "hard/delete": "fansub.wiki.confirmHardDelete"
            }[action];
            if (!selected || !key || !Number.isSafeInteger(selected.version) || selected.version < 1
                || !Number.isSafeInteger(selected.lifecycleToken) || selected.lifecycleToken < 0
                || self.blocked() || !mayDiscard() || !window.confirm(i18n.t(key))) {
                return Promise.resolve();
            }
            return run(function () {
                return wiki.remove(selected.id, action, selected.version, selected.lifecycleToken);
            },
                function (_, ticket) {
                    emptyForm();
                    self.notice(i18n.t("fansub.wiki.lifecycleDone"));
                    return loadPages(self.pages().page, ticket);
                },
                function (response, ticket) {
                    if (response.status !== 409 && response.status !== 404) {
                        return;
                    }
                    var page = self.pages().page;
                    emptyForm();
                    return loadPages(page, ticket);
                });
        };
        self.findLinks = function (page) {
            return run(function () { return wiki.list(page, self.linkSearch().trim()); },
                function (data) { self.choices(data.items); });
        };
        self.insertLink = function (page) {
            if (!self.busy() && !self.blocked() && !self.invalidBody()) {
                self.error(wikiBody.insert(element.querySelector("[data-wiki-body]"), page) === false
                    ? i18n.t("fansub.wiki.linkInCodeBlock") : "");
            }
        };
        function reset() {
            generation++;
            self.busy(false);
            self.error("");
            self.notice("");
            self.pages({ items: [], page: 1, pageCount: 0 });
            self.choices({ items: [], page: 1, pageCount: 0 });
            self.search("");
            self.linkSearch("");
            self.deleted(false);
            emptyForm();
            self.load(1);
        }
        var identity = session.generation.subscribe(reset);
        var grants = session.grants.subscribe(reset);
        var locale = contentLocale.current.subscribe(reset);
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
            self.canDelete.dispose();
            self.canRestore.dispose();
            self.bodyTooLong.dispose();
            self.dirty.dispose();
        };
        self.load(1);
    }
    return {
        viewModel: { createViewModel: function (_, info) { return new WikiEditor(info.element); } },
        template: template
    };
});
