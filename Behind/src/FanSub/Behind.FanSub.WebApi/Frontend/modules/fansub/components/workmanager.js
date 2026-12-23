define(["ko", "modules/fansub/models/catalogmanager", "modules/fansub/models/workmanager",
    "text!modules/fansub/components/workmanager.html"],
function (ko, CatalogManager, api, template) {
    function WorkManager(params) {
        var propertyId = params.propertyId;
        var propertyName = params.propertyName || "";
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        var self = this;
        var assignmentGeneration = 0;
        var choicesGeneration = 0;
        var appliedTeamAssignmentSearch = "";
        var appliedTeamAssignmentStatus = "all";
        this.propertyId = propertyId;
        this.propertyName = propertyName;
        this.unitsHref = function (work) {
            return "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId)
                + "/works/" + encodeURIComponent(work.id) + "/units?propertyName="
                + encodeURIComponent(work.intellectualPropertyName || propertyName) + "&workName=" + encodeURIComponent(work.name);
        };
        this.detailHref = function (work, section) {
            return "#/manage/fansub/intellectual-properties/" + encodeURIComponent(propertyId)
                + "/works/" + encodeURIComponent(work.id) + "/" + section + "?propertyName="
                + encodeURIComponent(work.intellectualPropertyName || propertyName) + "&workName=" + encodeURIComponent(work.name);
        };
        this.kindLabel = function (kind) {
            var labels = ["manga", "series", "film", "ova", "visualNovel", "lightNovel"];
            return this.t("fansub.works." + (labels[kind] || "unknown"));
        };
        this.partsLabel = function (kind) {
            return self.t(kind === 1 ? "fansub.catalogUi.manageSeasonsEpisodes"
                : kind === 0 || kind === 4 || kind === 5 ? "fansub.catalogUi.manageVolumesChapters"
                    : "fansub.catalogUi.manageParts");
        };
        this.statusLabel = function (status) {
            return this.t("fansub.works.status" + (["Active", "Closed", "Planned", "Rejected"][status] || "Active"));
        };
        function fieldsUnchanged(item) {
            return self.kind() === (item ? String(item.kind) : "0")
                && self.status() === (item && item.status != null ? String(item.status) : "0");
        }
        CatalogManager(this, {
            journey: true,
            searchable: true,
            initialize: function (self) {
                self.workTab = ko.observable("details");
                self.kind = ko.observable("0");
                self.status = ko.observable("0");
                self.coverFile = ko.observable(null);
                self.teamAssignments = ko.observable({ items: [], page: 1, pageCount: 0, total: 0 });
                self.teamAssignmentReady = ko.observable(false);
                self.teamAssignmentBusy = ko.observable(false);
                self.teamAssignmentError = ko.observable("");
                self.teamAssignmentSearch = ko.observable("");
                self.teamAssignmentStatus = ko.observable("all");
                self.teamSearch = ko.observable("");
                self.teamChoices = ko.observable({ items: [], page: 1, pageCount: 0 });
                self.teamChoicesBusy = ko.observable(false);
            },
            clear: function (self) {
                self.workTab("details");
                self.kind("0");
                self.status("0");
                self.coverFile(null);
                resetTeamAssignmentState();
            },
            unchanged: function (self, item) {
                return fieldsUnchanged(item) && !self.coverFile();
            },
            select: function (self, item) {
                self.kind(String(item.kind));
                self.status(item.status == null ? "0" : String(item.status));
                self.coverFile(null);
                resetTeamAssignmentState();
                loadTeamAssignments(item);
            },
            loadError: function () { return guid.test(propertyId) ? null : "fansub.works.invalidProperty"; },
            addFields: function (self, draft) {
                if (!/^[0-5]$/.test(self.kind()) || !/^[0-3]$/.test(self.status())) { return false; }
                draft.kind = Number(self.kind());
                draft.status = Number(self.status());
                return true;
            },
            list: function (page, search, _, deleted) { return api.list(propertyId, page, search, deleted); },
            create: function (draft) { return api.create(propertyId, draft); },
            update: function (id, draft) { return api.update(propertyId, id, draft); },
            lifecycle: function (id, action, version, lifecycleToken) {
                return api.lifecycle(id, action, version, lifecycleToken);
            }
        });
        function resetTeamAssignmentState() {
            assignmentGeneration++;
            choicesGeneration++;
            self.teamAssignments({ items: [], page: 1, pageCount: 0, total: 0 });
            self.teamAssignmentReady(false);
            self.teamAssignmentBusy(false);
            self.teamAssignmentError("");
            self.teamAssignmentSearch("");
            self.teamAssignmentStatus("all");
            appliedTeamAssignmentSearch = "";
            appliedTeamAssignmentStatus = "all";
            self.teamSearch("");
            self.teamChoices({ items: [], page: 1, pageCount: 0 });
            self.teamChoicesBusy(false);
        }
        function currentSelection(item, generation) {
            return self.selected() === item && assignmentGeneration === generation;
        }
        function loadTeamAssignments(item, page) {
            var ticket = ++assignmentGeneration;
            self.teamAssignmentReady(false);
            self.teamAssignmentBusy(true);
            self.teamAssignmentError("");
            return api.listTeamAssignments(
                item.id,
                page || 1,
                appliedTeamAssignmentSearch,
                appliedTeamAssignmentStatus).then(function (response) {
                if (!currentSelection(item, ticket)) { return; }
                if (!response.ok || response.stale) {
                    self.teamAssignments({ items: [], page: 1, pageCount: 0, total: 0 });
                    self.teamAssignmentError(self.t(response.status === 403
                        ? "fansub.workTeams.denied"
                        : response.status === 404 ? "fansub.workTeams.missing"
                            : "fansub.workTeams.error"));
                    return;
                }
                var result = response.data.items;
                if (result.pageCount > 0 && result.page > result.pageCount) {
                    return loadTeamAssignments(item, result.pageCount);
                }
                self.teamAssignments(result);
                self.teamAssignmentReady(true);
            }).catch(function () {
                if (currentSelection(item, ticket)) {
                    self.teamAssignments({ items: [], page: 1, pageCount: 0, total: 0 });
                    self.teamAssignmentError(self.t("fansub.workTeams.error"));
                }
            }).finally(function () {
                if (currentSelection(item, ticket)) { self.teamAssignmentBusy(false); }
            });
        }
        this.isAssignedTeam = function (team) {
            return self.teamAssignments().items.some(function (assignment) {
                return assignment.teamId === team.id;
            });
        };
        this.findAssignedTeams = function () {
            if (!self.teamAssignmentReady() || self.teamAssignmentBusy()) { return; }
            appliedTeamAssignmentSearch = self.teamAssignmentSearch().trim();
            return loadTeamAssignments(self.selected(), 1);
        };
        this.filterTeamAssignments = function () {
            if (!self.teamAssignmentReady() || self.teamAssignmentBusy()) { return; }
            appliedTeamAssignmentStatus = self.teamAssignmentStatus();
            return loadTeamAssignments(self.selected(), 1);
        };
        this.goTeamAssignmentPage = function (page) {
            if (!self.teamAssignmentBusy() && Number.isInteger(page)
                && page >= 1 && page <= self.teamAssignments().pageCount) {
                return loadTeamAssignments(self.selected(), page);
            }
        };
        this.findTeamsToAssign = function (page) {
            var selected = self.selected();
            if (!selected || self.teamChoicesBusy() || !self.ready() || !self.canWrite()) {
                return Promise.resolve();
            }
            var ticket = ++choicesGeneration;
            self.teamChoicesBusy(true);
            self.teamAssignmentError("");
            return api.listTeamChoices(selected.id, page || 1, self.teamSearch().trim())
                .then(function (response) {
                    if (ticket !== choicesGeneration || self.selected() !== selected) { return; }
                    if (!response.ok || response.stale) {
                        self.teamChoices({ items: [], page: 1, pageCount: 0 });
                        self.teamAssignmentError(self.t(response.status === 403
                            ? "fansub.workTeams.denied"
                            : response.status === 404 ? "fansub.workTeams.missing"
                                : "fansub.workTeams.error"));
                        return;
                    }
                    self.teamChoices(response.data.items);
                }).catch(function () {
                    if (ticket === choicesGeneration && self.selected() === selected) {
                        self.teamChoices({ items: [], page: 1, pageCount: 0 });
                        self.teamAssignmentError(self.t("fansub.workTeams.error"));
                    }
                }).finally(function () {
                    if (ticket === choicesGeneration && self.selected() === selected) {
                        self.teamChoicesBusy(false);
                    }
                });
        };
        function mutationError(response) {
            return self.t(response.status === 409 ? "fansub.workTeams.conflict"
                : response.status === 403 ? "fansub.workTeams.denied"
                    : response.status === 404 ? "fansub.workTeams.missing"
                        : response.status === 400 ? "fansub.workTeams.invalid"
                            : "fansub.workTeams.error");
        }
        this.assignTeam = function (team) {
            var selected = self.selected();
            if (!selected || self.teamAssignmentBusy() || self.teamChoicesBusy()
                || !self.teamAssignmentReady() || !self.ready() || !self.canWrite()
                || self.isAssignedTeam(team)) { return Promise.resolve(); }
            self.teamAssignmentBusy(true);
            self.teamAssignmentError("");
            return api.assignTeam(selected.id, {
                teamId: team.id,
                expectedTeamVersion: team.version
            }).then(function (response) {
                if (self.selected() !== selected) { return; }
                if (!response.ok || response.stale) {
                    self.teamAssignmentError(self.t(mutationError(response)));
                    return;
                }
                return loadTeamAssignments(selected);
            }).catch(function () {
                if (self.selected() === selected) {
                    self.teamAssignmentError(self.t("fansub.workTeams.uncertain"));
                }
            }).finally(function () {
                if (self.selected() === selected) { self.teamAssignmentBusy(false); }
            });
        };
        this.removeTeamAssignment = function (assignment) {
            var selected = self.selected();
            if (!selected || self.teamAssignmentBusy() || !self.teamAssignmentReady()
                || !self.ready() || !self.canWrite()
                || !window.confirm(self.t("fansub.workTeams.removeConfirm"))) {
                return Promise.resolve();
            }
            self.teamAssignmentBusy(true);
            self.teamAssignmentError("");
            return api.removeTeamAssignment(selected.id, assignment.id, assignment.version)
                .then(function (response) {
                    if (self.selected() !== selected) { return; }
                    if (!response.ok || response.stale) {
                        self.teamAssignmentError(self.t(mutationError(response)));
                        return;
                    }
                    return loadTeamAssignments(selected);
                }).catch(function () {
                    if (self.selected() === selected) {
                        self.teamAssignmentError(self.t("fansub.workTeams.uncertain"));
                    }
                }).finally(function () {
                    if (self.selected() === selected) { self.teamAssignmentBusy(false); }
                });
        };
        var canLeave = this.canLeave;
        this.canLeave = function () {
            return !self.teamAssignmentBusy() && !self.teamChoicesBusy() && canLeave();
        };
        this.newWork = this.newItem;
        var save = this.save;
        this.save = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            if (self.coverFile()) {
                self.error(self.t("fansub.covers.imagePending"));
                return Promise.resolve();
            }
            return save();
        };
        this.selectCoverFile = function (_, event) {
            var input = event.target;
            if (!self.busy() && self.ready() && self.canWrite() && self.selected()) {
                self.coverFile(input.files && input.files.length ? input.files[0] : null);
                self.error("");
                self.notice("");
            }
            input.value = "";
        };
        this.clearCoverFile = function () {
            if (!self.busy()) {
                self.coverFile(null);
                self.error("");
                self.notice("");
            }
        };
        function textIsUnchanged(item) {
            return self.name() === item.name
                && self.description() === item.description
                && fieldsUnchanged(item);
        }
        this.canChangeCover = ko.pureComputed(function () {
            return !!self.selected() && textIsUnchanged(self.selected());
        });
        this.uploadCoverImage = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            var selected = self.selected();
            var file = self.coverFile();
            if (!selected || !file || file.size === 0) {
                self.error(self.t("fansub.covers.imageRequired"));
                return Promise.resolve();
            }
            if (!textIsUnchanged(selected)) {
                self.error(self.t("fansub.covers.saveText"));
                return Promise.resolve();
            }
            return self.runMutation(function () {
                return api.uploadCoverImage(propertyId, selected.id, selected.version, file);
            }, function (response) {
                return response.status === 413 ? "fansub.covers.tooLarge"
                    : response.status === 415 ? "fansub.covers.unsupported"
                        : response.status === 400 ? "fansub.covers.imageRequired" : null;
            }, selected.id, selected.name);
        };
        this.removeCoverImage = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            if (self.coverFile()) {
                self.error(self.t("fansub.covers.imagePending"));
                return Promise.resolve();
            }
            var selected = self.selected();
            if (!selected || !selected.coverImageUrl) { return Promise.resolve(); }
            if (!textIsUnchanged(selected)) {
                self.error(self.t("fansub.covers.saveText"));
                return Promise.resolve();
            }
            if (!window.confirm(self.t("fansub.covers.removeConfirm"))) { return Promise.resolve(); }
            return self.runMutation(function () {
                return api.removeCoverImage(propertyId, selected.id, selected.version);
            }, null, selected.id, selected.name);
        };
        var dispose = this.dispose;
        this.dispose = function () {
            self.canChangeCover.dispose();
            dispose();
        };
    }
    return { viewModel: WorkManager, template: template };
});
