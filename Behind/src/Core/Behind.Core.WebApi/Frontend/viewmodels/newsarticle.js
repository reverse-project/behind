define(["ko", "models/session", "models/news", "models/newsmeta", "models/pager", "models/comments", "models/i18n", "models/user"], function (ko, session, news, meta, createPager, comments, i18n, user) {
    var commentPageSize = 10;

    return function NewsArticleViewModel(context) {
        var self = this;
        var newsId = context.params.id;

        self.isSignedIn = session.isSignedIn;
        self.loading = ko.observable(true);
        self.message = ko.observable("");
        self.title = ko.observable("");
        self.content = ko.observable("");
        self.author = ko.observable("");
        self.authorHref = ko.observable(null);
        self.stamp = ko.observable("");
        self.created = ko.observable("");
        self.categoryName = ko.observable("");
        self.imageUrl = ko.observable(null);
        self.isHighlighted = ko.observable(false);
        self.releaseLink = ko.observable(null);
        self.thankers = ko.observableArray([]);
        self.thankerCount = ko.observable(0);
        self.hasThanked = ko.observable(false);
        self.thanksBusy = ko.observable(false);
        self.thanksMessage = ko.observable("");

        self.busy = ko.observable(false);
        self.commentsEnabled = ko.observable(true);
        self.commentMessage = ko.observable("");
        self.newComment = ko.observable("");
        self.isAnonymous = ko.observable(false);
        self.comments = ko.observableArray([]);
        self.pager = createPager(function () {
            return self.refreshComments();
        });
        self.thanksPager = createPager(function () {
            return self.refreshThanks();
        });

        self.found = ko.pureComputed(function () {
            return !self.loading() && self.message() === "";
        });

        self.missing = ko.pureComputed(function () {
            return !self.loading() && self.message() !== "";
        });

        self.hasCategory = ko.pureComputed(function () {
            return self.categoryName() !== "";
        });

        self.hasImage = ko.pureComputed(function () {
            return self.imageUrl() !== null;
        });

        self.hasCommentMessage = ko.pureComputed(function () {
            return self.commentMessage() !== "";
        });

        self.hasReleaseLink = ko.pureComputed(function () {
            return self.releaseLink() !== null;
        });

        self.canThank = ko.pureComputed(function () {
            return self.isSignedIn() && self.hasReleaseLink() && !self.hasThanked() && !self.thanksBusy();
        });

        self.hasComments = ko.pureComputed(function () {
            return self.comments().length > 0;
        });

        self.canPost = ko.pureComputed(function () {
            return session.isSignedIn() && self.newComment().trim() !== "" && !self.busy();
        });

        var presentComment = function (item) {
            var row = {
                id: item.id,
                author: item.isAnonymous && !item.authorId ? i18n.t("comments.anonymous") : meta.author(item.author),
                authorHref: user.href(item.authorId),
                isAnonymous: item.isAnonymous,
                draftAnonymous: ko.observable(item.isAnonymous),
                content: item.content,
                createdAt: meta.formatDate(item.createdAt),
                editedAt: item.updatedAt ? i18n.t("news.edited", [meta.formatDate(item.updatedAt)]) : "",
                isEdited: !!item.updatedAt,
                canDelete: item.canDelete,
                canEdit: item.canEdit,
                isEditing: ko.observable(false),
                draft: ko.observable(item.content)
            };

            row.canSaveEdit = ko.pureComputed(function () {
                return row.draft().trim() !== "" && !self.busy();
            });
            row.startEdit = function () {
                row.draft(row.content);
                row.draftAnonymous(row.isAnonymous);
                row.isEditing(true);
            };
            row.cancelEdit = function () {
                row.isEditing(false);
            };
            row.saveEdit = function () {
                if (!row.canSaveEdit()) {
                    return Promise.resolve();
                }

                return self.perform(function () {
                    return news.editComment(row.id, row.draft().trim(), row.draftAnonymous());
                });
            };

            row.remove = function () {
                if (!window.confirm(i18n.t("news.confirmDeleteComment"))) {
                    return Promise.resolve();
                }

                return self.perform(function () {
                    return news.removeComment(row.id);
                });
            };

            return row;
        };

        self.refreshComments = function () {
            self.busy(true);

            return news.comments(newsId, { page: self.pager.page(), pageSize: commentPageSize })
                .then(function (result) {
                    if (!result.ok) {
                        self.commentMessage(result.message);
                        self.comments([]);
                        return undefined;
                    }

                    if (self.pager.isOutOfRange(result.data)) {
                        self.pager.clampIfOutOfRange(result.data);
                        return self.refreshComments();
                    }

                    self.pager.update(result.data);
                    self.comments(result.data.items.map(presentComment));

                    return undefined;
                })
                .finally(function () {
                    self.busy(false);
                });
        };

        self.refreshThanks = function () {
            self.thanksBusy(true);
            return news.thanks(newsId, { page: self.thanksPager.page(), pageSize: 20 })
                .then(function (result) {
                    if (!result.ok) {
                        self.thanksMessage(result.message);
                        self.thankers([]);
                        self.thankerCount(0);
                        return;
                    }

                    if (self.thanksPager.isOutOfRange(result.data.thankers)) {
                        self.thanksPager.clampIfOutOfRange(result.data.thankers);
                        return self.refreshThanks();
                    }

                    self.releaseLink(result.data.release);
                    self.hasThanked(result.data.hasThanked);
                    self.thankerCount(result.data.thankers.total);
                    self.thankers(result.data.thankers.items.map(function (item) {
                        return {
                            displayName: item.displayName,
                            href: user.href(item.userId)
                        };
                    }));
                    self.thanksPager.update(result.data.thankers);
                    self.thanksMessage("");
                })
                .finally(function () {
                    self.thanksBusy(false);
                });
        };

        self.thank = function () {
            if (!self.canThank()) {
                return Promise.resolve();
            }

            self.thanksBusy(true);
            self.thanksMessage("");
            return news.thank(newsId)
                .then(function (result) {
                    if (!result.ok) {
                        self.thanksMessage(result.message);
                        return result;
                    }

                    return self.refreshThanks().then(function () {
                        self.thanksMessage(result.message);
                        return result;
                    });
                })
                .finally(function () {
                    self.thanksBusy(false);
                });
        };

        self.perform = function (action) {
            self.busy(true);

            return action()
                .then(function (result) {
                    return (result.ok ? self.refreshComments() : Promise.resolve()).then(function () {
                        self.commentMessage(result.message);

                        return result;
                    });
                })
                .finally(function () {
                    self.busy(false);
                });
        };

        self.post = function () {
            if (!self.canPost()) {
                return Promise.resolve();
            }

            return self.perform(function () {
                return news.addComment(newsId, self.newComment().trim(), self.isAnonymous());
            }).then(function (result) {
                if (!result.ok) {
                    return undefined;
                }

                self.newComment("");
                self.isAnonymous(false);

                return self.pager.last();
            });
        };

        self.activate = function () {
            return news.get(newsId)
                .then(function (result) {
                    self.message(result.message);

                    if (!result.ok) {
                        return undefined;
                    }

                    var category = result.data.category;
                    self.releaseLink((result.data.links || []).find(function (link) {
                        return link.target.moduleKey === "fansub" && link.target.resourceKind === "release";
                    }) || null);

                    self.isHighlighted(result.data.isHighlighted);
                    self.title(result.data.title);
                    self.content(result.data.displayContent);
                    self.author(meta.author(result.data.author));
                    self.authorHref(user.href(result.data.authorId));
                    self.stamp(meta.stamp(result.data));
                    self.created(meta.created(result.data));
                    self.categoryName(category ? category.name : "");
                    self.imageUrl(category && category.headerImageUrl ? category.headerImageUrl : null);

                    return comments.settings().then(function (settings) {
                        self.commentsEnabled(settings.news);

                        return Promise.all([
                            self.refreshThanks(),
                            settings.news ? self.refreshComments() : undefined
                        ]);
                    });
                })
                .finally(function () {
                    self.loading(false);
                });
        };
    };
});
