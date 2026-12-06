define(["ko", "models/http", "models/session", "models/i18n"], function (ko, http, session, i18n) {
    return function UploadsViewModel() {
        var self = this, generation = 0, disposed = false, activated = false;
        self.isSignedIn = session.isSignedIn;
        self.canRead = ko.pureComputed(function () { return session.hasGrant("OperatorUploads.Read"); });
        self.canWrite = ko.pureComputed(function () { return session.hasGrant("OperatorUploads.Write"); });
        self.isDenied = ko.pureComputed(function () {
            return session.isSignedIn() && session.grants() !== null && !self.canRead();
        });
        self.loading = ko.observable(false);
        self.busy = ko.observable(false);
        self.message = ko.observable("");
        self.sites = ko.observableArray([]);
        self.site = ko.observable(null);
        self.files = ko.observableArray([]);
        self.inputs = ko.observable("{}");
        self.result = ko.observable(null);
        self.chooseFiles = function (_, event) {
            self.files(Array.from(event.target.files || []));
        };
        function reset() {
            generation++;
            self.loading(false); self.busy(false); self.message(""); self.sites([]); self.site(null);
            self.files([]); self.inputs("{}"); self.result(null);
            var input = document.getElementById("operator-upload-file");
            if (input) { input.value = ""; }
        }
        function current(owner) { return !disposed && generation === owner && self.canRead(); }
        self.refresh = function () {
            if (disposed || !self.canRead()) { self.loading(false); return; }
            var owner = ++generation;
            self.loading(true); self.message("");
            return http.get("/operator/upload-sites").then(function (response) {
                if (!current(owner)) { return; }
                if (!response.ok || !Array.isArray(response.data)) {
                    self.sites([]); self.message(i18n.t("operator.uploads.error")); return;
                }
                self.sites(response.data);
                self.site(response.data.length ? response.data[0] : null);
            }).catch(function () {
                if (current(owner)) { self.message(i18n.t("operator.uploads.error")); }
            }).finally(function () { if (current(owner)) { self.loading(false); } });
        };
        self.submit = function () {
            if (disposed || !self.canRead() || !self.canWrite() || self.busy() || !self.site() || !self.files().length) { return; }
            try {
                var inputs = JSON.parse(self.inputs());
                if (!inputs || Array.isArray(inputs) || typeof inputs !== "object") { throw new Error(); }
            } catch (error) {
                self.message(i18n.t("operator.uploads.invalidInputs")); return;
            }
            var owner = generation, form = new FormData(), id = self.site().id;
            self.files().forEach(function (file) { form.append("files", file, file.name); });
            form.append("inputs", self.inputs());
            self.busy(true); self.message(""); self.result(null);
            return http.post("/operator/upload-sites/" + encodeURIComponent(id) + "/runs", form)
                .then(function (response) {
                    if (!current(owner) || !self.canWrite()) { return; }
                    if (!response.ok || !response.data || !response.data.runId) {
                        self.message(i18n.t(response.status === 413 ? "operator.uploads.tooLarge" : "operator.uploads.error"));
                        return;
                    }
                    self.result(response.data);
                    self.files([]);
                    var input = document.getElementById("operator-upload-file");
                    if (input) { input.value = ""; }
                }).catch(function () {
                    if (current(owner)) { self.message(i18n.t("operator.uploads.error")); }
                }).finally(function () { if (current(owner)) { self.busy(false); } });
        };
        function accessChanged() { reset(); if (activated && !disposed && self.canRead()) { self.refresh(); } }
        var sessionChange = session.generation.subscribe(accessChanged);
        var readChange = self.canRead.subscribe(accessChanged);
        var writeChange = self.canWrite.subscribe(accessChanged);
        self.activate = function () { if (!activated && !disposed) { activated = true; if (self.canRead()) { self.refresh(); } } };
        self.dispose = function () {
            disposed = true; reset(); sessionChange.dispose(); readChange.dispose(); writeChange.dispose();
            self.canRead.dispose(); self.canWrite.dispose(); self.isDenied.dispose();
        };
    };
});
