define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/wiki", "modules/fansub/components/wikibody",
    "text!modules/fansub/components/wiki.html"],
function (ko, i18n, session, contentLocale, wiki, wikiBody, template) {
    function Wiki(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        self.loading = ko.observable(false);
        self.error = ko.observable("");
        self.page = ko.observable(null);
        self.pages = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.search = ko.observable("");
        self.isIndex = !ko.unwrap(params.id);
        self.articleHref = ko.pureComputed(function () {
            var url = self.page() && self.page().coreArticleUrl;
            return url && /^(?:https?:\/\/[^\s#]+)?#\/articles\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(url)
                ? url : null;
        });

        function load(page) {
            var ticket = ++generation;
            self.page(null);
            self.pages({ items: [], page: 1, pageCount: 0 });
            self.error("");
            self.loading(true);
            var request = self.isIndex ? wiki.list(page || 1, self.search().trim()) : wiki.get(ko.unwrap(params.id));
            return request.then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(i18n.t(response.status === 404 ? "fansub.wiki.unavailable"
                        : response.status === 403 ? "fansub.wiki.denied" : "fansub.wiki.error"));
                    return;
                }
                if (self.isIndex) {
                    self.pages(response.data.items);
                } else {
                    self.page(response.data);
                }
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.wiki.error"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });
        }
        self.find = function (page) { return load(page); };
        var identity = session.generation.subscribe(function () { load(1); });
        var grants = session.grants.subscribe(function () { load(1); });
        var locale = contentLocale.current.subscribe(function () { load(1); });
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
            self.articleHref.dispose();
        };
        load();
    }
    return { viewModel: Wiki, template: template };
});
