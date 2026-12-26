define(["ko", "models/http", "models/i18n", "models/session", "text!modules/fansub/components/favouritebutton.html"],
    function (ko, http, i18n, session, template) {
        function FavouriteButton(params) {
            var self = this;
            var sequence = 0;
            var disposed = false;
            var kind = ko.unwrap(params.kind);
            var targetId = ko.unwrap(params.targetId);
            var url = "/fansub/favourites/" + encodeURIComponent(kind) + "/" + encodeURIComponent(targetId);
            self.signedIn = session.isSignedIn;
            self.label = ko.unwrap(params.label);
            self.selected = ko.observable(false);
            self.ready = ko.observable(false);
            self.busy = ko.observable(false);
            self.error = ko.observable("");
            self.t = i18n.t;

            var refresh = function () {
                var request = ++sequence;
                self.ready(false);
                self.selected(false);
                self.error("");
                if (!session.isSignedIn()) {
                    return Promise.resolve();
                }
                return http.get(url).then(function (response) {
                    if (disposed || request !== sequence) {
                        return;
                    }
                    if (!response.ok) {
                        self.error(i18n.t("fansub.favourites.error"));
                        return;
                    }
                    self.selected(response.data.isFavourite);
                    self.ready(true);
                }).catch(function () {
                    if (!disposed && request === sequence) {
                        self.error(i18n.t("fansub.favourites.error"));
                    }
                });
            };

            self.toggle = function () {
                if (!self.ready() || self.busy()) {
                    return Promise.resolve();
                }
                var request = sequence;
                var next = !self.selected();
                self.busy(true);
                self.error("");
                return (next ? http.put(url) : http.delete(url)).then(function (response) {
                    if (disposed || request !== sequence) {
                        return;
                    }
                    if (!response.ok) {
                        self.error(i18n.t("fansub.favourites.error"));
                        return;
                    }
                    self.selected(next);
                    if (typeof params.onChanged === "function") {
                        return params.onChanged();
                    }
                }).catch(function () {
                    if (!disposed && request === sequence) {
                        self.error(i18n.t("fansub.favourites.error"));
                    }
                }).finally(function () {
                    if (!disposed && request === sequence) {
                        self.busy(false);
                    }
                });
            };
            var subscription = session.generation.subscribe(function () {
                self.busy(false);
                refresh();
            });
            self.dispose = function () {
                disposed = true;
                sequence++;
                subscription.dispose();
            };
            refresh();
        }

        if (!ko.components.isRegistered("fansub-favourite-button")) {
            ko.components.register("fansub-favourite-button", { viewModel: FavouriteButton, template: template });
        }
        return FavouriteButton;
    });
