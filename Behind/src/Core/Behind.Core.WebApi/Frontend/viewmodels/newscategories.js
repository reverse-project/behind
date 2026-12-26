define(["ko", "models/session", "models/news", "models/managedlist", "models/i18n"], function (ko, session, news, createManagedList, i18n) {
    return function NewsCategoriesViewModel() {
        var self = this;

        self.isSignedIn = session.isSignedIn;
        self.canRead = ko.pureComputed(function () {
            return session.hasGrant("News.Read");
        });
        self.canWrite = ko.pureComputed(function () {
            return session.hasGrant("News.Write");
        });
        self.canDelete = ko.pureComputed(function () {
            return session.hasGrant("News.Delete");
        });
        self.isDenied = ko.pureComputed(function () {
            return session.isSignedIn() && session.grants() !== null && !self.canRead();
        });

        self.editingId = ko.observable(null);
        self.name = ko.observable("");
        self.headerImageId = ko.observable(null);
        self.headerImageUrl = ko.observable(null);
        self.uploadMessage = ko.observable("");
        self.selectedLinks = ko.observableArray([]);
        self.linkSearch = ko.observable("");
        self.linkResults = ko.observableArray([]);
        self.linkSearchMessage = ko.observable("");
        self.linkSearchComplete = ko.observable(false);

        self.isEditing = ko.pureComputed(function () {
            return self.editingId() !== null;
        });

        self.heading = ko.pureComputed(function () {
            return self.isEditing() ? i18n.t("content.editCategory") : i18n.t("content.newCategory");
        });

        self.linkedIpsCount = function (count) {
            return i18n.t("news.linkedIpsCount", [count]);
        };

        self.hasHeaderImage = ko.pureComputed(function () {
            return self.headerImageUrl() !== null;
        });

        self.hasUploadMessage = ko.pureComputed(function () {
            return self.uploadMessage() !== "";
        });

        self.canSave = ko.pureComputed(function () {
            return self.canWrite() && !self.busy() && self.name().trim() !== "";
        });

        var present = function (item) {
            var row = {
                id: item.id,
                name: item.name,
                headerImageId: item.headerImageId,
                headerImageUrl: item.headerImageUrl,
                links: item.links || [],
                hasImage: item.headerImageUrl !== null,
                isDeleted: item.isDeleted
            };

            row.edit = function () {
                self.editingId(row.id);
                self.name(row.name);
                self.headerImageId(row.headerImageId);
                self.headerImageUrl(row.headerImageUrl);
                self.selectedLinks((row.links || []).map(makeSelectedLink));
                self.uploadMessage("");
            };
            row.remove = function () {
                if (!window.confirm(i18n.t("news.confirmDeleteCategory", [row.name]))) {
                    return Promise.resolve();
                }

                return self.list.perform(function () {
                    return news.removeCategory(row.id);
                });
            };
            row.restore = function () {
                return self.list.perform(function () {
                    return news.restoreCategory(row.id);
                });
            };
            row.hardDelete = function () {
                if (!window.confirm(i18n.t("content.confirmHardDeleteCategory", [row.name]))) {
                    return Promise.resolve();
                }

                return self.list.perform(function () {
                    return news.hardDeleteCategory(row.id);
                });
            };

            return row;
        };

        self.list = createManagedList({
            allowed: self.canRead,
            load: news.manageCategories,
            pageOf: function (data) {
                return data.categories;
            },
            present: present
        });

        self.busy = self.list.busy;

        self.reset = function () {
            self.editingId(null);
            self.name("");
            self.headerImageId(null);
            self.headerImageUrl(null);
            self.selectedLinks([]);
            self.linkSearch("");
            self.linkResults([]);
            self.linkSearchMessage("");
            self.linkSearchComplete(false);
            self.uploadMessage("");
        };

        var targetKey = function (target) {
            return [target.moduleKey, target.resourceKind, target.resourceId, target.version || ""].join(":");
        };

        function makeSelectedLink(link) {
            var selected = {
                target: link.target,
                title: link.title,
                url: link.url
            };
            selected.remove = function () {
                self.selectedLinks.remove(selected);
            };
            return selected;
        }

        self.searchLinks = function () {
            var query = self.linkSearch().trim();
            if (!query || self.busy()) {
                return Promise.resolve();
            }

            self.list.busy(true);
            self.linkSearchMessage("");
            self.linkSearchComplete(false);

            return news.searchLinkTargets("fansub", "ip", query)
                .then(function (result) {
                    self.linkSearchMessage(result.message);
                    self.linkSearchComplete(result.ok);
                    self.linkResults(result.ok
                        ? result.data.map(function (link) {
                            var found = makeSelectedLink(link);
                            found.add = function () {
                                if (!self.selectedLinks().some(function (selected) {
                                    return targetKey(selected.target) === targetKey(found.target);
                                })) {
                                    self.selectedLinks.push(makeSelectedLink(found));
                                }
                            };
                            return found;
                        })
                        : []);
                })
                .finally(function () {
                    self.list.busy(false);
                });
        };

        self.removeImage = function () {
            self.headerImageId(null);
            self.headerImageUrl(null);
        };

        self.chooseImage = function (viewModel, event) {
            var file = event.target.files[0];

            if (!file) {
                return Promise.resolve();
            }

            self.list.busy(true);

            return news.uploadImage(file)
                .then(function (result) {
                    self.uploadMessage(result.message);

                    if (result.ok) {
                        self.headerImageId(result.data.id);
                        self.headerImageUrl(result.data.url);
                    }
                })
                .finally(function () {
                    event.target.value = "";
                    self.list.busy(false);
                });
        };

        self.save = function () {
            if (!self.canSave()) {
                return Promise.resolve();
            }

            var fields = { name: self.name().trim(), headerImageId: self.headerImageId() };
            var categoryId = self.editingId();

            return self.list.perform(function () {
                var saving = self.isEditing() ? news.saveCategory(categoryId, fields) : news.createCategory(fields);

                return saving.then(function (result) {
                    if (!result.ok) {
                        return result;
                    }

                    categoryId = categoryId || result.data.id;
                    self.editingId(categoryId);
                    return news.saveCategoryLinks(categoryId, self.selectedLinks().map(function (link) {
                        return link.target;
                    })).then(function (linksResult) {
                        if (linksResult.ok) {
                            self.reset();
                        }
                        return linksResult;
                    });
                });
            });
        };

        self.activate = self.list.activate;
    };
});
