define(["ko", "models/i18n", "models/session", "modules/fansub/models/teamregistration",
    "text!modules/fansub/components/teamregistration.html"],
function (ko, i18n, session, api, template) {
    function TeamRegistration() {
        var self = this;
        var texts = {
            addMemberInvalid: ["fansub.teamRegistration.memberInvalid", "Enter a unique roster name of at most 120 characters."],
            denied: ["fansub.teamRegistration.denied", "Sign in to submit a team registration."],
            error: ["fansub.teamRegistration.error", "Could not submit the registration. Try again."],
            invalid: ["fansub.teamRegistration.invalid", "Check the required fields and their limits."],
            rejected: ["fansub.teamRegistration.rejected", "The registration was rejected. Check the short code and profile fields."],
            conflict: ["fansub.teamRegistration.conflict", "A team with these details may already exist. Review the short code and try again."],
            uncertain: ["fansub.teamRegistration.uncertain", "The result is unknown. Check with a moderator before submitting again."],
            submitted: ["fansub.teamRegistration.submitted", "Your team registration was submitted for review."]
        };
        function translate(which) {
            var text = texts[which];
            return i18n.tOr(text[0], text[1]);
        }

        self.t = i18n.t;
        self.isSignedIn = session.isSignedIn;
        self.fullName = ko.observable("");
        self.shortCode = ko.observable("");
        self.members = ko.observableArray([]);
        self.newMember = ko.observable("");
        self.description = ko.observable("");
        self.memberStatusOptions = [
            { value: "Active", label: i18n.tOr("fansub.teams.memberActive", "Active") },
            { value: "Inactive", label: i18n.tOr("fansub.teams.memberInactive", "Inactive") }
        ];
        self.websiteUrl = ko.observable("");
        self.busy = ko.observable(false);
        self.errorKey = ko.observable("");
        self.error = ko.pureComputed(function () {
            return self.errorKey() ? translate(self.errorKey()) : "";
        });
        self.submitted = ko.observable(null);
        self.notice = ko.pureComputed(function () {
            return self.submitted() ? translate("submitted") : "";
        });
        self.canSubmit = ko.pureComputed(function () {
            return self.isSignedIn() && !self.busy() && !self.submitted();
        });

        function validMember(name, members) {
            return !!name && name.length <= 120 && !/[\r\n]/.test(name)
                && members.length < 100
                && !members.some(function (member) {
                    var memberName = typeof member === "string" ? member : member.name;
                    return memberName.trim().toUpperCase() === name.toUpperCase();
                });
        }

        function validWebsite(value) {
            if (!value) { return true; }
            try {
                var url = new URL(value);
                return url.protocol === "http:" || url.protocol === "https:";
            } catch (error) {
                return false;
            }
        }

        function validProfile() {
            var fullName = self.fullName().trim();
            var shortCode = self.shortCode().trim();
            var description = self.description().trim();
            var members = self.members();
            var websiteUrl = self.websiteUrl().trim();
            return !!fullName && fullName.length <= 200
                && /^[a-z0-9_-]{1,32}$/i.test(shortCode)
                && !!description && description.length <= 2000
                && members.length <= 100
                && members.every(function (member) {
                    var memberName = typeof member === "string" ? member : member.name;
                    return validMember(memberName.trim(), []);
                })
                && new Set(members.map(function (member) {
                    var memberName = typeof member === "string" ? member : member.name;
                    return memberName.trim().toUpperCase();
                })).size === members.length
                && websiteUrl.length <= 2048 && validWebsite(websiteUrl);
        }

        self.addMember = function () {
            if (!self.canSubmit()) { return; }
            var name = self.newMember().trim();
            if (!validMember(name, self.members())) {
                self.errorKey("addMemberInvalid");
                return;
            }
            self.members.push({ name: name, status: "Active" });
            self.newMember("");
            self.errorKey("");
        };
        self.removeMember = function (member) {
            if (!self.canSubmit()) { return; }
            self.members.remove(member);
            self.errorKey("");
        };
        self.submit = function () {
            if (!self.canSubmit()) { return Promise.resolve(); }
            if (!validProfile()) {
                self.errorKey("invalid");
                return Promise.resolve();
            }

            var websiteUrl = self.websiteUrl().trim();
            var profile = {
                fullName: self.fullName().trim(),
                shortCode: self.shortCode().trim(),
                members: self.members().map(function (member) {
                    return typeof member === "string"
                        ? { name: member.trim(), status: "Active" }
                        : { name: member.name.trim(),
                            status: member.status === "Inactive" || member.status === 1 ? "Inactive" : "Active" };
                }),
                websiteUrl: websiteUrl || null,
                description: self.description().trim()
            };
            self.busy(true);
            self.errorKey("");
            return Promise.resolve().then(function () {
                return api.submit(profile);
            }).then(function (response) {
                if (response.stale || response.status === 0) {
                    self.errorKey("uncertain");
                } else if (!response.ok) {
                    self.errorKey(response.status === 401 || response.status === 403 ? "denied"
                        : response.status === 400 ? "invalid"
                            : response.status === 409
                                ? response.data && response.data.reason === "version-conflict" ? "conflict" : "rejected"
                                : "error");
                } else {
                    self.submitted(response.data);
                }
            }).catch(function () {
                self.errorKey("uncertain");
            }).finally(function () {
                self.busy(false);
            });
        };
    }

    return { viewModel: TeamRegistration, template: template };
});
