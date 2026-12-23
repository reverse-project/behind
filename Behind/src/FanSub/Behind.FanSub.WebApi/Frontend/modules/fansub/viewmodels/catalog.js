define(["ko", "models/i18n", "modules/fansub/models/catalog", "modules/fansub/models/languages"], function (ko, i18n, catalog, languages) {
    return function CatalogViewModel(context) {
        var self = this;
        var generation = 0;
        var likersGeneration = 0;
        var workKindMessages = {
            Manga: "fansub.catalog.workKind.Manga",
            AnimeSeries: "fansub.catalog.workKind.AnimeSeries",
            AnimeFilm: "fansub.catalog.workKind.AnimeFilm",
            OriginalVideoAnimation: "fansub.catalog.workKind.OriginalVideoAnimation",
            VisualNovel: "fansub.catalog.workKind.VisualNovel",
            LightNovel: "fansub.catalog.workKind.LightNovel"
        };
        var relationshipKindMessages = {
            Adaptation: "fansub.catalog.relationshipKind.Adaptation",
            Prequel: "fansub.catalog.relationshipKind.Prequel",
            Sequel: "fansub.catalog.relationshipKind.Sequel",
            SpinOff: "fansub.catalog.relationshipKind.SpinOff",
            SourceWork: "fansub.catalog.relationshipKind.SourceWork",
            Related: "fansub.catalog.relationshipKind.Related"
        };

        self.loading = ko.observable(true);
        self.teamId = context.params.teamId || "";
        var teamQuery = self.teamId ? "?teamId=" + encodeURIComponent(self.teamId) : "";
        self.t = i18n.t;
        self.error = ko.observable("");
        self.property = ko.observable(null);
        self.isWorkPage = !!context.params.workId;
        self.isGroupCatalog = !!context.params.groupId || !!context.params.view;
        self.isGroupPage = !!context.params.groupId;
        self.selectedWork = ko.observable(null);
        self.selectedGroup = ko.observable(null);
        self.episodeFilter = ko.observable("");
        function filterEpisodes(units) {
            var filter = self.episodeFilter();
            return units.filter(function (unit) {
                return !filter || !!unit.isFiller === (filter === "true");
            });
        }
        self.filteredUngroupedUnits = ko.pureComputed(function () {
            var work = self.selectedWork();
            return work ? filterEpisodes(work.ungroupedUnits) : [];
        });
        self.filteredGroupUnits = ko.pureComputed(function () {
            var group = self.selectedGroup();
            return group ? filterEpisodes(group.units) : [];
        });
        self.groupSearch = ko.observable("");
        self.groupLanguage = ko.observable("");
        self.groupFillerFilter = ko.observable("");
        self.seasonFillerKey = function (group) {
            if (!group.units.length) { return ""; }
            var hasFiller = group.units.some(function (unit) { return unit.isFiller; });
            var hasNonFiller = group.units.some(function (unit) { return !unit.isFiller; });
            return hasFiller && hasNonFiller ? "fansub.units.containsFiller"
                : hasFiller ? "fansub.units.filler" : "fansub.units.nonFiller";
        };
        self.groupLanguages = ko.pureComputed(function () {
            var work = self.selectedWork();
            if (!work) {
                return [];
            }
            return Array.from(new Set(work.groups.flatMap(function (group) {
                return group.units.flatMap(function (unit) {
                    return unit.releases.map(function (release) { return release.locale; });
                });
            }))).sort();
        });
        self.filteredGroups = ko.pureComputed(function () {
            var work = self.selectedWork();
            if (!work) {
                return [];
            }
            var search = self.groupSearch().trim().toLocaleLowerCase();
            var language = (self.groupLanguage() || "").toLowerCase();
            var filler = self.groupFillerFilter();
            return work.groups.filter(function (group) {
                return (!search || group.name.toLocaleLowerCase().includes(search))
                    && (!language || group.units.some(function (unit) {
                        return unit.releases.some(function (release) {
                            return release.locale.toLowerCase() === language;
                        });
                    }))
                    && (work.kind !== "AnimeSeries" || !filler || group.units.some(function (unit) {
                        return !!unit.isFiller === (filler === "true");
                    }));
            });
        });
        self.latestGroups = ko.pureComputed(function () {
            var work = self.selectedWork();
            if (!work) {
                return [];
            }
            return work.groups.slice().sort(function (left, right) {
                return right.position - left.position || left.id.localeCompare(right.id);
            }).slice(0, 5);
        });
        self.clearGroupFilters = function () {
            self.groupSearch("");
            self.groupLanguage("");
            self.groupFillerFilter("");
        };
        self.openUnitLinks = ko.observable(null);
        self.toggleUnitLinks = function (id) {
            self.openUnitLinks(self.openUnitLinks() === id ? null : id);
        };
        self.workNewsGroups = ko.observableArray([]);
        self.workNewsError = ko.observable("");
        self.workContributors = ko.observable({ teams: [], credits: [] });
        self.workContributorsError = ko.observable("");
        self.loadingWorkContributors = ko.observable(false);
        self.workHref = function (id) {
            return "#/fansub/catalog/" + encodeURIComponent(context.params.id) + "/works/" + encodeURIComponent(id) + teamQuery;
        };
        var groupCatalogPath = self.isWorkPage
            ? "#/fansub/catalog/" + encodeURIComponent(context.params.id) + "/works/" + encodeURIComponent(context.params.workId) + "/volumes"
            : "";
        self.groupCatalogHref = groupCatalogPath ? groupCatalogPath + teamQuery : "";
        self.groupHref = function (id) {
            return groupCatalogPath + "/" + encodeURIComponent(id) + teamQuery;
        };
        self.propertyHref = "#/fansub/catalog/" + encodeURIComponent(context.params.id) + teamQuery;
        self.workKindLabel = function (kind) {
            return i18n.t(workKindMessages[kind] || kind);
        };
        self.workStatusLabel = function (status) {
            return i18n.t("fansub.works.status" + status);
        };
        self.languageLabel = languages.label;
        self.progressCount = function (completed, total) {
            return (completed == null ? "???" : completed) + " / " + (total == null ? "???" : total);
        };
        self.progressPercent = function (completed, total) {
            return total > 0 ? Math.min(100, Math.max(0, Math.round(completed * 100 / total))) : 0;
        };
        self.groupReleased = function (group, locale) {
            return group.units.filter(function (unit) {
                return unit.releases.some(function (release) {
                    return release.locale.toLowerCase() === locale.toLowerCase();
                });
            }).length;
        };
        self.completedGroups = function (groups, locale) {
            if (groups.some(function (group) { return group.totalUnits == null || group.totalUnits <= 0; })) {
                return null;
            }
            return groups.filter(function (group) {
                return self.groupReleased(group, locale) >= group.totalUnits;
            }).length;
        };
        self.relationshipKindLabel = function (kind) {
            return i18n.t(relationshipKindMessages[kind] || kind);
        };
        self.groupHeading = function (kind) {
            return i18n.t(kind === "AnimeSeries" ? "fansub.catalog.seasons" : "fansub.catalog.volumes");
        };
        self.latestGroupHeading = function (kind) {
            return i18n.t(kind === "AnimeSeries" ? "fansub.catalog.latestSeasons" : "fansub.catalog.latestVolumes");
        };
        self.browseGroupLabel = function (kind) {
            return i18n.t(kind === "AnimeSeries" ? "fansub.catalog.browseSeasons" : "fansub.catalog.browseVolumes");
        };
        self.backToGroupLabel = function (kind) {
            return i18n.t(kind === "AnimeSeries" ? "fansub.catalog.backToSeasons" : "fansub.catalog.backToVolumes");
        };
        self.unitHeading = function (kind) {
            return i18n.t(kind === "AnimeSeries" ? "fansub.catalog.episodes"
                : kind === "Manga" || kind === "LightNovel" || kind === "VisualNovel"
                    ? "fansub.catalog.chapters" : "fansub.catalog.workUnits");
        };
        self.ungroupedHeading = function (kind) {
            return i18n.t(kind === "AnimeSeries" ? "fansub.catalog.ungroupedEpisodes" : "fansub.catalog.ungroupedChapters");
        };
        self.likers = ko.observable({ items: [], page: 1, pageCount: 0, total: 0 });
        self.likersError = ko.observable("");
        self.loadingLikers = ko.observable(false);

        self.loadLikers = function (page) {
            var ticket = ++likersGeneration;
            self.loadingLikers(true);
            self.likersError("");
            return catalog.likers(context.params.id, page).then(function (value) {
                if (ticket === likersGeneration) {
                    self.likers(value);
                }
            }).catch(function (error) {
                if (ticket === likersGeneration) {
                    self.likersError(error.message || i18n.t("fansub.favourites.likersError"));
                }
            }).finally(function () {
                if (ticket === likersGeneration) {
                    self.loadingLikers(false);
                }
            });
        };
        self.refreshLikers = function () {
            return self.loadLikers(1);
        };
        self.previousLikers = function () {
            return self.loadLikers(self.likers().page - 1);
        };
        self.nextLikers = function () {
            return self.loadLikers(self.likers().page + 1);
        };

        self.activate = function () {
            var ticket = ++generation;
            likersGeneration++;
            self.loading(true);
            self.error("");
            self.property(null);
            self.selectedWork(null);
            self.selectedGroup(null);
            self.clearGroupFilters();
            self.openUnitLinks(null);
            self.workNewsGroups([]);
            self.workNewsError("");
            self.workContributors({ teams: [], credits: [] });
            self.workContributorsError("");
            self.loadingWorkContributors(false);
            self.likers({ items: [], page: 1, pageCount: 0, total: 0 });
            self.likersError("");
            self.loadingLikers(false);

            return catalog.get(context.params.id, self.teamId).then(function (value) {
                if (ticket !== generation) { return; }
                if (self.isWorkPage) {
                    var workId = String(context.params.workId).toLowerCase();
                    var work = value.works.find(function (item) {
                        return typeof item.id === "string" && item.id.toLowerCase() === workId;
                    });
                    if (!work) {
                        self.error(i18n.t("fansub.catalog.workNotFound"));
                        return;
                    }
                    self.selectedWork(work);
                    if (self.isGroupCatalog && !self.isGroupPage && context.params.view !== "volumes") {
                        self.error(i18n.t("fansub.catalog.groupNotFound"));
                        return;
                    }
                    if (self.isGroupPage) {
                        var groupId = String(context.params.groupId).toLowerCase();
                        var group = work.groups.find(function (item) {
                            return typeof item.id === "string" && item.id.toLowerCase() === groupId;
                        });
                        if (!group) {
                            self.error(i18n.t("fansub.catalog.groupNotFound"));
                            return;
                        }
                        self.selectedGroup(group);
                    }
                }
                self.property(value);
                if (!self.isWorkPage) {
                    return self.loadLikers(1);
                }
                if (self.isGroupCatalog) {
                    return;
                }
                var news = catalog.workNewsGroups(context.params.id, work.id).then(function (groups) {
                    if (ticket === generation) { self.workNewsGroups(groups); }
                }).catch(function () {
                    if (ticket === generation) { self.workNewsError(i18n.t("fansub.workNews.error")); }
                });
                self.loadingWorkContributors(true);
                var contributors = catalog.workContributors(context.params.id, work.id).then(function (value) {
                    if (ticket === generation) { self.workContributors(value); }
                }).catch(function () {
                    if (ticket === generation) { self.workContributorsError(i18n.t("fansub.catalog.contributorsError")); }
                }).finally(function () {
                    if (ticket === generation) { self.loadingWorkContributors(false); }
                });
                return Promise.all([news, contributors]);
            }).catch(function (error) {
                if (ticket === generation) {
                    self.error(error.message || i18n.t("common.error.generic"));
                }
            }).finally(function () {
                if (ticket === generation) {
                    self.loading(false);
                }
            });
        };
    };
});
