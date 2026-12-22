define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/catalog",
    "text!modules/fansub/components/catalogreleases.html"],
function (ko, i18n, session, contentLocale, catalog, template) {
    function CatalogReleases(params) {
        var self = this;
        var ownerId = ko.unwrap(params.ownerId);
        var teamId = ko.unwrap(params.teamId);
        var generation = 0;
        var disposed = false;
        self.pages = ko.observable({ items: [], page: 1, pageCount: 0, total: 0 });
        self.loading = ko.observable(false);
        self.error = ko.observable("");
        self.load = function (page) {
            var ticket = ++generation;
            self.pages({ items: [], page: 1, pageCount: 0, total: 0 });
            self.error("");
            self.loading(true);
            return catalog.releases(ownerId, page, teamId).then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(i18n.t(response.status === 403 ? "fansub.catalog.releasesDenied" : "fansub.catalog.releasesError"));
                    return;
                }
                self.pages(response.data.items);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.catalog.releasesError"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });
        };
        self.previous = function () { return self.load(self.pages().page - 1); };
        self.next = function () { return self.load(self.pages().page + 1); };
        function reset() { self.load(1); }
        var identity = session.generation.subscribe(reset);
        var grants = session.grants.subscribe(reset);
        var locale = contentLocale.current.subscribe(reset);
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
        };
        self.load(1);
    }
    return { viewModel: CatalogReleases, template: template };
});
