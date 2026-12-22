define(["ko", "models/i18n", "models/session", "models/contentlocale", "models/news", "models/http",
    "text!modules/fansub/components/worknewsgroups.html"],
function (ko, i18n, session, contentLocale, news, http, template) {
    function WorkNewsGroups(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        var base = "/fansub/manage/intellectual-properties/" + encodeURIComponent(params.propertyId)
            + "/works/" + encodeURIComponent(params.workId) + "/news-groups";
        self.t = i18n.t;
        self.parentBusy = params.parentBusy;
        self.busy = ko.observable(false);
        self.ready = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.groups = ko.observableArray([]);
        self.categories = ko.observableArray([]);
        self.categoryId = ko.observable("");
        self.newName = ko.observable("");
        self.imageFile = ko.observable(null);
        self.canWriteNews = ko.pureComputed(function () { return session.hasGrant("News.Write"); });
        self.selectedCategory = ko.pureComputed(function () {
            return self.categories().find(function (category) { return category.id === self.categoryId(); }) || null;
        });
        self.isLinked = function (category) {
            return self.groups().some(function (group) { return group.target.resourceId === category.id; });
        };
        var unregisterGuard = params.registerChildGuard(function () {
            return !self.busy() && (!self.newName().trim() && !self.imageFile()
                || window.confirm(i18n.t("fansub.properties.confirmDiscard")));
        });
        function failure(message) {
            self.error(message || i18n.t("fansub.workNews.error"));
        }
        function refresh(ticket) {
            self.ready(false);
            return Promise.all([http.get(base), news.categories()]).then(function (results) {
                if (disposed || ticket !== generation) { return; }
                if (!results[0].ok || results[0].stale || !results[1].ok
                    || !Array.isArray(results[0].data) || !Array.isArray(results[1].data)) {
                    self.groups([]);
                    self.categories([]);
                    failure(results[1].message);
                    return;
                }
                self.groups(results[0].data);
                self.categories(results[1].data);
                self.ready(true);
            });
        }
        self.load = function () {
            var ticket = ++generation;
            self.busy(true);
            self.error("");
            self.notice("");
            return refresh(ticket).catch(function () {
                if (!disposed && ticket === generation) { failure(); }
            }).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        };
        function run(action) {
            if (self.busy() || !self.ready() || params.parentBusy()) { return Promise.resolve(); }
            var ticket = generation;
            self.busy(true);
            self.error("");
            self.notice("");
            return action(ticket).then(function (result) {
                if (disposed || ticket !== generation) { return; }
                if (!result.ok || result.stale) {
                    failure(result.message);
                    if (result.created) { return refresh(ticket); }
                    return;
                }
                self.notice(i18n.t("fansub.workNews.saved"));
                return refresh(ticket);
            }).catch(function () {
                if (!disposed && ticket === generation) { failure(i18n.t("fansub.workNews.uncertain")); }
            }).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        }
        self.link = function () {
            var category = self.selectedCategory();
            if (!category || self.isLinked(category)) { return Promise.resolve(); }
            return run(function () { return http.put(base + "/" + encodeURIComponent(category.id)); });
        };
        self.unlink = function (group) {
            return run(function () { return http.delete(base + "/" + encodeURIComponent(group.target.resourceId)); });
        };
        self.create = function () {
            var name = self.newName().trim();
            if (!name || self.imageFile() || !self.canWriteNews()) { return Promise.resolve(); }
            return run(function (ticket) {
                return news.createCategory({ name: name, headerImageId: null }).then(function (result) {
                    if (disposed || ticket !== generation) { return { ok: false, stale: true }; }
                    if (!result.ok) { return result; }
                    if (!result.data || !result.data.id) {
                        return { ok: false, message: i18n.t("fansub.workNews.uncertain") };
                    }
                    self.newName("");
                    self.categoryId(result.data.id);
                    return http.put(base + "/" + encodeURIComponent(result.data.id)).then(function (linked) {
                        if (!linked.ok) {
                            linked.message = i18n.t("fansub.workNews.createdNotLinked");
                            linked.created = true;
                        }
                        return linked;
                    });
                });
            });
        };
        self.chooseImage = function (_, event) {
            self.imageFile(event.target.files && event.target.files[0] || null);
            event.target.value = "";
        };
        self.clearImage = function () {
            if (!self.busy()) { self.imageFile(null); }
        };
        self.uploadImage = function () {
            var category = self.selectedCategory();
            var file = self.imageFile();
            if (!category || !self.isLinked(category) || !file || !self.canWriteNews()
                || !window.confirm(i18n.t("fansub.workNews.sharedHeaderConfirm"))) {
                return Promise.resolve();
            }
            return run(function (ticket) {
                return news.uploadImage(file).then(function (result) {
                    if (disposed || ticket !== generation) { return { ok: false, stale: true }; }
                    if (!result.ok) { return result; }
                    if (!result.data || !result.data.id) {
                        return { ok: false, message: i18n.t("fansub.workNews.uncertain") };
                    }
                    return news.saveCategory(category.id, {
                        name: category.name, headerImageId: result.data.id
                    }).then(function (saved) {
                        if (saved.ok) { self.imageFile(null); }
                        return saved;
                    });
                });
            });
        };
        function reset() {
            generation++;
            self.groups([]);
            self.categories([]);
            self.categoryId("");
            self.newName("");
            self.imageFile(null);
            self.ready(false);
            self.busy(false);
            self.load();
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
            unregisterGuard();
            self.canWriteNews.dispose();
            self.selectedCategory.dispose();
        };
        self.load();
    }
    return { viewModel: WorkNewsGroups, template: template };
});
