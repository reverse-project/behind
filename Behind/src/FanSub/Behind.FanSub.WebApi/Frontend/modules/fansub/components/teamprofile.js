define(["ko", "models/i18n", "models/session", "models/contentlocale",
    "modules/fansub/models/teamcatalog", "modules/fansub/models/teamprofile",
    "modules/fansub/models/languages", "modules/fansub/models/cataloglinks",
    "text!modules/fansub/components/teamprofile.html"],
function (ko, i18n, session, contentLocale, teams, profile, languages, links, template) {
    function TeamProfile(params) {
        var self = this;
        var generation = 0;
        var worksGeneration = 0;
        var disposed = false;
        var teamId = ko.unwrap(params && params.teamId) || "";
        self.t = i18n.t;
        self.memberStatusText = function (status) {
            return i18n.tOr(
                status === "Inactive" || status === 1
                    ? "fansub.teams.memberInactive"
                    : "fansub.teams.memberActive",
                status === "Inactive" || status === 1 ? "Inactive" : "Active");
        };
        self.languageLabel = languages.label;
        self.websiteHref = links.href;
        self.team = ko.observable(null);
        self.pages = ko.observable({ items: [], page: 1, pageCount: 0, total: 0 });
        self.loading = ko.observable(true);
        self.worksLoading = ko.observable(true);
        self.error = ko.observable("");
        self.worksError = ko.observable("");

        self.workHref = function (id) {
            return "#/fansub/catalog/" + encodeURIComponent(id) + "?teamId=" + encodeURIComponent(teamId);
        };

        function loadWorks(page, ticket) {
            var worksTicket = ++worksGeneration;
            self.worksLoading(true);
            self.worksError("");
            return profile.listWorks(page, teamId).then(function (response) {
                if (disposed || ticket !== generation || worksTicket !== worksGeneration || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.worksError(i18n.t(response.status === 403
                        ? "fansub.teamProfile.denied" : "fansub.teamProfile.worksError"));
                    return;
                }
                self.pages(response.data.items);
            }).catch(function () {
                if (!disposed && ticket === generation && worksTicket === worksGeneration) {
                    self.worksError(i18n.t("fansub.teamProfile.worksError"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation && worksTicket === worksGeneration) {
                    self.worksLoading(false);
                }
            });
        }

        function load() {
            var ticket = ++generation;
            worksGeneration++;
            self.team(null);
            self.pages({ items: [], page: 1, pageCount: 0, total: 0 });
            self.loading(true);
            self.worksLoading(true);
            self.error("");
            self.worksError("");
            var teamRequest = teams.get(teamId).then(function (teamResponse) {
                if (disposed || ticket !== generation || teamResponse.stale) { return; }
                if (!teamResponse.ok) {
                    self.error(i18n.t(teamResponse.status === 403 ? "fansub.teamProfile.denied"
                        : teamResponse.status === 404 ? "fansub.teamProfile.notFound" : "fansub.teamProfile.error"));
                    return;
                }
                self.team(teamResponse.data);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t("fansub.teamProfile.error"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });

            var worksRequest = profile.listWorks(1, teamId).then(function (worksResponse) {
                if (disposed || ticket !== generation || worksResponse.stale) { return; }
                if (!worksResponse.ok) {
                    self.worksError(i18n.t(worksResponse.status === 403
                        ? "fansub.teamProfile.denied" : "fansub.teamProfile.worksError"));
                } else {
                    self.pages(worksResponse.data.items);
                }
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.worksError(i18n.t("fansub.teamProfile.worksError"));
                }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.worksLoading(false);
                }
            });
            return Promise.all([teamRequest, worksRequest]);
        }

        self.previous = function () {
            var current = self.pages();
            return loadWorks(current.page - 1, generation);
        };
        self.next = function () {
            var current = self.pages();
            return loadWorks(current.page + 1, generation);
        };

        var identity = session.generation.subscribe(load);
        var grants = session.grants.subscribe(load);
        var locale = contentLocale.current.subscribe(load);
        self.dispose = function () {
            disposed = true;
            generation++;
            worksGeneration++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
        };
        load();
    }
    return { viewModel: TeamProfile, template: template };
});
