define(["ko", "models/http", "models/i18n", "models/session", "text!modules/fansub/components/subscriptionbutton.html"],
    function (ko, http, i18n, session, template) {
        function SubscriptionButton(params) {
            var self = this;
            var sequence = 0;
            var disposed = false;
            var url = "/fansub/work-subscriptions/" + encodeURIComponent(ko.unwrap(params.workId));
            self.signedIn = session.isSignedIn;
            self.subscribed = ko.observable(false);
            self.ready = ko.observable(false);
            self.busy = ko.observable(false);
            self.error = ko.observable("");
            self.t = i18n.t;

            function refresh() {
                var request = ++sequence;
                self.ready(false);
                self.busy(false);
                self.subscribed(false);
                self.error("");
                if (!session.isSignedIn()) {
                    return Promise.resolve();
                }
                return http.get(url).then(function (response) {
                    if (disposed || request !== sequence) {
                        return;
                    }
                    if (!response.ok || response.stale || !response.data || typeof response.data.isSubscribed !== "boolean") {
                        throw new Error();
                    }
                    self.subscribed(response.data.isSubscribed);
                    self.ready(true);
                }).catch(function () {
                    if (!disposed && request === sequence) {
                        self.error(i18n.t("fansub.subscriptions.error"));
                    }
                });
            }

            self.refresh = refresh;
            self.toggle = function () {
                if (!self.ready() || self.busy()) {
                    return Promise.resolve();
                }
                var request = sequence;
                var next = !self.subscribed();
                self.busy(true);
                self.error("");
                return (next ? http.put(url) : http.delete(url)).then(function (response) {
                    if (disposed || request !== sequence) {
                        return;
                    }
                    if (!response.ok || response.stale) {
                        throw new Error();
                    }
                    self.subscribed(next);
                }).catch(function () {
                    if (!disposed && request === sequence) {
                        self.error(i18n.t("fansub.subscriptions.error"));
                    }
                }).finally(function () {
                    if (!disposed && request === sequence) {
                        self.busy(false);
                    }
                });
            };
            var identity = session.generation.subscribe(refresh);
            self.dispose = function () {
                disposed = true;
                sequence++;
                identity.dispose();
            };
            refresh();
        }

        if (!ko.components.isRegistered("fansub-subscription-button")) {
            ko.components.register("fansub-subscription-button", { viewModel: SubscriptionButton, template: template });
        }
        return SubscriptionButton;
    });
