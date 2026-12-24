define(["ko", "modules/fansub/models/catalogmanager", "modules/fansub/models/propertymanager",
    "text!modules/fansub/components/propertymanager.html"],
function (ko, CatalogManager, api, template) {
    function PropertyManager() {
        var self = this;
        self.worksHref = function (property) {
            return "#/manage/fansub/intellectual-properties/" + encodeURIComponent(property.id)
                + "/works?propertyName=" + encodeURIComponent(property.name);
        };
        self.detailHref = function (property, section) {
            return "#/manage/fansub/intellectual-properties/" + encodeURIComponent(property.id)
                + "/" + section + "?propertyName=" + encodeURIComponent(property.name);
        };
        CatalogManager(self, {
            journey: true,
            searchable: true,
            initialize: function () {
                self.file = ko.observable(null);
                self.coverFile = ko.observable(null);
            },
            clear: function () { self.file(null); self.coverFile(null); },
            unchanged: function () { return !self.file() && !self.coverFile(); },
            select: function () { self.file(null); self.coverFile(null); },
            loadError: function () { return null; },
            addFields: function () { return true; },
            list: function (page, search, letter, deleted) { return api.list(page, search, letter, deleted); },
            create: function (draft) { return api.create(draft); },
            update: function (id, draft) { return api.update(id, draft); },
            lifecycle: function (id, action, version, lifecycleToken) {
                return api.lifecycle(id, action, version, lifecycleToken);
            }
        });
        self.letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ".split("").concat("#");
        self.newProperty = self.newItem;
        var save = self.save;
        self.save = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            if (self.file() || self.coverFile()) {
                self.error(self.t("fansub.properties.imagePending"));
                return Promise.resolve();
            }
            return save();
        };
        self.selectFile = function (_, event) {
            var input = event.target;
            if (!self.busy() && self.ready() && self.canWrite() && self.selected()) {
                self.file(input.files && input.files.length ? input.files[0] : null);
                self.error("");
                self.notice("");
            }
            input.value = "";
        };
        self.clearFile = function () {
            if (!self.busy()) {
                self.file(null);
                self.error("");
                self.notice("");
            }
        };
        self.selectCoverFile = function (_, event) {
            var input = event.target;
            if (!self.busy() && self.ready() && self.canWrite() && self.selected()) {
                self.coverFile(input.files && input.files.length ? input.files[0] : null);
                self.error("");
                self.notice("");
            }
            input.value = "";
        };
        self.clearCoverFile = function () {
            if (!self.busy()) {
                self.coverFile(null);
                self.error("");
                self.notice("");
            }
        };
        self.uploadCoverImage = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            if (self.file()) {
                self.error(self.t("fansub.properties.imagePending"));
                return Promise.resolve();
            }
            var selected = self.selected();
            var file = self.coverFile();
            if (!selected || !file || file.size === 0) {
                self.error(self.t("fansub.covers.imageRequired"));
                return Promise.resolve();
            }
            if (self.name() !== selected.name || self.description() !== selected.description) {
                self.error(self.t("fansub.covers.saveText"));
                return Promise.resolve();
            }
            return self.runMutation(function () {
                return api.uploadCoverImage(selected.id, selected.version, file);
            }, function (response) {
                return response.status === 413 ? "fansub.covers.tooLarge"
                    : response.status === 415 ? "fansub.covers.unsupported"
                        : response.status === 400 ? "fansub.covers.imageRequired" : null;
            }, selected.id, selected.name);
        };
        self.removeCoverImage = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            if (self.file() || self.coverFile()) {
                self.error(self.t("fansub.properties.imagePending"));
                return Promise.resolve();
            }
            var selected = self.selected();
            if (!selected || !selected.coverImageUrl) { return Promise.resolve(); }
            if (self.name() !== selected.name || self.description() !== selected.description) {
                self.error(self.t("fansub.covers.saveText"));
                return Promise.resolve();
            }
            if (!window.confirm(self.t("fansub.covers.removeConfirm"))) { return Promise.resolve(); }
            return self.runMutation(function () {
                return api.removeCoverImage(selected.id, selected.version);
            }, null, selected.id, selected.name);
        };
        self.uploadHeaderImage = function () {
            if (self.busy() || !self.ready() || !self.canWrite()) { return Promise.resolve(); }
            if (self.coverFile()) {
                self.error(self.t("fansub.properties.imagePending"));
                return Promise.resolve();
            }
            var selected = self.selected();
            var file = self.file();
            if (!selected || !file || file.size === 0) {
                self.error(self.t("fansub.properties.imageRequired"));
                return Promise.resolve();
            }
            if (self.name() !== selected.name || self.description() !== selected.description) {
                self.error(self.t("fansub.properties.imageSaveText"));
                return Promise.resolve();
            }
            return self.runMutation(function () {
                return api.uploadHeaderImage(selected.id, selected.version, file);
            }, function (response) {
                return response.status === 413 ? "fansub.properties.imageTooLarge"
                    : response.status === 415 ? "fansub.properties.imageUnsupported"
                        : response.status === 400 ? "fansub.properties.imageRequired" : null;
            }, selected.id, selected.name);
        };
    }
    return { viewModel: PropertyManager, template: template };
});
