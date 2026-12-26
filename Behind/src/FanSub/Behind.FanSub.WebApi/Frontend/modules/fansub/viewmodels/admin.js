define(["ko", "models/session"], function (ko, session) {
    ko.bindingHandlers.fansubAdminDispose = {
        init: function (element, valueAccessor) {
            ko.utils.domNodeDisposal.addDisposeCallback(element, function () { valueAccessor().dispose(); });
        }
    };
    var sections = [
        { id: "catalog", title: "fansub.properties.manage", grant: "FanSubCatalogManagement.Write" },
        { id: "genres", title: "fansub.genres.manage", grant: "FanSubCatalogManagement.Write" },
        { id: "teams", title: "fansub.teamManager.title",
            grants: ["FanSubTeamManagement.Write", "FanSubTeamRegistrationModeration.Manage"] },
        { id: "accountReview", title: "fansub.accountReview.title",
            grant: "FanSubTeamMemberAccountModeration.Manage" },
        { id: "releases", title: "fansub.editor.title", grant: "FanSubTranslationManagement.Write" },
        { id: "review", title: "fansub.review.title", grant: "FanSubReleaseSubmissionModeration.Manage" },
        { id: "wiki", title: "fansub.wiki.manage", grant: "FanSubWikiManagement.Write" }
    ];
    return function FanSubAdmin(context, page) {
        var self = this;
        var params = context && context.params || {};
        var defaults = { works: "catalog", units: "catalog", aliases: "catalog", relationships: "catalog",
            assignments: "catalog", releases: "releases", teams: "teams", review: "review", wiki: "wiki",
            accountReview: "accountReview",
            genres: "genres", links: "catalog", catalog: "catalog" };
        self.page = page || "";
        self.catalogPage = ["works", "units", "aliases", "relationships", "assignments"].indexOf(page) >= 0
            ? page : "catalog";
        self.propertyId = params.id;
        self.propertyName = params.propertyName || "";
        self.workId = params.workId;
        self.workName = params.workName || "";
        self.unitId = params.unitId;
        self.unitName = params.name;
        self.resumeId = params.resume;
        self.resumeLocale = params.locale;
        self.returnPropertyId = params.returnPropertyId;
        self.returnWorkId = params.returnWorkId;
        self.returnPropertyName = params.returnPropertyName;
        self.returnWorkName = params.returnWorkName;
        self.fromUnit = params.fromUnit;
        self.fromRelease = params.fromRelease;
        self.fromLocale = params.fromLocale;
        self.selected = ko.observable(params.tab || defaults[self.page] || "");
        self.opened = ko.observableArray([]);
        self.tabs = ko.pureComputed(function () {
            return sections.filter(function (section) {
                return (section.grants || [section.grant]).some(function (grant) {
                    return session.hasGrant(grant);
                });
            });
        });
        self.active = ko.pureComputed(function () {
            var allowed = self.tabs();
            return allowed.some(function (tab) { return tab.id === self.selected(); })
                ? self.selected() : allowed.length ? allowed[0].id : "";
        });
        function remember(id) {
            if (id && self.opened().indexOf(id) < 0) {
                self.opened.push(id);
            }
        }
        self.hasSection = function (id) {
            return self.tabs().some(function (tab) { return tab.id === id; });
        };
        self.wasOpened = function (id) { return self.opened().indexOf(id) >= 0; };
        self.choose = function (tab) {
            if (self.hasSection(tab.id)) {
                self.selected(tab.id);
            }
        };
        var subscription = self.active.subscribe(remember);
        remember(self.active());
        self.dispose = function () { subscription.dispose(); self.active.dispose(); self.tabs.dispose(); };
    };
});
