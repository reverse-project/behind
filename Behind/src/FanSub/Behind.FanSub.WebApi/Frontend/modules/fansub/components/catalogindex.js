define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/catalog", "modules/fansub/models/languages",
    "text!modules/fansub/components/catalogindex.html"],
function (ko, i18n, session, contentLocale, catalog, languages, template) {
    function CatalogIndex(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        var appliedSearch = "";
        var appliedFilters = {};
        var choicesGeneration = 0;
        self.t = i18n.t;
        self.languageLabel = languages.label;
        self.search = ko.observable("");
        self.team = ko.observable("");
        self.teamId = ko.observable(params && ko.unwrap(params.teamId) || "");
        self.genre = ko.observable("");
        self.kind = ko.observable("");
        self.status = ko.observable("");
        self.teamChoices = ko.observableArray([]);
        self.genreChoices = ko.observableArray([]);
        self.choicesLoading = ko.observable(true);
        self.choicesError = ko.observable("");
        self.loading = ko.observable(true);
        self.error = ko.observable("");
        self.pages = ko.observable({ items: [], page: 1, pageCount: 0, total: 0 });

        function loadChoices() {
            var ticket = ++choicesGeneration;
            self.teamChoices([]);
            self.genreChoices([]);
            self.choicesLoading(true);
            self.choicesError("");
            return catalog.filterChoices().then(function (response) {
                if (disposed || ticket !== choicesGeneration || response.stale) {
                    return;
                }
                if (!response.ok || !response.data || !Array.isArray(response.data.teamItems)
                    || !Array.isArray(response.data.genres)) {
                    self.choicesError(i18n.t(response.status === 403 ? "fansub.catalog.indexDenied" : "fansub.catalog.choicesError"));
                    return;
                }
                self.teamChoices(response.data.teamItems);
                self.genreChoices(response.data.genres);
            }).catch(function () {
                if (!disposed && ticket === choicesGeneration) {
                    self.choicesError(i18n.t("fansub.catalog.choicesError"));
                }
            }).finally(function () {
                if (!disposed && ticket === choicesGeneration) {
                    self.choicesLoading(false);
                }
            });
        }

        function load(page) {
            var ticket = ++generation;
            self.pages({ items: [], page: 1, pageCount: 0, total: 0 });
            self.error("");
            self.loading(true);
            return catalog.list(page, appliedSearch, appliedFilters).then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(i18n.t(response.status === 403 ? "fansub.catalog.indexDenied" : "fansub.catalog.indexError"));
                    return;
                }
                self.pages(response.data.items);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.catalog.indexError"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });
        }

        self.find = function () {
            appliedSearch = self.search().trim();
            appliedFilters = {
                teamId: self.teamId() || self.team() || "",
                genre: (self.genre() || "").trim(),
                kind: self.kind(),
                status: self.status()
            };
            return load(1);
        };
        self.clear = function () {
            self.search("");
            self.team("");
            self.teamId("");
            self.genre("");
            self.kind("");
            self.status("");
            return self.find();
        };
        self.propertyHref = function (id) {
            var href = "#/fansub/catalog/" + encodeURIComponent(id);
            return appliedFilters.teamId ? href + "?teamId=" + encodeURIComponent(appliedFilters.teamId) : href;
        };
        self.previous = function () { return load(self.pages().page - 1); };
        self.next = function () { return load(self.pages().page + 1); };
        function reset() {
            self.search("");
            self.team("");
            self.genre("");
            self.kind("");
            self.status("");
            self.find();
            loadChoices();
        }
        var identity = session.generation.subscribe(reset);
        var grants = session.grants.subscribe(reset);
        var locale = contentLocale.current.subscribe(reset);
        self.dispose = function () {
            disposed = true;
            generation++;
            choicesGeneration++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
        };
        appliedFilters.teamId = self.teamId();
        load(1);
        loadChoices();
    }
    return { viewModel: CatalogIndex, template: template };
});
