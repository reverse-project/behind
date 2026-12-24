define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/editorio",
    "text!modules/fansub/components/releasearchive.html"],
function (ko, i18n, session, contentLocale, io, template) {
    function ReleaseArchive(params) {
        var self = this;
        var releaseId = ko.unwrap(params.releaseId);
        var generation = 0;
        var disposed = false;
        self.busy = ko.observable(false);
        self.error = ko.observable("");
        self.download = function () {
            if (self.busy()) {
                return Promise.resolve();
            }
            var ticket = ++generation;
            self.busy(true);
            self.error("");
            return io.download("/fansub/reader/releases/" + encodeURIComponent(releaseId) + "/archive")
                .then(function (response) {
                    if (disposed || ticket !== generation || response.stale) {
                        return;
                    }
                    if (!response.ok) {
                        self.error(i18n.t(response.status === 403 ? "fansub.reader.archiveDenied"
                            : response.status === 404 ? "fansub.reader.archiveUnavailable"
                                : response.status === 413 ? "fansub.reader.archiveTooLarge" : "fansub.reader.archiveError"));
                        return;
                    }
                    var url = URL.createObjectURL(response.data);
                    var link;
                    try {
                        link = document.createElement("a");
                        link.href = url;
                        link.download = "release-" + releaseId + ".zip";
                        document.body.appendChild(link);
                        link.click();
                    } finally {
                        if (link) {
                            link.remove();
                        }
                        setTimeout(function () { URL.revokeObjectURL(url); }, 0);
                    }
                }).catch(function () {
                    if (!disposed && ticket === generation) {
                        self.error(i18n.t("fansub.reader.archiveError"));
                    }
                }).finally(function () {
                    if (!disposed && ticket === generation) {
                        self.busy(false);
                    }
                });
        };
        function reset() {
            generation++;
            self.busy(false);
            self.error("");
        }
        var identity = session.generation.subscribe(reset);
        var grants = session.grants.subscribe(reset);
        var locale = contentLocale.current.subscribe(reset);
        self.dispose = function () {
            disposed = true;
            generation++;
            identity.dispose();
            grants.dispose();
            locale.dispose();
        };
    }
    return { viewModel: ReleaseArchive, template: template };
});
