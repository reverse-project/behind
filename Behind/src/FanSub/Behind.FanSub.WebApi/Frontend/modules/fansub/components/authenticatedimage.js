define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/editorio",
    "text!modules/fansub/components/authenticatedimage.html"],
function (ko, i18n, session, contentLocale, io, template) {
    function AuthenticatedImage(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        var reader = null;
        var objectUrl = null;
        var imageBlob = null;
        var fallbackAttempted = false;
        self.imageUrl = ko.observable("");
        self.error = ko.observable("");
        self.alt = params.alt || "";
        self.className = ko.unwrap(params.className) || "";
        self.width = ko.unwrap(params.width) || null;
        self.height = ko.unwrap(params.height) || null;
        var deniedKey = ko.unwrap(params.deniedKey) || "fansub.covers.previewDenied";
        var unavailableKey = ko.unwrap(params.unavailableKey) || "fansub.covers.previewUnavailable";
        self.imageLoaded = function (model, event) {
            if (!disposed && event && event.currentTarget
                && event.currentTarget.getAttribute("src") === self.imageUrl()
                && typeof params.onLoad === "function") {
                params.onLoad(ko.unwrap(params.src));
            }
        };
        self.imageFailed = function (model, event) {
            if (event && event.currentTarget
                && event.currentTarget.getAttribute("src") !== self.imageUrl()) {
                return;
            }
            if (objectUrl && imageBlob && !fallbackAttempted) {
                fallback();
                return;
            }

            clearImage();
            self.error(i18n.t(unavailableKey));
        };

        function clearImage() {
            self.imageUrl("");
            if (reader) {
                reader.abort();
                reader = null;
            }
            if (objectUrl) {
                URL.revokeObjectURL(objectUrl);
                objectUrl = null;
            }
            imageBlob = null;
            fallbackAttempted = false;
        }

        function readDataUrl(blob, ticket) {
            var currentReader = new FileReader();
            reader = currentReader;
            currentReader.onload = function () {
                if (!disposed && ticket === generation) {
                    reader = null;
                    imageBlob = null;
                    if (typeof currentReader.result === "string") {
                        self.imageUrl(currentReader.result);
                        self.error("");
                    } else {
                        self.error(i18n.t(unavailableKey));
                    }
                }
            };
            currentReader.onerror = function () {
                if (!disposed && ticket === generation) {
                    reader = null;
                    imageBlob = null;
                    self.error(i18n.t(unavailableKey));
                }
            };
            currentReader.readAsDataURL(blob);
        }

        function fallback() {
            fallbackAttempted = true;
            URL.revokeObjectURL(objectUrl);
            objectUrl = null;
            self.imageUrl("");
            try {
                readDataUrl(imageBlob, generation);
            } catch (error) {
                clearImage();
                self.error(i18n.t(unavailableKey));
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
                imageBlob = response.data;
                objectUrl = URL.createObjectURL(imageBlob);
                self.imageUrl(objectUrl);
            }).catch(function () {
                if (!disposed && ticket === generation) {
                    clearImage();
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
