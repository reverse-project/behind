define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/editorio",
    "text!modules/fansub/components/authenticatedimage.html"],
function (ko, i18n, session, contentLocale, io, template) {
    function AuthenticatedImage(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        var reader = null;
        self.imageUrl = ko.observable("");
        self.error = ko.observable("");
        self.alt = params.alt || "";
        self.className = ko.unwrap(params.className) || "";
        self.width = ko.unwrap(params.width) || null;
        self.height = ko.unwrap(params.height) || null;
        var deniedKey = ko.unwrap(params.deniedKey) || "fansub.covers.previewDenied";
        var unavailableKey = ko.unwrap(params.unavailableKey) || "fansub.covers.previewUnavailable";
        self.imageFailed = function () {
            self.imageUrl("");
            self.error(i18n.t(unavailableKey));
        };

        function clearImage() {
            self.imageUrl("");
            if (reader) {
                reader.abort();
                reader = null;
            }
        }

        function load() {
            var ticket = ++generation;
            clearImage();
            self.error("");
            var path = ko.unwrap(params.src);
            if (typeof path !== "string" || !path) {
                return Promise.resolve();
            }
            return io.image(path).then(function (response) {
                if (disposed || ticket !== generation || response.stale) {
                    return;
                }
                if (!response.ok) {
                    self.error(i18n.t(response.status === 401 || response.status === 403
                        ? deniedKey : unavailableKey));
                    return;
                }
                var currentReader = new FileReader();
                reader = currentReader;
                currentReader.onload = function () {
                    if (!disposed && ticket === generation) {
                        reader = null;
                        if (typeof currentReader.result === "string") {
                            self.imageUrl(currentReader.result);
                        } else {
                            self.error(i18n.t(unavailableKey));
                        }
                    }
                };
                currentReader.onerror = function () {
                    if (!disposed && ticket === generation) {
                        reader = null;
                        self.error(i18n.t(unavailableKey));
                    }
                };
                currentReader.readAsDataURL(response.data);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    self.error(i18n.t(unavailableKey));
                }
            });
        }

        var source = ko.isObservable(params.src) ? params.src : null;
        var sourceSubscription = source ? source.subscribe(load) : null;
        var identity = session.generation.subscribe(load);
        var grants = session.grants.subscribe(load);
        var locale = contentLocale.current.subscribe(load);
        load();

        self.dispose = function () {
            disposed = true;
            generation++;
            clearImage();
            if (sourceSubscription) {
                sourceSubscription.dispose();
            }
            identity.dispose();
            grants.dispose();
            locale.dispose();
        };
    }

    return { viewModel: AuthenticatedImage, template: template };
});
