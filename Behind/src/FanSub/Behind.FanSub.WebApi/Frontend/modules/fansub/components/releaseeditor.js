define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/editor", "modules/fansub/models/languages",
    "text!modules/fansub/components/releaseeditor.html"],
function (ko, i18n, session, contentLocale, editor, languages, template) {
    function ReleaseEditor(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        var routeUnit = params && ko.unwrap(params.unitId);
        var routeName = params && ko.unwrap(params.unitName);
        var routeResume = params && ko.unwrap(params.resumeId);
        var routeLocale = params && ko.unwrap(params.resumeLocale);
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        function validGuid(value) {
            return typeof value === "string" && value.length === 36 && guid.test(value)
                && value.toLowerCase() !== "00000000-0000-0000-0000-000000000000";
        }
        var validRouteUnit = validGuid(routeUnit);
        var returnPropertyId = params && ko.unwrap(params.returnPropertyId);
        var returnWorkId = params && ko.unwrap(params.returnWorkId);
        var returnPropertyName = params && ko.unwrap(params.returnPropertyName);
        var returnWorkName = params && ko.unwrap(params.returnWorkName);
        function searchHint(value, maxLength) {
            if (typeof value !== "string") { return ""; }
            maxLength = maxLength || 100;
            var result = "";
            for (var i = 0; i < value.length && result.length < maxLength; i++) {
                var code = value.charCodeAt(i);
                if (code >= 0xD800 && code <= 0xDBFF) {
                    var next = value.charCodeAt(i + 1);
                    if (next >= 0xDC00 && next <= 0xDFFF) {
                        if (result.length + 2 > maxLength) { break; }
                        result += value.slice(i, i + 2);
                        i++;
                    } else {
                        result += "\uFFFD";
                    }
                } else {
                    result += code >= 0xDC00 && code <= 0xDFFF ? "\uFFFD" : value.charAt(i);
                }
            }
            return result;
        }
        returnPropertyName = searchHint(returnPropertyName, 200);
        returnWorkName = searchHint(returnWorkName, 200);
        var routeHint = searchHint(routeName);
        var wantsResume = routeResume !== undefined && routeResume !== null;
        var resumeLocale = typeof routeLocale === "string" ? routeLocale.trim() : "";
        var validResume = validRouteUnit && validGuid(routeResume) && resumeLocale.length > 0
            && resumeLocale.length <= 16 && searchHint(resumeLocale) === resumeLocale;
        function message(key, fallback) {
            return i18n.tOr ? i18n.tOr(key, fallback) : i18n.t(key);
        }
        self.t = i18n.t;
        self.scopedToUnit = validRouteUnit;
        self.catalogBackUrl = validRouteUnit && validGuid(returnPropertyId) && validGuid(returnWorkId)
            ? "#/manage/fansub/intellectual-properties/" + encodeURIComponent(returnPropertyId)
                + "/works/" + encodeURIComponent(returnWorkId) + "/units?propertyName="
                + encodeURIComponent(returnPropertyName)
                + "&workName=" + encodeURIComponent(returnWorkName)
            : "";
        self.canReturnToCatalog = ko.pureComputed(function () {
            return !!self.catalogBackUrl && session.hasGrant("FanSubCatalogManagement.Write");
        });
        self.busy = ko.observable(false);
        self.loading = ko.observable(false);
        self.error = ko.observable("");
        self.notice = ko.observable("");
        self.routeMessage = ko.observable("");
        self.createLocked = ko.observable(false);
        self.createCanAcknowledge = ko.observable(false);
        self.recoveryRequired = ko.observable(false);
        self.releases = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.showDeleted = ko.observable(false);
        self.release = ko.observable(null);
        self.detailsReady = ko.observable(false);
        self.localeOptions = ko.pureComputed(function () {
            return languages.choices();
        });
        self.hasLocaleOptions = ko.pureComputed(function () {
            return self.localeOptions().length > 0;
        });
        self.pages = ko.observableArray([]);
        self.showDeletedPages = ko.observable(false);
        self.deliveries = ko.observableArray([]);
        self.showDeletedDeliveries = ko.observable(false);
        self.credits = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.teams = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.checklist = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.participantSearch = ko.observable("");
        self.participantsFiltered = ko.observable(false);
        self.checklistSearch = ko.observable("");
        self.checklistFilter = ko.observable("");
        self.creditSearch = ko.observable("");
        self.creditFilter = ko.observable("");
        var participantSearch = "";
        var checklistSearch = "";
        var checklistFilter = "";
        var creditSearch = "";
        var creditFilter = "";
        self.progress = ko.observable(null);
        self.submitted = ko.observable(false);
        self.canPublishImmediately = ko.observable(false);
        self.workSearch = ko.observable(validRouteUnit ? routeHint : "");
        self.workChoices = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.selectedUnit = ko.observable(null);
        self.teamSearch = ko.observable("");
        self.teamChoices = ko.observable({ items: [], page: 1, pageCount: 0 });
        self.accountChoices = ko.observableArray([]);
        self.checklistText = ko.observable("");
        self.editingChecklist = ko.observable(null);
        self.checklistCompleted = ko.observable(false);
        self.description = ko.observable("");
        self.unitId = ko.observable("");
        self.locale = ko.observable("");
        function selectedLocale() {
            var value = self.locale();
            return typeof value === "string" && value.trim() ? value : "";
        }
        self.hasLocale = ko.pureComputed(function () { return !!selectedLocale(); });
        self.newDescription = ko.observable("");
        self.teamId = ko.observable("");
        self.selectedTeam = ko.observable(null);
        self.teamOptions = ko.pureComputed(function () {
            var items = self.teams().items.slice();
            var selected = self.selectedTeam();
            if (selected && !items.some(function (item) { return item.teamId === selected.teamId; })) {
                items.unshift(selected);
            }
            return items;
        });
        var teamSubscription = self.teamId.subscribe(function (id) {
            var selected = self.teams().items.find(function (item) { return item.teamId === id; });
            if (selected) {
                self.selectedTeam(selected);
            } else if (!id) {
                self.selectedTeam(null);
            }
        });
        self.file = ko.observable(null);
        self.files = ko.observableArray([]);
        self.deliveryFiles = ko.observableArray([]);
        self.deliveryName = ko.observable("");
        self.deliveryAddress = ko.observable("");
        self.personName = ko.observable("");
        self.position = ko.observable("");
        self.scope = ko.observable("3");
        self.accountId = ko.observable("");
        self.account = ko.observable(null);
        self.canDelete = ko.pureComputed(function () {
            return session.hasGrant("FanSubTranslationManagement.Delete");
        });
        self.canManageDeletedRecords = ko.pureComputed(function () {
            return session.hasGrant("RawDatabase.Manage");
        });
        self.canManageTeams = ko.pureComputed(function () {
            return session.hasGrant("FanSubTeamManagement.Write");
        });
        self.scopeName = function (scope) {
            return i18n.t(["fansub.editor.ip", "fansub.editor.work",
                "fansub.editor.unit", "fansub.editor.release"][scope]);
        };
        self.isDraft = ko.pureComputed(function () {
            return self.release() !== null && self.release().status === 0;
        });
        self.supportsPages = ko.pureComputed(function () {
            var release = self.release();
            return !!release && (release.workKind === 0 || release.workKind === 4);
        });
        self.supportsDeliveries = ko.pureComputed(function () {
            var release = self.release();
            return !!release && release.workKind !== null && release.workKind !== undefined && release.workKind !== 0;
        });
        var accountSubscription = self.accountId.subscribe(function () {
            self.account(null);
            self.accountChoices([]);
        });

        function failure(response) {
            var status = response && response.status;
            if (response && response.uploadUnavailable && status === 404) {
                return i18n.t("fansub.editor.uploadUnavailable");
            }
            var reasons = {
                "An approved submission for this exact release version is required.": "fansub.editor.needsApproval",
                "This release version has already been submitted for review.": "fansub.editor.alreadySubmitted",
                "This release version already has a submission.": "fansub.editor.alreadySubmitted",
                "This work unit already has a release for this locale.": "fansub.editor.duplicateRelease",
                "The release already has a page with this file name.": "fansub.editor.duplicatePage",
                "The release archive could not be created from the current pages.": "fansub.editor.invalidArchive",
                "The team is not eligible to submit translations.": "fansub.editor.teamIneligible",
                "The submitting team is not an active release participant.": "fansub.editor.teamNotParticipant",
                "This team is already assigned to this release.": "fansub.editor.teamAlreadyAdded",
                "The release delivery item is invalid.": "fansub.delivery.invalid",
                "The release requires at least one delivery file or link.": "fansub.delivery.requiredForPublication",
                "The release delivery file exceeds the configured size limit.": "fansub.editor.tooLarge"
            };
            if (status === 409 && response.data && reasons[response.data.reason]) {
                return i18n.t(reasons[response.data.reason]);
            }
            return i18n.t({
                400: "fansub.editor.invalid",
                401: "common.error.sessionExpired",
                403: "fansub.editor.denied",
                404: "fansub.editor.notFound",
                409: "fansub.editor.conflict",
                413: "fansub.editor.tooLarge",
                415: "fansub.editor.unsupported"
            }[status] || "fansub.editor.error");
        }
        function clearDetails() {
            self.release(null);
            self.detailsReady(false);
            self.pages([]);
            self.showDeletedPages(false);
            self.deliveries([]);
            self.showDeletedDeliveries(false);
            self.credits({ items: [], page: 1, pageCount: 0 });
            self.teams({ items: [], page: 1, pageCount: 0 });
            self.checklist({ items: [], page: 1, pageCount: 0 });
            self.progress(null);
            self.submitted(false);
            self.canPublishImmediately(false);
            self.teamChoices({ items: [], page: 1, pageCount: 0 });
            self.teamSearch("");
            self.participantSearch(""); self.checklistSearch(""); self.checklistFilter("");
            self.participantsFiltered(false);
            self.creditSearch(""); self.creditFilter("");
            participantSearch = ""; checklistSearch = ""; checklistFilter = ""; creditSearch = ""; creditFilter = "";
            self.checklistText("");
            self.editingChecklist(null);
            self.checklistCompleted(false);
            self.file(null);
            self.files([]);
            self.deliveryFiles([]);
            self.deliveryName("");
            self.deliveryAddress("");
            self.teamId("");
            self.selectedTeam(null);
            self.personName("");
            self.position("");
            self.scope("3");
            self.accountId("");
        }
        function setRelease(release) {
            var previous = self.release();
            if (!previous || previous.id !== release.id || previous.version !== release.version) {
                self.showDeletedDeliveries(false);
            }
            self.release(release);
            self.description(release.description);
        }
        function releaseFilters() {
            var filters = {};
            if (validRouteUnit) { filters.workUnitId = routeUnit; }
            if (self.showDeleted()) { filters.deleted = true; }
            return Object.keys(filters).length ? filters : null;
        }
        function check(response) {
            if (!response.ok) {
                var error = new Error(failure(response));
                error.stale = response.stale;
                error.status = response.status;
                error.uncertain = !response.stale && (!response.status || response.status >= 500);
                throw error;
            }
            return response.data;
        }
        function report(error, ticket) {
            if (!disposed && ticket === generation && !error.stale) {
                self.error(error.message || i18n.t("fansub.editor.error"));
            }
        }
        function loadDetails(release, ticket) {
            self.detailsReady(false);
            if (release.status !== 0) {
                self.pages([]);
                self.deliveries([]);
                self.showDeletedDeliveries(false);
                self.credits({ items: [], page: 1, pageCount: 0 });
                self.teams({ items: [], page: 1, pageCount: 0 });
                self.checklist({ items: [], page: 1, pageCount: 0 });
                self.progress(null);
                self.submitted(false);
                return Promise.resolve();
            }
            return Promise.all([
                self.supportsPages()
                    ? editor.pages(release.id, release.version, self.showDeletedPages()).then(check)
                    : Promise.resolve({ pages: [] }),
                editor.credits(release.id, release.version, 1, creditSearch, creditFilter).then(check),
                editor.teams(release.id, release.version, 1, participantSearch).then(check),
                editor.checklist(release.id, release.version, 1, checklistSearch, checklistFilter).then(check),
                self.supportsDeliveries()
                    ? editor.deliveries(release.id, release.version, self.showDeletedDeliveries()).then(check)
                    : Promise.resolve({ items: [] })
            ]).then(function (results) {
                if (!disposed && ticket === generation) {
                    self.pages(results[0].pages);
                    self.credits(results[1].credits);
                    self.teams(results[2].items);
                    self.checklist(results[3].items);
                    self.progress(results[3].progress);
                    self.submitted(results[3].isSubmitted);
                    self.canPublishImmediately(!!results[3].canPublishImmediately);
                    self.deliveries(results[4].items);
                    self.detailsReady(true);
                }
            });
        }
        function loadList(page, ticket, selectId) {
            var previous = self.release();
            function selectResult(match) {
                if (disposed || ticket !== generation) { return; }
                if (match) {
                    setRelease(match);
                    return loadDetails(match, ticket);
                }
                clearDetails();
            }
            return editor.releases(page, releaseFilters()).then(check).then(function (data) {
                if (disposed || ticket !== generation) {
                    return;
                }
                self.releases(data.items);
                if (selectId) {
                    var match = data.items.items.find(function (item) { return item.id === selectId; });
                    if (match) {
                        return selectResult(match);
                    }
                    if (previous && previous.id === selectId) {
                        var filters = releaseFilters() || {};
                        filters.workUnitId = previous.workUnitId;
                        filters.locale = previous.locale;
                        return editor.releases(1, filters)
                            .then(check).then(function (filtered) {
                                return selectResult(filtered.items.items.find(function (item) {
                                    return item.id === selectId;
                                }));
                            });
                    }
                    return selectResult(null);
                }
            });
        }
        function findCreated(id, filters, ticket) {
            return editor.releases(1, filters).then(check).then(function (data) {
                if (disposed || ticket !== generation) { return; }
                var result = data.items;
                var match = result.items.find(function (item) {
                    return typeof item.id === "string" && item.id.toLowerCase() === id.toLowerCase()
                        && typeof item.workUnitId === "string"
                        && item.workUnitId.toLowerCase() === filters.workUnitId.toLowerCase()
                        && item.locale === filters.locale && item.status === 0;
                });
                if (match) {
                    clearDetails();
                    setRelease(match);
                    return loadDetails(match, ticket).then(function () { return true; });
                }
                return false;
            });
        }
        function resolveRouteUnit(ticket) {
            if (disposed || ticket !== generation) { return Promise.resolve(); }
            return editor.workUnits(self.workSearch().trim(), 1).then(check).then(function (data) {
                if (disposed || ticket !== generation) { return; }
                var results = data.items;
                var match = results.items.find(function (item) {
                    return typeof item.id === "string" && item.id.toLowerCase() === routeUnit.toLowerCase()
                        && typeof item.name === "string" && item.name.trim()
                        && typeof item.workName === "string" && item.workName.trim()
                        && typeof item.intellectualPropertyName === "string" && item.intellectualPropertyName.trim();
                });
                if (match) {
                    self.chooseUnit(match);
                    self.routeMessage("");
                } else {
                    self.workChoices(results);
                    self.routeMessage(message("fansub.editor.linkedUnitUnavailable",
                        "The linked part was not found on this page. Browse the results or refine the search."));
                }
            });
        }
        function hasUnsavedDetails() {
            return self.release() && (self.description() !== self.release().description
                || self.file() || self.files().length || self.deliveryFiles().length || self.deliveryName().trim() || self.deliveryAddress().trim()
                || self.personName().trim() || self.position().trim()
                || self.accountId().trim() || self.checklistText().trim() || self.editingChecklist());
        }
        function run(action, after, readOnly, recoverConflict) {
            if (self.busy() || self.loading() || self.recoveryRequired()) {
                return Promise.resolve();
            }
            var ticket = generation;
            var completed = false;
            self.busy(true);
            self.error("");
            self.notice("");
            return Promise.resolve().then(function () {
                return disposed || ticket !== generation ? { ok: false, stale: true } : action();
            }).then(check, function (error) {
                if (!readOnly) { error.uncertain = true; }
                throw error;
            }).then(function (data) {
                completed = true;
                if (!disposed && ticket === generation && after) {
                    return after(data, ticket);
                }
            }).catch(function (error) {
                if (readOnly) { error.uncertain = false; }
                if (!readOnly && recoverConflict && error.status === 409 && !error.stale
                    && !disposed && ticket === generation) {
                    return Promise.resolve().then(function () { return recoverConflict(ticket); }).then(function () {
                        report(error, ticket);
                    }, function () {
                        self.recoveryRequired(true);
                        report(new Error(i18n.t("fansub.editor.refreshFailed")), ticket);
                    });
                }
                if (!readOnly && !disposed && ticket === generation && (completed || error.uncertain)) {
                    self.detailsReady(false);
                    self.recoveryRequired(true);
                }
                report(!readOnly && completed && !error.stale
                    ? new Error(i18n.t("fansub.editor.refreshFailed"))
                    : error.uncertain ? new Error(message("fansub.editor.mutationUncertain",
                        "The result is uncertain. Reload and verify before retrying.")) : error, ticket);
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.busy(false);
                }
            });
        }
        self.load = function (page, resolveUnit, discardConfirmed) {
            if (!resolveUnit && (self.busy() || self.loading())) { return Promise.resolve(); }
            if (!resolveUnit && !discardConfirmed && hasUnsavedDetails()
                && !window.confirm(i18n.t("fansub.properties.confirmDiscard"))) {
                return Promise.resolve();
            }
            var ticket = ++generation;
            clearDetails();
            self.releases({ items: [], page: 1, pageCount: 0 });
            self.error("");
            self.notice("");
            self.loading(true);
            self.busy(false);
            var lookup = Promise.resolve();
            var resume = Promise.resolve();
            if (resolveUnit && routeUnit && !validResume) {
                if (validRouteUnit) {
                    self.routeMessage(message("fansub.editor.findingLinkedUnit", "Finding the linked part..."));
                    lookup = resolveRouteUnit(ticket).catch(function (error) {
                        if (!disposed && ticket === generation && !error.stale) {
                            self.routeMessage(message("fansub.editor.linkedUnitUnavailable",
                                "The linked part is unavailable. Search for it instead."));
                        }
                    });
                } else {
                    self.routeMessage(message("fansub.editor.linkedUnitInvalid",
                        "The linked part is invalid. Search for it instead."));
                }
            }
            if (resolveUnit && wantsResume) {
                function resumeUnavailable() {
                    if (!disposed && ticket === generation) {
                        clearDetails();
                        self.error(message("fansub.editor.resumeUnavailable",
                            "The requested draft could not be reopened. Choose a release from the list."));
                    }
                }
                if (!validResume) {
                    resumeUnavailable();
                } else {
                    resume = findCreated(routeResume, { workUnitId: routeUnit, locale: resumeLocale }, ticket)
                        .then(function (found) {
                            if (!found) { resumeUnavailable(); return; }
                            if (disposed || ticket !== generation) { return; }
                            var name = searchHint(self.release().workUnitName);
                            if (!name.trim()) { return; }
                            self.workSearch(name);
                            self.routeMessage(message("fansub.editor.findingLinkedUnit", "Finding the linked part..."));
                            return resolveRouteUnit(ticket).catch(function (error) {
                                if (!disposed && ticket === generation && !error.stale) {
                                    self.routeMessage(message("fansub.editor.linkedUnitUnavailable",
                                        "The linked part is unavailable. Search for it instead."));
                                }
                            });
                        }).catch(function (error) {
                            if (!error.stale) { resumeUnavailable(); }
                        });
                }
            }
            var listError = null;
            return Promise.all([loadList(page, ticket).then(function () {
                if (!disposed && ticket === generation) {
                    self.createCanAcknowledge(self.createLocked());
                    self.recoveryRequired(false);
                }
            }).catch(function (error) {
                listError = error;
            }), lookup, resume]).then(function () {
                if (listError) { report(listError, ticket); }
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });
        };
        self.selectRelease = function (release) {
            if (self.busy() || self.loading() || !release || release.isDeleted) {
                return;
            }
            if (hasUnsavedDetails() && !window.confirm(i18n.t("fansub.properties.confirmDiscard"))) {
                return;
            }
            var ticket = ++generation;
            clearDetails();
            setRelease(release);
            self.error("");
            self.notice("");
            self.loading(true);
            return loadDetails(release, ticket).then(function () {
                if (!disposed && ticket === generation) { self.recoveryRequired(false); }
            }).catch(function (error) {
                report(error, ticket);
            }).finally(function () {
                if (!disposed && ticket === generation) {
                    self.loading(false);
                }
            });
        };
        self.toggleDeleted = function () {
            if (!self.canManageDeletedRecords() || self.busy() || self.loading()) {
                return Promise.resolve();
            }
            if (hasUnsavedDetails() && !window.confirm(i18n.t("fansub.properties.confirmDiscard"))) {
                return Promise.resolve();
            }
            self.showDeleted(!self.showDeleted());
            return self.load(1, false, true);
        };
        self.toggleDeletedPages = function () {
            var release = self.release();
            if (!self.canManageDeletedRecords() || !release || !self.isDraft() || !self.supportsPages()
                || !self.detailsReady() || self.busy() || self.loading() || self.recoveryRequired()) {
                return Promise.resolve();
            }
            var deleted = !self.showDeletedPages();
            self.showDeletedPages(deleted);
            self.pages([]);
            return run(function () { return editor.pages(release.id, release.version, deleted); }, function (data) {
                if (!Array.isArray(data.pages)) {
                    throw new Error(i18n.t("fansub.editor.invalid"));
                }
                self.pages(data.pages);
            }, true);
        };
        self.toggleDeletedDeliveries = function () {
            var release = self.release();
            var deleted = !self.showDeletedDeliveries();
            if (!release || !self.isDraft() || !self.supportsDeliveries() || !self.detailsReady()
                || self.busy() || self.loading() || self.recoveryRequired()
                || (deleted && !self.canManageDeletedRecords())) {
                return Promise.resolve();
            }
            self.showDeletedDeliveries(deleted);
            self.deliveries([]);
            return run(function () {
                return editor.deliveries(release.id, release.version, deleted);
            }, function (data) {
                if (!Array.isArray(data.items)) {
                    throw new Error(i18n.t("fansub.editor.invalid"));
                }
                self.deliveries(data.items);
            }, true);
        };
        self.previousReleases = function () { return self.load(self.releases().page - 1); };
        self.nextReleases = function () { return self.load(self.releases().page + 1); };
        self.findWorkUnits = function (page) {
            return run(function () { return editor.workUnits(self.workSearch().trim(), page); },
                function (data) { self.workChoices(data.items); }, true);
        };
        self.chooseUnit = function (unit) {
            self.unitId(unit.id);
            self.selectedUnit(unit);
            self.routeMessage("");
            self.workChoices({ items: [], page: 1, pageCount: 0 });
        };
        self.createRelease = function () {
            var selected = self.selectedUnit();
            if (self.showDeleted() || self.createLocked() || !selected
                || selected.id !== self.unitId() || !selectedLocale()) {
                return Promise.resolve();
            }
            var preserveDetails = !!hasUnsavedDetails();
            var createTicket = generation;
            var filters = { workUnitId: self.unitId().trim(), locale: selectedLocale() };
            return run(function () {
                return editor.create({ workUnitId: filters.workUnitId, locale: filters.locale,
                    description: self.newDescription() }).then(function (response) {
                    if (!disposed && createTicket === generation && !response.stale
                        && (!response.ok && (!response.status || response.status >= 500))) {
                        self.createLocked(true);
                        self.createCanAcknowledge(false);
                    }
                    return response;
                }, function (error) {
                    if (!disposed && createTicket === generation) {
                        self.createLocked(true);
                        self.createCanAcknowledge(false);
                    }
                    error.uncertain = true;
                    throw error;
                });
            }, function (data, ticket) {
                self.unitId(""); self.selectedUnit(null); self.locale(""); self.newDescription("");
                self.createLocked(false);
                self.createCanAcknowledge(false);
                if (preserveDetails) {
                    self.notice(message("fansub.editor.createdPreservingEdits",
                        "Draft created. Your current unsaved edits were kept; reload the release list to find the new draft."));
                    return;
                }
                function manualRecovery() {
                    if (!disposed && ticket === generation) {
                        self.notice(message("fansub.editor.createdManualRecovery",
                            "Draft created, but it could not be opened automatically. Reload the release list to find it."));
                    }
                }
                if (!data || typeof data.id !== "string" || !guid.test(data.id)) {
                    manualRecovery();
                    return;
                }
                return findCreated(data.id, filters, ticket).then(function (found) {
                    if (!disposed && ticket === generation && found) {
                        self.notice(message("fansub.editor.created", "Draft created and opened."));
                    } else {
                        manualRecovery();
                    }
                }).catch(function (error) {
                    if (!error.stale) { manualRecovery(); }
                });
            });
        };
        self.saveDescription = function () {
            var release = self.release();
            var editingPublished = release.status !== 0;
            return run(function () {
                return editor.update(release.id, { expectedVersion: release.version, description: self.description() });
            }, function (_, ticket) {
                return loadList(self.releases().page, ticket, release.id).then(function () {
                    if (editingPublished && !disposed && ticket === generation
                        && self.release() && self.release().id === release.id && self.isDraft()) {
                        self.notice(i18n.t("fansub.editor.revisionStarted"));
                    }
                });
            });
        };
        self.publish = function () {
            var release = self.release();
            return run(function () { return editor.publish(release.id, release.version); },
                function (_, ticket) { return loadList(self.releases().page, ticket, release.id); });
        };
        self.discard = function () {
            var release = self.release();
            if (!self.canDelete() || !release || !self.isDraft()
                || !window.confirm(i18n.t("fansub.editor.confirmDiscardDraft"))) {
                return Promise.resolve();
            }
            return run(function () { return editor.discard(release.id, release.version); },
                function (_, ticket) {
                    clearDetails();
                    setRelease(release);
                    return loadList(self.releases().page, ticket, release.id).then(function () {
                        if (!disposed && ticket === generation) {
                            self.notice(i18n.t("fansub.editor.draftDiscarded"));
                        }
                    });
                });
        };
        function changeReleaseLifecycle(action, item, confirmKey, noticeKey) {
            var deletedView = self.showDeleted();
            if (!item || self.busy() || self.loading() || self.recoveryRequired()
                || (deletedView
                    ? !self.canManageDeletedRecords() || !item.isDeleted
                    : !self.canDelete() || item.isDeleted || item.status !== 0)) {
                return Promise.resolve();
            }
            if (!Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0) {
                self.error(message("fansub.editor.lifecycleUnavailable",
                    "Lifecycle information is missing. Reload the release list before retrying."));
                return Promise.resolve();
            }
            if (self.release() && self.release().id === item.id && hasUnsavedDetails()
                && !window.confirm(i18n.t("fansub.properties.confirmDiscard"))) {
                return Promise.resolve();
            }
            if (confirmKey && !window.confirm(i18n.t(confirmKey))) {
                return Promise.resolve();
            }
            return run(function () {
                return editor[action](item.id, item.version, item.lifecycleToken);
            }, function (_, ticket) {
                if (self.release() && self.release().id === item.id) { clearDetails(); }
                return loadList(self.releases().page, ticket).then(function () {
                    if (!disposed && ticket === generation) {
                        self.notice(i18n.t(noticeKey));
                    }
                });
            }, false, function (ticket) {
                return loadList(self.releases().page, ticket);
            });
        }
        self.deleteRelease = function (item) {
            return changeReleaseLifecycle(
                "deleteRelease", item, "fansub.editor.confirmDeleteRelease", "fansub.editor.releaseDeleted");
        };
        self.restoreRelease = function (item) {
            return changeReleaseLifecycle("restoreRelease", item, null, "fansub.editor.releaseRestored");
        };
        self.hardDeleteRelease = function (item) {
            return changeReleaseLifecycle(
                "hardDeleteRelease", item, "fansub.editor.confirmHardDeleteRelease",
                "fansub.editor.releasePermanentlyDeleted");
        };
        self.selectFile = function (_, event) {
            var files = event.target.files;
            self.files([]);
            Array.prototype.forEach.call(files || [], function (file) {
                self.files.push(file);
            });
            self.file(self.files().length ? self.files()[0] : null);
            event.target.value = "";
        };
        self.removeFile = function (file) {
            self.files.remove(file);
            self.file(self.files().length ? self.files()[0] : null);
        };
        self.selectDeliveryFile = function (_, event) {
            Array.prototype.forEach.call(event.target.files || [], function (file) {
                self.deliveryFiles.push(file);
            });
            event.target.value = "";
        };
        self.removeDeliveryFile = function (file) {
            self.deliveryFiles.remove(file);
        };
        self.addDeliveryLink = function () {
            var release = self.release(), teamId = (self.teamId() || "").trim();
            var name = self.deliveryName().trim(), address = self.deliveryAddress().trim();
            if (!teamId || !name || !address) {
                self.error(i18n.t("fansub.delivery.invalid"));
                return Promise.resolve();
            }
            return run(function () { return editor.addDeliveryLink(release.id, release.version, teamId, name, address); },
                function (_, ticket) {
                    self.deliveryName(""); self.deliveryAddress("");
                    return loadDetails(release, ticket);
                });
        };
        function changeDeliveryLifecycle(action, item, confirmKey, noticeKey) {
            var release = self.release();
            var deleting = action === "deleteDelivery";
            if (!release || !item || self.deliveries().indexOf(item) === -1
                || self.busy() || self.loading() || !self.detailsReady() || !self.isDraft()
                || !self.supportsDeliveries() || self.recoveryRequired()
                || (deleting ? !self.canDelete() || self.showDeletedDeliveries()
                    : !self.canManageDeletedRecords() || !self.showDeletedDeliveries())) {
                return Promise.resolve();
            }
            if (!Number.isSafeInteger(item.version) || item.version < 1
                || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0) {
                self.error(message("fansub.editor.lifecycleUnavailable",
                    "Lifecycle information is missing. Reload the delivery list before retrying."));
                return Promise.resolve();
            }
            if (!window.confirm(i18n.t(confirmKey))) {
                return Promise.resolve();
            }
            return run(function () { return editor[action](release.id, release.version, item); }, function (_, ticket) {
                return loadList(self.releases().page, ticket, release.id).then(function () {
                    if (!disposed && ticket === generation) {
                        self.notice(i18n.t(noticeKey));
                    }
                });
            }, false, function (ticket) {
                return loadList(self.releases().page, ticket, release.id);
            });
        }
        self.deleteDelivery = function (item) {
            return changeDeliveryLifecycle(
                "deleteDelivery", item, "fansub.delivery.confirmRemove", "fansub.delivery.removed");
        };
        self.restoreDelivery = function (item) {
            return changeDeliveryLifecycle(
                "restoreDelivery", item, "fansub.delivery.confirmRestore", "fansub.delivery.restored");
        };
        self.hardDeleteDelivery = function (item) {
            return changeDeliveryLifecycle(
                "hardDeleteDelivery", item, "fansub.delivery.confirmHardDelete",
                "fansub.delivery.permanentlyDeleted");
        };
        self.upload = function (zip) {
            var release = self.release();
            var teamId = (self.teamId() || "").trim();
            var files = self.files().slice();
            if (self.showDeletedPages() || !release || !self.isDraft() || !self.supportsPages()
                || !files.length || !teamId) {
                self.error(i18n.t("fansub.editor.uploadRequired"));
                return Promise.resolve();
            }
            return run(function () {
                if (zip) {
                    return editor.upload(teamId, release.id, release.version, files[0], true);
                }
                function uploadNext(index) {
                    if (index >= files.length) {
                        return Promise.resolve({ ok: true });
                    }
                    return editor.upload(teamId, release.id, release.version, files[index], false)
                        .then(function (response) {
                            if (!response.ok) {
                                return response;
                            }
                            self.files.remove(files[index]);
                            if (self.files().length) {
                                self.file(self.files()[0]);
                            } else {
                                self.file(null);
                            }
                            return uploadNext(index + 1);
                        });
                }
                return uploadNext(0);
            }, function (_, ticket) {
                self.file(null);
                self.files([]);
                return loadDetails(release, ticket);
            });
        };
        self.movePage = function (page, delta) {
            if (self.showDeletedPages() || !self.release() || !self.isDraft() || !self.supportsPages()) {
                return Promise.resolve();
            }
            var release = self.release();
            var pages = self.pages().map(function (item) {
                return { id: item.id, expectedVersion: item.version };
            });
            var index = pages.findIndex(function (item) { return item.id === page.id; });
            var target = index + delta;
            if (index < 0 || target < 0 || target >= pages.length) {
                return Promise.resolve();
            }
            var other = pages[target];
            pages[target] = pages[index];
            pages[index] = other;
            return run(function () { return editor.reorder(release.id, release.version, pages); },
                function (_, ticket) { return loadDetails(release, ticket); });
        };
        function changePageLifecycle(action, page, confirmKey, noticeKey) {
            var release = self.release();
            var deleting = action === "deletePage";
            if (!release || !page || self.pages().indexOf(page) === -1
                || self.busy() || self.loading() || !self.detailsReady() || !self.isDraft()
                || !self.supportsPages() || self.recoveryRequired() || (deleting
                    ? !self.canDelete() || self.showDeletedPages()
                    : !self.canManageDeletedRecords() || !self.showDeletedPages())) {
                return Promise.resolve();
            }
            if (!page || !Number.isSafeInteger(page.version) || page.version < 1
                || !Number.isSafeInteger(page.lifecycleToken) || page.lifecycleToken < 0) {
                self.error(message("fansub.editor.lifecycleUnavailable",
                    "Lifecycle information is missing. Reload the page list before retrying."));
                return Promise.resolve();
            }
            if (confirmKey && !window.confirm(i18n.t(confirmKey))) {
                return Promise.resolve();
            }
            return run(function () { return editor[action](release.id, release.version, page); }, function (_, ticket) {
                return loadList(self.releases().page, ticket, release.id).then(function () {
                    if (!disposed && ticket === generation) {
                        self.notice(i18n.t(noticeKey));
                    }
                });
            }, false, function (ticket) {
                return loadList(self.releases().page, ticket, release.id);
            });
        }
        self.deletePage = function (page) {
            return changePageLifecycle(
                "deletePage", page, "fansub.editor.confirmRemovePage", "fansub.editor.pageDeleted");
        };
        self.restorePage = function (page) {
            return changePageLifecycle(
                "restorePage", page, "fansub.editor.confirmRestorePage", "fansub.editor.pageRestored");
        };
        self.hardDeletePage = function (page) {
            return changePageLifecycle(
                "hardDeletePage", page, "fansub.editor.confirmHardDeletePage",
                "fansub.editor.pagePermanentlyDeleted");
        };
        self.findAccount = function () {
            var query = self.accountId().trim();
            if (query.length < 2) {
                self.error(i18n.t("fansub.editor.searchLength"));
                return Promise.resolve();
            }
            return run(function () { return editor.accounts(query); }, function (data) {
                if (self.accountId().trim() === query) {
                    self.accountChoices(data.items);
                }
            }, true);
        };
        self.chooseAccount = function (account) {
            self.accountId(account.label);
            self.account({ id: account.id, displayName: account.label });
        };
        self.findTeams = function (page) {
            return run(function () { return editor.teamChoices(self.teamSearch().trim(), page); },
                function (data) { self.teamChoices(data.items); }, true);
        };
        self.addTeam = function (team) {
            var release = self.release();
            return run(function () { return editor.addTeam(release.id, release.version, team); },
                function (_, ticket) { return loadDetails(release, ticket); });
        };
        self.deleteTeam = function (team) {
            var release = self.release();
            if (!window.confirm(i18n.t("fansub.editor.confirmRemoveTeam"))) {
                return Promise.resolve();
            }
            return run(function () { return editor.deleteTeam(release.id, release.version, team); },
                function (_, ticket) {
                    if (self.teamId() === team.teamId) { self.teamId(""); }
                    return loadDetails(release, ticket);
                });
        };
        self.searchParticipants = function () {
            var search = self.participantSearch().trim();
            var release = self.release();
            return run(function () { return editor.teams(release.id, release.version, 1, search); },
                function (data) { participantSearch = search; self.participantsFiltered(!!search); self.teams(data.items); }, true);
        };
        self.teamPage = function (page) {
            var release = self.release();
            return run(function () { return editor.teams(release.id, release.version, page, participantSearch); },
                function (data) { self.teams(data.items); }, true);
        };
        self.submit = function () {
            var release = self.release();
            if (self.submitted()) {
                return self.publish();
            }
            var teamId = (self.teamId() || "").trim();
            if (!teamId) {
                self.error(i18n.t("fansub.editor.uploadRequired"));
                return Promise.resolve();
            }
            if (self.files().length) {
                self.error(i18n.t("fansub.editor.pendingPageUpload"));
                return Promise.resolve();
            }
            if (self.deliveryName().trim() || self.deliveryAddress().trim()) {
                self.error(i18n.t("fansub.delivery.pendingLink"));
                return Promise.resolve();
            }
            var ticket = generation;
            return run(function () {
                function uploadNext() {
                    if (disposed || generation !== ticket) {
                        return Promise.resolve({ ok: false, stale: true });
                    }
                    var file = self.deliveryFiles()[0];
                    if (!file) {
                        return editor.complete(release.id, release.version, teamId);
                    }
                    return editor.uploadDelivery(teamId, release.id, release.version, file).then(function (response) {
                        if (!response.ok && response.status === 404) {
                            response.uploadUnavailable = true;
                        }
                        if (!response.ok) { return response; }
                        if (disposed || generation !== ticket) {
                            return { ok: false, stale: true };
                        }
                        self.deliveryFiles.remove(file);
                        self.notice(i18n.t("fansub.delivery.uploadedBeforeCompletion"));
                        return editor.deliveries(release.id, release.version).then(function (refreshed) {
                            if (!refreshed.ok) { return refreshed; }
                            if (disposed || generation !== ticket) {
                                return { ok: false, stale: true };
                            }
                            self.deliveries(refreshed.data.items);
                            return uploadNext();
                        });
                    });
                }
                return uploadNext();
            }, function (result, ticket) {
                if (!result || typeof result.published !== "boolean") {
                    throw new Error(i18n.t("fansub.editor.refreshFailed"));
                }
                if (result.published) {
                    return loadList(self.releases().page, ticket, release.id).then(function () {
                        if (!disposed && ticket === generation) {
                            self.notice(i18n.t("fansub.editor.publishedNow"));
                        }
                    });
                }
                self.submitted(true);
                return loadDetails(release, ticket).then(function () {
                    if (!disposed && ticket === generation) {
                        self.notice(i18n.t("fansub.editor.submitted"));
                    }
                });
            });
        };
        self.editChecklist = function (item) {
            self.editingChecklist(item);
            self.checklistText(item.text);
            self.checklistCompleted(item.completed);
        };
        self.cancelChecklist = function () {
            self.editingChecklist(null);
            self.checklistText("");
            self.checklistCompleted(false);
        };
        self.saveChecklist = function () {
            var release = self.release();
            var item = self.editingChecklist();
            var draft = { releaseVersion: release.version, text: self.checklistText().trim(),
                locale: item ? item.locale : release.locale, completed: self.checklistCompleted() };
            if (item) {
                draft.expectedVersion = item.version;
            }
            return run(function () { return editor.saveChecklist(release.id, item, draft); },
                function (_, ticket) {
                    self.cancelChecklist();
                    return loadDetails(release, ticket);
                });
        };
        self.deleteChecklist = function (item) {
            var release = self.release();
            if (!window.confirm(i18n.t("fansub.editor.confirmRemoveChecklist"))) {
                return Promise.resolve();
            }
            return run(function () { return editor.deleteChecklist(release.id, release.version, item); },
                function (_, ticket) { self.cancelChecklist(); return loadDetails(release, ticket); });
        };
        self.checklistPage = function (page) {
            var release = self.release();
            return run(function () { return editor.checklist(release.id, release.version, page, checklistSearch, checklistFilter); },
                function (data) {
                    self.checklist(data.items);
                    self.progress(data.progress);
                    self.submitted(data.isSubmitted);
                    self.canPublishImmediately(!!data.canPublishImmediately);
                }, true);
        };
        self.searchChecklist = function () {
            var release = self.release();
            var search = self.checklistSearch().trim();
            var filter = self.checklistFilter();
            return run(function () { return editor.checklist(release.id, release.version, 1, search, filter); },
                function (data) {
                    checklistSearch = search; checklistFilter = filter;
                    self.checklist(data.items); self.progress(data.progress); self.submitted(data.isSubmitted);
                    self.canPublishImmediately(!!data.canPublishImmediately);
                }, true);
        };
        self.addCredit = function () {
            var release = self.release();
            if (self.accountId().trim() && !self.account()) {
                self.error(i18n.t("fansub.editor.selectAccount"));
                return Promise.resolve();
            }
            var scope = Number(self.scope());
            var owner = [release.intellectualPropertyId, release.workId, release.workUnitId, release.id][scope];
            return run(function () {
                return editor.addCredit(release.id, {
                    releaseVersion: release.version, ownerId: owner, scope: scope,
                    personName: self.personName().trim(), position: self.position().trim(),
                    accountId: self.account() ? self.account().id : null
                });
            }, function (_, ticket) {
                self.personName(""); self.position(""); self.accountId("");
                return loadCredits(1, ticket);
            });
        };
        function loadCredits(page, ticket) {
            var release = self.release();
            return editor.credits(release.id, release.version, page, creditSearch, creditFilter).then(check).then(function (data) {
                if (!disposed && ticket === generation) {
                    self.credits(data.credits);
                }
            });
        }
        self.searchCredits = function () {
            var release = self.release();
            var search = self.creditSearch().trim();
            var filter = self.creditFilter();
            return run(function () { return editor.credits(release.id, release.version, 1, search, filter); },
                function (data) { creditSearch = search; creditFilter = filter; self.credits(data.credits); }, true);
        };
        self.creditPage = function (page) {
            if (self.busy() || self.loading()) {
                return;
            }
            var ticket = generation;
            self.loading(true);
            return loadCredits(page, ticket).catch(function (error) { report(error, ticket); })
                .finally(function () {
                    if (!disposed && ticket === generation) {
                        self.loading(false);
                    }
                });
        };
        self.deleteCredit = function (credit) {
            if (!window.confirm(i18n.t("fansub.editor.confirmRemoveCredit"))) {
                return Promise.resolve();
            }
            return run(function () { return editor.deleteCredit(credit.id); },
                function (_, ticket) { return loadCredits(self.credits().page, ticket); });
        };
        function resetSession() {
            self.showDeleted(false);
            self.createLocked(false); self.createCanAcknowledge(false);
            self.unitId(""); self.locale(""); self.newDescription(""); self.description("");
            self.workSearch(validRouteUnit ? routeHint : ""); self.selectedUnit(null);
            self.workChoices({ items: [], page: 1, pageCount: 0 });
            self.teamId(""); self.personName(""); self.position(""); self.scope("3");
            self.load(1, true);
        }
        self.navigateTeams = function () {
            return !self.busy() && !self.loading()
                && (!(hasUnsavedDetails() || selectedLocale() || self.newDescription().trim())
                    || window.confirm(i18n.t("fansub.properties.confirmDiscard")));
        };
        self.navigateCatalog = self.navigateTeams;
        self.teamsHref = function () {
            var release = self.release();
            var href = "#/manage/fansub/teams?fromUnit=" + encodeURIComponent(release.workUnitId)
                + "&fromRelease=" + encodeURIComponent(release.id)
                + "&fromLocale=" + encodeURIComponent(release.locale);
            if (self.catalogBackUrl && validGuid(release.workUnitId)
                && release.workUnitId.toLowerCase() === routeUnit.toLowerCase()) {
                href += "&returnPropertyId=" + encodeURIComponent(returnPropertyId)
                    + "&returnWorkId=" + encodeURIComponent(returnWorkId)
                    + "&returnPropertyName=" + encodeURIComponent(returnPropertyName)
                    + "&returnWorkName=" + encodeURIComponent(returnWorkName);
            }
            return href;
        };
        self.acknowledgeCreate = function () {
            if (!self.busy() && !self.loading() && self.createCanAcknowledge()
                && window.confirm(message("fansub.editor.confirmCheckedReleases",
                    "Have you checked all release list pages for the draft before trying again?"))) {
                self.createLocked(false);
                self.createCanAcknowledge(false);
            }
        };
        var sessionSubscription = session.generation.subscribe(resetSession);
        var grantsSubscription = session.grants.subscribe(resetSession);
        var localeSubscription = contentLocale.current.subscribe(resetSession);
        self.dispose = function () {
            disposed = true;
            generation++;
            sessionSubscription.dispose();
            grantsSubscription.dispose();
            localeSubscription.dispose();
            accountSubscription.dispose();
            teamSubscription.dispose();
            self.teamOptions.dispose();
            self.canDelete.dispose();
            self.canManageDeletedRecords.dispose();
            self.canManageTeams.dispose();
            self.canReturnToCatalog.dispose();
            self.isDraft.dispose();
            self.localeOptions.dispose();
            self.hasLocaleOptions.dispose();
            self.hasLocale.dispose();
        };
        self.load(1, true);
    }

    return { viewModel: ReleaseEditor, template: template };
});
