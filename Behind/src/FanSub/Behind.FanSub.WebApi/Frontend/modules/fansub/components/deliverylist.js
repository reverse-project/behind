define(["ko", "models/i18n", "models/session", "models/contentlocale", "modules/fansub/models/editorio",
    "text!modules/fansub/components/deliverylist.html"],
function (ko, i18n, session, contentLocale, io, template) {
    function DeliveryList(params) {
        var self = this;
        var generation = 0;
        var disposed = false;
        self.items = params.items;
        self.canDelete = ko.isObservable(params.canDelete) ? params.canDelete : ko.observable(!!params.canDelete);
        self.showDeleted = ko.isObservable(params.showDeleted) ? params.showDeleted : ko.observable(!!params.showDeleted);
        self.canManageDeletedRecords = ko.isObservable(params.canManageDeletedRecords)
            ? params.canManageDeletedRecords : ko.observable(!!params.canManageDeletedRecords);
        self.disabled = ko.isObservable(params.disabled) ? params.disabled : ko.observable(!!params.disabled);
        self.error = ko.observable("");
        self.busy = ko.observable(false);
        self.validLink = function (item) {
            return typeof item.address === "string" && !/[\s\u0000-\u001f\u007f]/.test(item.address)
                && ((item.kind === 1 && /^https?:\/\//i.test(item.address))
                    || (item.kind === 2 && /^magnet:\?/i.test(item.address)));
        };
        self.remove = function (item) {
            return params.remove && params.remove(item);
        };
        self.restore = function (item) {
            return params.restore && params.restore(item);
        };
        self.hardDelete = function (item) {
            return params.hardDelete && params.hardDelete(item);
        };
        self.download = function (item) {
            if (self.busy() || !item.downloadUrl) { return Promise.resolve(); }
            var ticket = generation;
            self.busy(true);
            self.error("");
            return io.download(item.downloadUrl).then(function (response) {
                if (disposed || generation !== ticket || response.stale) { return; }
                if (!response.ok) {
                    self.error(i18n.t("fansub.delivery.downloadFailed"));
                    return;
                }
                var url = URL.createObjectURL(response.data);
                var link;
                try {
                    link = document.createElement("a");
                    link.href = url;
                    link.download = item.name;
                    document.body.appendChild(link);
                    link.click();
                } finally {
                    if (link) { link.remove(); }
                    setTimeout(function () { URL.revokeObjectURL(url); }, 0);
                }
            }).catch(function () {
                if (!disposed && generation === ticket) {
                    self.error(i18n.t("fansub.delivery.downloadFailed"));
                }
            }).finally(function () {
                if (!disposed && generation === ticket) { self.busy(false); }
            });
        };
        function reset() { generation++; self.busy(false); self.error(""); }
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
    return { viewModel: DeliveryList, template: template };
});
