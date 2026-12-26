define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/cataloglinks",
    "text!modules/fansub/components/cataloglinks.html"],
function (ko, i18n, session, contentLocale, api, template) {
    function CatalogLinks(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        var ownerId = ko.unwrap(params.ownerId);
        var ownerKind = ko.unwrap(params.ownerKind) || "ip";
        self.title = ko.unwrap(params.title) || "fansub.catalogLinks.title";
        self.hideEmpty = !!ko.unwrap(params.hideEmpty);
        self.items = ko.observable({ items: [], page: 1, pageCount: 0, total: 0 });
        self.loading = ko.observable(false);
        self.error = ko.observable("");
        self.href = api.href;
        self.kindName = function (kind) {
            return kind === 0 || kind === 1
                ? i18n.t(["fansub.catalogLinks.kind0", "fansub.catalogLinks.kind1"][kind]) : "";
        };
        self.load = function (page) {
            var ticket = ++generation;
            self.items({ items: [], page: 1, pageCount: 0, total: 0 });
            self.error("");
            self.loading(true);
            return api.list(ownerKind, ownerId, page).then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(i18n.t(response.status === 403 ? "fansub.catalogLinks.denied" : "fansub.catalogLinks.error"));
                    return;
                }
                self.items(response.data.items);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.catalogLinks.error"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });
        };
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
    return { viewModel: CatalogLinks, template: template };
});
