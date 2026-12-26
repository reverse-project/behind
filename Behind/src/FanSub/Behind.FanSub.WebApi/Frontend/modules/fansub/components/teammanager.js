define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/teammanager",
    "text!modules/fansub/components/teammanager.html"],
function (ko, i18n, session, contentLocale, api, template) {
    function TeamManager(params) {
        var self = this, generation = 0, accountSelectionGeneration = 0, accountListGeneration = 0;
        var accountSearchGeneration = 0, disposed = false, appliedSearch = "";
        var appliedLinkSearch = "", appliedLinkStatus = "";
        var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
        var unit = params && ko.unwrap(params.fromUnit);
        var release = params && ko.unwrap(params.fromRelease);
        var fromLocale = params && ko.unwrap(params.fromLocale);
        var returnPropertyId = params && ko.unwrap(params.returnPropertyId);
        var returnWorkId = params && ko.unwrap(params.returnWorkId);
        var returnPropertyName = params && ko.unwrap(params.returnPropertyName);
        var returnWorkName = params && ko.unwrap(params.returnWorkName);
        var validReturn = typeof unit === "string" && unit.length === 36 && guid.test(unit)
            && typeof release === "string" && release.length === 36 && guid.test(release)
            && typeof fromLocale === "string" && fromLocale.length <= 16
            && !!fromLocale && fromLocale === fromLocale.trim();
        self.backUrl = "#/manage/fansub/releases";
        if (validReturn) {
            try {
                self.backUrl = "#/manage/fansub/releases/unit/" + encodeURIComponent(unit)
                    + "?resume=" + encodeURIComponent(release) + "&locale=" + encodeURIComponent(fromLocale);
                if (typeof returnPropertyId === "string" && returnPropertyId.length === 36 && guid.test(returnPropertyId)
                    && returnPropertyId !== "00000000-0000-0000-0000-000000000000"
                    && typeof returnWorkId === "string" && returnWorkId.length === 36 && guid.test(returnWorkId)
                    && returnWorkId !== "00000000-0000-0000-0000-000000000000") {
                    self.backUrl += "&" + new URLSearchParams({
                        returnPropertyId: returnPropertyId,
                        returnWorkId: returnWorkId,
                        returnPropertyName: typeof returnPropertyName === "string" ? returnPropertyName.slice(0, 200) : "",
                        returnWorkName: typeof returnWorkName === "string" ? returnWorkName.slice(0, 200) : ""
                    }).toString();
                }
            } catch (error) {
                if (!(error instanceof URIError)) { throw error; }
            }
        }
        var texts = {
            denied: ["fansub.teams.denied", "Team management permission is required."],
            error: ["fansub.teams.error", "Could not load teams. Try again."],
            invalid: ["fansub.teams.invalid", "Check the required fields and their limits."],
            memberInvalid: ["fansub.teams.memberInvalid", "Enter a unique member name of at most 120 characters."],
            conflict: ["fansub.teams.conflict", "This team changed. Reload and review the current version before saving."],
            missing: ["fansub.teams.missing", "This team is no longer available. Reload the list before continuing."],
            rejected: ["fansub.teams.rejected", "The server rejected this team. Check the fields, short code and logo."],
            uncertain: ["fansub.teams.uncertain", "The save may have succeeded. Reload and check before trying again."],
            refreshFailed: ["fansub.teams.refreshFailed", "Saved, but the list could not be refreshed. Reload before continuing."],
            saved: ["fansub.teams.saved", "Team saved."],
            logoChoose: ["fansub.teams.logoChoose", "Choose a team logo"],
            logoClear: ["fansub.teams.logoClear", "Clear logo selection"],
            logoUpload: ["fansub.teams.logoUpload", "Upload or replace logo"],
            logoRemove: ["fansub.teams.logoRemove", "Remove logo"],
            logoRequired: ["fansub.teams.logoRequired", "Choose a non-empty image file first."],
            logoSaveText: ["fansub.teams.logoSaveText", "Save profile changes before uploading or removing a logo."],
            logoTooLarge: ["fansub.teams.logoTooLarge", "The logo exceeds the configured image size limit."],
            logoUnsupported: ["fansub.teams.logoUnsupported", "Choose a supported, valid image."],
            logoInvalid: ["fansub.teams.logoInvalid", "The logo upload request is invalid."],
            logoUploaded: ["fansub.teams.logoUploaded", "Team logo uploaded."],
            logoRemoved: ["fansub.teams.logoRemoved", "Team logo removed."],
            logoRemoveConfirm: ["fansub.teams.logoRemoveConfirm", "Remove this team's logo?"],
            noLogo: ["fansub.teams.noLogo", "No team logo"],
            reloadRequired: ["fansub.teams.reloadRequired", "Session, permissions or content language changed. Search / reload to continue."],
            discard: ["fansub.teams.confirmDiscard", "Discard unsaved team changes?"],
            confirmDelete: ["fansub.teams.confirmDelete", "Delete this team?"],
            confirmRestore: ["fansub.teams.confirmRestore", "Restore this team?"],
            confirmHardDelete: ["fansub.teams.confirmHardDelete", "Permanently delete this team? This cannot be undone."],
            lifecycleSaved: ["fansub.teams.lifecycleSaved", "The team lifecycle was updated."],
            lifecycleConflict: ["fansub.teams.lifecycleConflict", "This team changed. Reload the list and review its current state."],
            lifecycleRejected: ["fansub.teams.lifecycleRejected", "This team cannot be permanently deleted because it is still referenced."],
            lifecycleMissing: ["fansub.teams.lifecycleMissing", "This team is no longer available. Reload the list."],
            lifecycleError: ["fansub.teams.lifecycleError", "The team could not be changed. Reload the list and try again."],
            lifecycleUncertain: ["fansub.teams.lifecycleUncertain", "The change may have succeeded. Reload the list before trying again."],
            accountSearchInvalid: ["fansub.teams.accountSearchInvalid", "Enter at least 2 and at most 100 characters to search accounts."],
            accountSearchError: ["fansub.teams.accountSearchError", "Account search failed. Try again."],
            accountDenied: ["fansub.teams.accountDenied", "Team account management permission is required."],
            accountError: ["fansub.teams.accountError", "Team account links could not be loaded."],
            accountConflict: ["fansub.teams.accountConflict", "The team or account link changed. Reload the selected team and try again."],
            accountMissing: ["fansub.teams.accountMissing", "The team, account, or account link is no longer available."],
            accountRejected: ["fansub.teams.accountRejected", "The account assignment was rejected. Check the roster and account."],
            accountUncertain: ["fansub.teams.accountUncertain", "The change may have succeeded. The account list was reloaded; check it before retrying."],
            accountMemberRequired: ["fansub.teams.accountMemberRequired", "Select a roster entry before assigning an account."],
            accountAssigned: ["fansub.teams.accountAssigned", "Account access was assigned immediately."],
            accountRemoved: ["fansub.teams.accountRemoved", "Account access was removed immediately."],
            accountRemoveConfirm: ["fansub.teams.accountRemoveConfirm", "Remove this account's access immediately? Existing release credits and history will remain."],
            accountStatusPending: ["fansub.teams.accountStatusPending", "Pending"],
            accountStatusApproved: ["fansub.teams.accountStatusApproved", "Approved"],
            accountStatusRejected: ["fansub.teams.accountStatusRejected", "Rejected"],
            accountStatusRemovalPending: ["fansub.teams.accountStatusRemovalPending", "Removal requested"],
            accountStatusRemoved: ["fansub.teams.accountStatusRemoved", "Removed"]
        };
        function translate(which) { var text = texts[which]; return i18n.tOr(text[0], text[1]); }
        function emptyPage() { return { items: [], page: 1, pageCount: 0, total: 0 }; }
        self.t = i18n.t;
        self.memberStatusOptions = ko.pureComputed(function () {
            return [
                { value: "Active", label: i18n.tOr("fansub.teams.memberActive", "Active") },
                { value: "Inactive", label: i18n.tOr("fansub.teams.memberInactive", "Inactive") }
            ];
        });
        self.search = ko.observable("");
        self.items = ko.observable(emptyPage());
        self.showDeleted = ko.observable(false);
        self.selected = ko.observable(null);
        self.fullName = ko.observable("");
        self.shortCode = ko.observable("");
        self.members = ko.observableArray([]);
        self.newMember = ko.observable("");
        self.description = ko.observable("");
        self.websiteUrl = ko.observable("");
        self.logoId = ko.observable("");
        self.logoFile = ko.observable(null);
        self.ready = ko.observable(false);
        self.busy = ko.observable(false);
        self.errorKey = ko.observable("");
        self.noticeKey = ko.observable("");
        self.accountLinks = ko.observable(emptyPage());
        self.accountLinkSearch = ko.observable("");
        self.accountLinkStatus = ko.observable("");
        self.accountLinksReady = ko.observable(false);
        self.accountLinksBusy = ko.observable(false);
        self.accountMutationBusy = ko.observable(false);
        self.accountLinksErrorKey = ko.observable("");
        self.accountNoticeKey = ko.observable("");
        self.accountSearchQuery = ko.observable("");
        self.accountSearchResults = ko.observableArray([]);
        self.accountSearchCompleted = ko.observable(false);
        self.accountSearchBusy = ko.observable(false);
        self.accountSearchErrorKey = ko.observable("");
        self.accountMemberIndex = ko.observable(null);
        self.error = ko.pureComputed(function () { return self.errorKey() ? translate(self.errorKey()) : ""; });
        self.notice = ko.pureComputed(function () { return self.noticeKey() ? translate(self.noticeKey()) : ""; });
        self.accountLinksError = ko.pureComputed(function () {
            return self.accountLinksErrorKey() ? translate(self.accountLinksErrorKey()) : "";
        });
        self.accountSearchError = ko.pureComputed(function () {
            return self.accountSearchErrorKey() ? translate(self.accountSearchErrorKey()) : "";
        });
        self.accountNotice = ko.pureComputed(function () {
            return self.accountNoticeKey() ? translate(self.accountNoticeKey()) : "";
        });
        self.canWrite = ko.pureComputed(function () { return session.hasGrant("FanSubTeamManagement.Write"); });
        self.canDelete = ko.pureComputed(function () { return session.hasGrant("FanSubTeamManagement.Delete"); });
        self.canRestore = ko.pureComputed(function () { return session.hasGrant("RawDatabase.Manage"); });
        self.canModerate = ko.pureComputed(function () {
            return session.hasGrant("FanSubTeamRegistrationModeration.Manage");
        });
        self.accountMemberOptions = ko.pureComputed(function () {
            return self.members().filter(function (member) {
                return member.status === "Active" || member.status === 0;
            }).map(function (member, index) {
                var originalIndex = self.members().indexOf(member);
                return { name: member.name, index: originalIndex };
            });
        });
        self.canManageAccountLinks = ko.pureComputed(function () {
            return !!self.selected() && self.ready() && self.canWrite() && !self.busy()
                && self.accountLinksReady() && !self.accountLinksBusy() && !self.accountMutationBusy()
                && !self.accountSearchBusy() && !profileDirty();
        });
        self.logoPreviewUrl = ko.pureComputed(function () {
            var item = self.selected(), logoId = self.logoId();
            return item && logoId ? api.logoUrl(item.id, logoId) : "";
        });
        self.profileDirty = ko.pureComputed(function () { return profileDirty(); });
        self.accountStatusText = function (status) {
            var key = {
                Pending: "accountStatusPending",
                Approved: "accountStatusApproved",
                Rejected: "accountStatusRejected",
                RemovalPending: "accountStatusRemovalPending",
                Removed: "accountStatusRemoved"
            }[status];
            return key ? translate(key) : status;
        };
        self.isHistoricalApproval = function (link) {
            var selected = self.selected();
            return !!selected && link.teamVersion < selected.version
                && ["Approved", "RemovalPending"].indexOf(link.status) >= 0;
        };
        self.accountLinkStatuses = ko.pureComputed(function () {
            return [{ value: "", label: i18n.tOr("fansub.registrationReview.all", "All statuses") }]
                .concat(["Pending", "Approved", "Rejected", "RemovalPending", "Removed"].map(function (status, index) {
                    return { value: String(index), label: self.accountStatusText(status) };
                }));
        });
        self.accountLinkIsAssigned = function (account) {
            var selected = self.selected();
            return self.accountLinks().items.some(function (link) {
                return selected && link.teamVersion === selected.version && link.accountId === account.id
                    && ["Approved", "RemovalPending"].indexOf(link.status) >= 0;
            });
        };
        function clearAccountState() {
            accountSelectionGeneration++; accountListGeneration++; accountSearchGeneration++;
            self.accountLinks(emptyPage()); self.accountLinksReady(false);
            self.accountLinkSearch(""); self.accountLinkStatus("");
            appliedLinkSearch = ""; appliedLinkStatus = "";
            self.accountLinksBusy(false); self.accountMutationBusy(false);
            self.accountLinksErrorKey(""); self.accountNoticeKey("");
            self.accountSearchQuery(""); self.accountSearchResults([]);
            self.accountSearchCompleted(false);
            self.accountSearchBusy(false); self.accountSearchErrorKey("");
            self.accountMemberIndex(null);
        }
        function clearForm() {
            clearAccountState();
            self.selected(null);
            self.fullName(""); self.shortCode(""); self.members([]); self.newMember(""); self.description("");
            self.websiteUrl(""); self.logoId(""); self.logoFile(null);
        }
        function normalizeMember(member) {
            if (typeof member === "string") {
                return { name: member, status: "Active" };
            }
            var status = member.status === "Inactive" || member.status === 1 ? "Inactive" : "Active";
            return { name: member.name, status: status };
        }
        function memberSignature(members) {
            return JSON.stringify(members.map(normalizeMember).map(function (member) {
                return { name: member.name, status: member.status };
            }));
        }
        function listedMembers(item) {
            return item.members.map(function (member, index) {
                return normalizeMember(typeof member === "string"
                    ? { name: member, status: item.memberStatuses && item.memberStatuses[index] !== undefined
                        ? item.memberStatuses[index] : "Active" }
                    : member);
            });
        }
        function profileDirty() {
            var item = self.selected();
            return item ? self.fullName() !== item.fullName || self.shortCode() !== item.shortCode
                || self.newMember().trim() || self.members().length !== item.members.length
                || memberSignature(self.members()) !== memberSignature(listedMembers(item))
                || self.description() !== item.description
                || self.websiteUrl() !== (item.websiteUrl || "")
                : !!(self.fullName() || self.shortCode() || self.members().length || self.newMember().trim()
                    || self.description() || self.websiteUrl());
        }
        function dirty() {
            var item = self.selected();
            return profileDirty() || self.logoFile() !== null
                || self.logoId() !== (item && item.logoId || "");
        }
        function mayDiscard() { return !dirty() || window.confirm(translate("discard")); }
        function beforeUnload(event) {
            if (self.busy() || dirty()) { event.preventDefault(); event.returnValue = ""; return ""; }
        }
        function onLink(event) {
            if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) { return; }
            var link = event.target.closest && event.target.closest("a[href]");
            if (!link || link.hasAttribute("download") || (link.target && link.target !== "_self")) { return; }
            var target;
            try { target = new URL(link.href, window.location.href); } catch (error) { return; }
            var here = window.location;
            if (target.origin === here.origin && target.pathname === here.pathname && target.search === here.search
                && target.hash && target.hash !== here.hash && !self.canLeave()) {
                event.preventDefault(); event.stopImmediatePropagation();
            }
        }
        window.addEventListener("beforeunload", beforeUnload);
        document.addEventListener("click", onLink, true);
        function reset() {
            generation++;
            self.busy(false); self.ready(false); self.items(emptyPage()); clearForm();
            self.errorKey(self.canWrite() ? "" : "denied");
            self.noticeKey(self.canWrite() ? "reloadRequired" : "");
        }
        function failure(response) {
            if (response.status === 409) {
                return response.data && response.data.reason === "version-conflict" ? "conflict" : "rejected";
            }
            return response.status === 401 || response.status === 403 ? "denied"
                : response.status === 404 ? "missing" : response.status === 400 ? "invalid" : "error";
        }
        function accountFailure(response) {
            if (response.status === 409) {
                return response.data && response.data.reason === "version-conflict"
                    ? "accountConflict" : "accountRejected";
            }
            return response.status === 401 || response.status === 403 ? "accountDenied"
                : response.status === 404 ? "accountMissing"
                    : response.status === 400 ? "accountRejected" : "accountError";
        }
        function loadAccountLinks(page) {
            var team = self.selected();
            if (!team || !self.canWrite()) { return Promise.resolve(); }
            var selectionTicket = accountSelectionGeneration;
            var requestTicket = ++accountListGeneration;
            self.accountLinksBusy(true); self.accountLinksReady(false);
            self.accountLinksErrorKey(""); self.accountNoticeKey("");
            return Promise.resolve().then(function () {
                return api.listAccountLinks(team.id, page, appliedLinkSearch, appliedLinkStatus);
            }).then(function (response) {
                if (disposed || selectionTicket !== accountSelectionGeneration
                    || requestTicket !== accountListGeneration) { return; }
                if (!response.ok || response.stale) {
                    self.accountLinks(emptyPage());
                    self.accountLinksErrorKey(response.stale ? "accountError" : accountFailure(response));
                    return;
                }
                var targetPage = Math.max(1, response.data.links.pageCount);
                if (page > targetPage) { return loadAccountLinks(targetPage); }
                self.accountLinks(response.data.links); self.accountLinksReady(true);
            }).catch(function () {
                if (!disposed && selectionTicket === accountSelectionGeneration
                    && requestTicket === accountListGeneration) {
                    self.accountLinks(emptyPage()); self.accountLinksErrorKey("accountError");
                }
            }).finally(function () {
                if (!disposed && selectionTicket === accountSelectionGeneration
                    && requestTicket === accountListGeneration) {
                    self.accountLinksBusy(false);
                }
            });
        }
        function refreshAfterAccountMutation(page, selectionTicket, key, isNotice) {
            return loadAccountLinks(page).then(function () {
                if (disposed || selectionTicket !== accountSelectionGeneration) { return; }
                if (isNotice) { self.accountNoticeKey(key); }
                else { self.accountLinksErrorKey(key); }
            });
        }
        function mutateAccountLink(action, noticeKey) {
            if (!self.canManageAccountLinks() || !self.accountLinksReady()) { return Promise.resolve(); }
            var selectionTicket = accountSelectionGeneration;
            var page = self.accountLinks().page;
            self.accountMutationBusy(true);
            self.accountLinksErrorKey(""); self.accountNoticeKey("");
            accountListGeneration++;
            return Promise.resolve().then(action).then(function (response) {
                if (disposed || selectionTicket !== accountSelectionGeneration) { return; }
                if (response.stale || response.status === 0 || response.status >= 500) {
                    return refreshAfterAccountMutation(page, selectionTicket, "accountUncertain", false);
                }
                if (!response.ok) {
                    var key = accountFailure(response);
                    if (key === "accountConflict" || key === "accountMissing") {
                        return refreshAfterAccountMutation(page, selectionTicket, key, false);
                    }
                    self.accountLinksErrorKey(key);
                    return;
                }
                self.accountSearchResults([]);
                return refreshAfterAccountMutation(page, selectionTicket, noticeKey, true);
            }).catch(function () {
                if (!disposed && selectionTicket === accountSelectionGeneration) {
                    return refreshAfterAccountMutation(page, selectionTicket, "accountUncertain", false)
                        .catch(function () {
                            if (!disposed && selectionTicket === accountSelectionGeneration) {
                                self.accountLinksErrorKey("accountUncertain");
                            }
                        });
                }
            }).finally(function () {
                if (!disposed && selectionTicket === accountSelectionGeneration) {
                    self.accountMutationBusy(false);
                }
            });
        }
        function refresh(page, ticket, afterMutation) {
            return Promise.resolve().then(function () {
                return api.list(page, appliedSearch, self.showDeleted());
            }).then(function (response) {
                if (disposed || generation !== ticket) { return; }
                if (!response.ok || response.stale) {
                    self.items(emptyPage()); self.ready(false); self.noticeKey("");
                    self.errorKey(afterMutation ? "refreshFailed" : response.stale ? "error" : failure(response));
                    return;
                }
                var targetPage = Math.max(1, response.data.items.pageCount);
                if (page > targetPage) { return refresh(targetPage, ticket, afterMutation); }
                if (!response.data.items.items.every(function (item) {
                    return item && item.isDeleted === self.showDeleted()
                        && Number.isSafeInteger(item.version) && item.version > 0
                        && Number.isSafeInteger(item.lifecycleToken) && item.lifecycleToken >= 0;
                })) {
                    throw new Error("Invalid team lifecycle list response.");
                }
                self.items(response.data.items); self.ready(true);
            }).catch(function () {
                if (!disposed && generation === ticket) {
                    self.items(emptyPage()); self.ready(false); self.noticeKey("");
                    self.errorKey(afterMutation ? "refreshFailed" : "error");
                }
            });
        }
        function load(page) {
            var ticket = ++generation;
            self.ready(false); self.items(emptyPage()); clearForm(); self.errorKey(""); self.noticeKey("");
            if (self.showDeleted() && !self.canRestore()) { self.showDeleted(false); }
            if (!self.canWrite()) { self.busy(false); self.errorKey("denied"); return Promise.resolve(); }
            self.busy(true);
            return refresh(page, ticket, false).finally(function () {
                if (!disposed && ticket === generation) { self.busy(false); }
            });
        }
        self.find = function () {
            if (self.busy() || !mayDiscard()) { return Promise.resolve(); }
            appliedSearch = self.search().trim();
            return load(1);
        };
        self.toggleDeleted = function () {
            if (self.busy() || !self.canRestore() || !mayDiscard()) { return Promise.resolve(); }
            self.showDeleted(!self.showDeleted());
            return load(1);
        };
        self.go = function (page) {
            if (self.busy() || page < 1 || page > self.items().pageCount || !mayDiscard()) { return Promise.resolve(); }
            return load(page);
        };
        self.canLeave = function () { return !self.busy() && mayDiscard(); };
        self.select = function (item) {
            if (self.busy() || !self.ready() || self.showDeleted() || !self.canWrite() || !mayDiscard()) { return; }
            clearAccountState();
            self.selected(item); self.fullName(item.fullName); self.shortCode(item.shortCode);
            self.members(listedMembers(item));
            self.newMember(""); self.description(item.description);
            self.websiteUrl(item.websiteUrl || ""); self.logoId(item.logoId || "");
            self.logoFile(null);
            self.errorKey(""); self.noticeKey("");
            self.accountMemberIndex(self.members().length ? 0 : null);
            return loadAccountLinks(1);
        };
        self.goAccountLinks = function (page) {
            if (!self.canManageAccountLinks() || page < 1 || page > self.accountLinks().pageCount) {
                return Promise.resolve();
            }
            return loadAccountLinks(page);
        };
        self.findAccountLinks = function () {
            if (!self.canManageAccountLinks()) { return Promise.resolve(); }
            appliedLinkSearch = self.accountLinkSearch().trim();
            appliedLinkStatus = self.accountLinkStatus();
            return loadAccountLinks(1);
        };
        self.reloadAccountLinks = function () {
            if (!self.selected() || !self.canWrite() || self.busy()
                || self.accountLinksBusy() || self.accountMutationBusy()) {
                return Promise.resolve();
            }
            return loadAccountLinks(1);
        };
        self.searchAccounts = function () {
            if (!self.canManageAccountLinks() || self.accountSearchBusy()) { return Promise.resolve(); }
            var query = self.accountSearchQuery().trim();
            if (query.length < 2 || query.length > 100) {
                self.accountSearchResults([]);
                self.accountSearchCompleted(false);
                self.accountSearchErrorKey("accountSearchInvalid");
                return Promise.resolve();
            }
            var selectionTicket = accountSelectionGeneration;
            var requestTicket = ++accountSearchGeneration;
            self.accountSearchBusy(true); self.accountSearchErrorKey("");
            self.accountSearchResults([]); self.accountSearchCompleted(false);
            return Promise.resolve().then(function () {
                return api.searchAccounts(query);
            }).then(function (response) {
                if (disposed || selectionTicket !== accountSelectionGeneration
                    || requestTicket !== accountSearchGeneration) { return; }
                if (!response.ok || response.stale) {
                    self.accountSearchResults([]);
                    self.accountSearchErrorKey(response.stale ? "accountSearchError" : accountFailure(response));
                    return;
                }
                self.accountSearchResults(response.data.accounts);
                self.accountSearchCompleted(true);
            }).catch(function () {
                if (!disposed && selectionTicket === accountSelectionGeneration
                    && requestTicket === accountSearchGeneration) {
                    self.accountSearchResults([]); self.accountSearchErrorKey("accountSearchError");
                }
            }).finally(function () {
                if (!disposed && selectionTicket === accountSelectionGeneration
                    && requestTicket === accountSearchGeneration) { self.accountSearchBusy(false); }
            });
        };
        self.assignAccount = function (account) {
            if (!self.canManageAccountLinks() || !self.accountLinksReady()
                || !account || typeof account.id !== "string") { return Promise.resolve(); }
            var memberIndex = self.accountMemberIndex();
            if (!Number.isInteger(memberIndex) || memberIndex < 0 || memberIndex >= self.members().length) {
                self.accountLinksErrorKey("accountMemberRequired");
                return Promise.resolve();
            }
            if (self.accountLinkIsAssigned(account)) { return Promise.resolve(); }
            var team = self.selected();
            return mutateAccountLink(function () {
                return api.assignAccount(team.id, {
                    teamVersion: team.version, memberIndex: memberIndex, accountId: account.id
                });
            }, "accountAssigned");
        };
        self.removeAccountLink = function (link) {
            if (!self.canManageAccountLinks() || !self.accountLinksReady()
                || !link
                || ["Pending", "Approved", "RemovalPending"].indexOf(link.status) < 0) {
                return Promise.resolve();
            }
            if (!window.confirm(translate("accountRemoveConfirm"))) { return Promise.resolve(); }
            var team = self.selected();
            return mutateAccountLink(function () {
                return api.removeAccount(team.id, link.id, {
                    teamVersion: team.version, expectedVersion: link.version
                });
            }, "accountRemoved");
        };
        self.newTeam = function () {
            if (self.busy() || !self.ready() || self.showDeleted() || !self.canWrite() || !mayDiscard()) { return; }
            clearForm(); self.errorKey(""); self.noticeKey("");
        };
        function validMember(name, members) {
            return !!name && name.length <= 120 && !/[\r\n]/.test(name)
                && members.length < 100
                && !members.some(function (member) {
                    var normalized = normalizeMember(member);
                    return normalized.name.trim().toUpperCase() === name.toUpperCase();
                });
        }
        self.addMember = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return; }
            var name = self.newMember().trim();
            if (!validMember(name, self.members())) {
                self.errorKey("memberInvalid"); return;
            }
            self.members.push({ name: name, status: "Active" }); self.newMember(""); self.errorKey("");
        };
        self.removeMember = function (member) {
            if (self.busy() || !self.ready() || !self.canWrite()) { return; }
            self.members.remove(member); self.errorKey("");
        };
        self.memberStatusChanged = function () {
            self.members.valueHasMutated();
            return true;
        };
        self.logoUrl = function (item) {
            return item && item.logoId ? api.logoUrl(item.id, item.logoId) : "";
        };
        self.selectLogoFile = function (_, event) {
            var input = event.target;
            if (!self.busy() && self.ready() && self.canWrite() && self.selected()) {
                self.logoFile(input.files && input.files.length ? input.files[0] : null);
                self.errorKey(""); self.noticeKey("");
            }
            input.value = "";
        };
        self.clearLogoFile = function () {
            if (!self.busy()) {
                self.logoFile(null);
                self.errorKey(""); self.noticeKey("");
            }
        };
        function applyLogoMutation(response, logoId, noticeKey) {
            var current = self.selected();
            var updatedLogoId = typeof logoId === "function" ? logoId(response) : logoId;
            var updated = Object.assign({}, current, {
                version: response.data.version, logoId: updatedLogoId
            });
            var currentPage = self.items();
            self.items(Object.assign({}, currentPage, {
                items: currentPage.items.map(function (item) { return item.id === updated.id ? updated : item; })
            }));
            self.selected(updated);
            self.logoId(updatedLogoId || "");
            self.logoFile(null);
            self.noticeKey(noticeKey);
        }
        function mutateLogo(action, logoId, noticeKey, statusError) {
            if (self.busy() || !self.ready() || !self.canWrite() || !self.selected()) { return Promise.resolve(); }
            if (profileDirty()) {
                self.errorKey("logoSaveText"); return Promise.resolve();
            }
            var ticket = generation;
            self.busy(true); self.errorKey(""); self.noticeKey("");
            return Promise.resolve().then(action).then(function (response) {
                if (disposed || generation !== ticket) { return; }
                if (!response.ok) {
                    if (response.stale || response.status === 0 || response.status >= 500) {
                        self.ready(false); self.errorKey("uncertain"); return;
                    }
                    var key = statusError ? statusError(response) : null;
                    if (!key) { key = failure(response); }
                    if (key === "denied") {
                        self.items(emptyPage()); clearForm(); self.ready(false);
                    } else if (key === "conflict" || key === "missing") {
                        self.ready(false);
                    }
                    self.errorKey(key); return;
                }
                if (!response.data || response.data.id !== self.selected().id
                    || !Number.isSafeInteger(response.data.version) || response.data.version < 1) {
                    self.ready(false); self.errorKey("uncertain"); return;
                }
                applyLogoMutation(response, logoId, noticeKey);
            }).catch(function () {
                if (!disposed && generation === ticket) {
                    self.ready(false); self.errorKey("uncertain");
                }
            }).finally(function () {
                if (!disposed && generation === ticket) { self.busy(false); }
            });
        }
        self.uploadLogo = function () {
            var selected = self.selected();
            var file = self.logoFile();
            if (!selected || !file || file.size === 0) {
                self.errorKey("logoRequired"); return Promise.resolve();
            }
            return mutateLogo(function () {
                return api.uploadLogo(selected.id, selected.version, file);
            }, function (response) { return response.data.logoId; }, "logoUploaded", function (response) {
                return response.status === 413 ? "logoTooLarge"
                    : response.status === 415 ? "logoUnsupported"
                        : response.status === 400 ? "logoInvalid" : null;
            }).then(function () {
                return undefined;
            });
        };
        self.removeLogo = function () {
            var selected = self.selected();
            if (!selected || !self.logoId() || self.logoFile()) { return Promise.resolve(); }
            if (!window.confirm(translate("logoRemoveConfirm"))) { return Promise.resolve(); }
            return mutateLogo(function () {
                return api.removeLogo(selected.id, selected.version);
            }, null, "logoRemoved");
        };
        self.save = function () {
            if (self.busy() || !self.ready() || self.showDeleted() || !self.canWrite()) { return Promise.resolve(); }
            var item = self.selected();
            var members = self.members().slice();
            var pendingMember = self.newMember().trim();
            if (pendingMember) {
                if (!validMember(pendingMember, members)) {
                    self.errorKey("memberInvalid"); return Promise.resolve();
                }
                members.push({ name: pendingMember, status: "Active" });
            }
            var name = self.fullName(), code = self.shortCode(), description = self.description();
            var website = self.websiteUrl().trim(), logo = self.logoId().trim();
            members = members.map(normalizeMember).map(function (member) {
                return { name: member.name.trim(), status: member.status };
            });
            var trimmedMembers = members.map(function (member) { return member.name; });
            var unique = new Set(trimmedMembers.map(function (member) {
                return member.replace(/[a-z]/g, function (letter) { return letter.toUpperCase(); });
            }));
            var urlValid = !website;
            if (!urlValid) {
                try { var url = new URL(website); urlValid = url.protocol === "http:" || url.protocol === "https:"; }
                catch (error) { urlValid = false; }
            }
            if (!name.trim() || name.length > 200 || !/^[a-z0-9_-]{1,32}$/i.test(code.trim()) || code.length > 32
                || !description.trim() || description.length > 2000 || members.length > 100
                || trimmedMembers.some(function (member) { return !member || member.length > 120; })
                || unique.size !== members.length || website.length > 2048 || !urlValid || (logo && !guid.test(logo))) {
                self.errorKey("invalid"); return Promise.resolve();
            }
            var draft = { fullName: name, shortCode: code, members: members, description: description,
                websiteUrl: website || null, logoId: logo || null };
            if (item) { draft.expectedVersion = item.version; }
            var ticket = generation;
            self.busy(true); self.errorKey(""); self.noticeKey("");
            return Promise.resolve().then(function () {
                return item ? api.update(item.id, draft) : api.create(draft);
            }).then(function (response) {
                if (disposed || generation !== ticket) { return; }
                if (response.stale || response.status === 0 || response.status >= 500) {
                    self.ready(false); self.errorKey("uncertain"); return;
                }
                if (!response.ok) {
                    var key = failure(response);
                    if (key === "denied") {
                        self.items(emptyPage()); clearForm(); self.ready(false);
                    } else if (key === "conflict" || key === "missing") { self.ready(false); }
                    self.errorKey(key); return;
                }
                var page = self.items().page;
                clearForm(); self.ready(false); self.noticeKey("saved");
                return refresh(page, ticket, true);
            }).catch(function () {
                if (!disposed && generation === ticket) { self.ready(false); self.errorKey("uncertain"); }
            }).finally(function () {
                if (!disposed && generation === ticket) { self.busy(false); }
            });
        };
        self.lifecycle = function (item, action) {
            var isDelete = action === "delete";
            var isRestore = action === "restore";
            var isHardDelete = action === "hard/delete";
            var confirmationKey = isDelete ? "confirmDelete"
                : isRestore ? "confirmRestore"
                    : isHardDelete ? "confirmHardDelete" : null;
            if (!item || !confirmationKey || self.busy() || !self.ready() || !self.canWrite()
                || (isDelete && (!self.canDelete() || self.showDeleted() || item.isDeleted))
                || ((isRestore || isHardDelete) && (!self.canRestore() || !self.showDeleted() || !item.isDeleted))
                || !Number.isSafeInteger(item.version) || item.version < 1
                || !Number.isSafeInteger(item.lifecycleToken) || item.lifecycleToken < 0
                || !mayDiscard() || !window.confirm(translate(confirmationKey))) {
                return Promise.resolve();
            }
            var ticket = generation;
            var page = self.items().page;
            self.busy(true); self.errorKey(""); self.noticeKey("");
            return Promise.resolve().then(function () {
                return api.lifecycle(item.id, action, item.version, item.lifecycleToken);
            }).then(function (response) {
                if (disposed || generation !== ticket || response.stale) { return; }
                if (!response.ok) {
                    var key = response.status === 409
                        ? isHardDelete ? "lifecycleRejected" : "lifecycleConflict"
                        : response.status === 403 ? "denied"
                            : response.status === 404 ? "lifecycleMissing"
                                : response.status === 0 || response.status >= 500
                                    ? "lifecycleUncertain" : "lifecycleError";
                    self.errorKey(key);
                    if (response.status === 409 || response.status === 404) { clearForm(); }
                    self.ready(false);
                    return refresh(page, ticket, true);
                }
                clearForm(); self.ready(false); self.noticeKey("lifecycleSaved");
                return refresh(page, ticket, true);
            }).catch(function () {
                if (!disposed && generation === ticket) {
                    self.ready(false); self.errorKey("lifecycleUncertain");
                }
            }).finally(function () {
                if (!disposed && generation === ticket) { self.busy(false); }
            });
        };
        function resetAccess() {
            if (!self.canRestore()) { self.showDeleted(false); }
            reset();
        }
        var identity = session.generation.subscribe(reset);
        var grants = session.grants.subscribe(resetAccess);
        var locale = contentLocale.current.subscribe(reset);
        self.dispose = function () {
            disposed = true; generation++;
            identity.dispose(); grants.dispose(); locale.dispose();
            self.canWrite.dispose(); self.canModerate.dispose(); self.error.dispose(); self.notice.dispose();
            self.canDelete.dispose(); self.canRestore.dispose();
            self.accountLinksError.dispose(); self.accountSearchError.dispose(); self.accountNotice.dispose();
            self.accountMemberOptions.dispose(); self.canManageAccountLinks.dispose(); self.accountLinkStatuses.dispose();
            self.logoPreviewUrl.dispose(); self.profileDirty.dispose();
            window.removeEventListener("beforeunload", beforeUnload);
            document.removeEventListener("click", onLink, true);
        };
        load(1);
    }
    return { viewModel: TeamManager, template: template };
});
