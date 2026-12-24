define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/teamcatalog",
    "modules/fansub/models/languages", "modules/fansub/models/cataloglinks",
    "text!modules/fansub/components/teamcatalog.html"],
function (ko, i18n, session, contentLocale, catalog, languages, links, template) {
    function TeamCatalog() {
        var self = this;
        var generation = 0;
        var disposed = false;
        var appliedSearch = "";
        var appliedLanguage = "";
        self.t = i18n.t;
        self.languageLabel = languages.label;
        self.languageChoices = ko.pureComputed(languages.choices);
        self.websiteHref = links.href;
        self.search = ko.observable("");
        self.language = ko.observable("");
        self.loading = ko.observable(true);
        self.error = ko.observable("");
        self.pages = ko.observable({ items: [], page: 1, pageCount: 0, total: 0 });

        function load(page) {
            var ticket = ++generation;
            self.pages({ items: [], page: 1, pageCount: 0, total: 0 });
            self.error("");
            self.loading(true);
            return catalog.list(page, appliedSearch, appliedLanguage).then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(i18n.t(response.status === 403 ? "fansub.teamCatalog.denied" : "fansub.teamCatalog.error"));
                    return;
                }
                self.pages(response.data.items);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.teamCatalog.error"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });
        }

        self.find = function () {
            appliedSearch = self.search().trim();
            appliedLanguage = self.language() || "";
            return load(1);
        };
        self.clear = function () {
            self.search("");
            self.language("");
            return self.find();
        };
        self.previous = function () { return load(self.pages().page - 1); };
        self.next = function () { return load(self.pages().page + 1); };
        var identity = session.generation.subscribe(self.clear);
        var grants = session.grants.subscribe(self.clear);
        var locale = contentLocale.current.subscribe(self.clear);
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
            self.languageChoices.dispose();
        };
        load(1);
    }
    return { viewModel: TeamCatalog, template: template };
});
