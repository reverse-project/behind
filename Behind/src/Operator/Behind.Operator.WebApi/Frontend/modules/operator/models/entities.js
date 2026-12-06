define(["models/http", "models/results", "models/i18n", "modules/operator/models/numbers"], function (http, results, i18n, numbers) {
    var outcome = results.create({ "version-conflict": "operator.error.conflict" });
    var readFailures = { 401: results.sessionExpired, 403: "operator.error.readDenied", 404: "operator.error.notFound" };
    var writeFailures = { 400: "operator.error.invalid", 401: results.sessionExpired, 403: "operator.error.writeDenied",
        404: "operator.error.notFound", 409: "operator.error.conflict" };
    var deleteFailures = { 401: results.sessionExpired, 403: "operator.error.deleteDenied", 404: "operator.error.notFound",
        409: "operator.entityManager.referenced" };

    function read(url) {
        return http.getJsonText(url).then(function (response) {
            var result = outcome.loaded(response, readFailures);
            if (result.ok) { result.data = numbers.parse(result.data); }
            return result;
        });
    }

    function path(id) { return "/operator/entities/" + encodeURIComponent(id); }
    return {
        list: function (query) {
            return read("/operator/entities?page=" + encodeURIComponent(query.page) + (query.deleted ? "&deleted=true" : ""))
                .then(function (result) {
                    if (!result.ok) { return result; }
                    var page = result.data.entities;
                    var fields = ["page", "pageCount", "pageSize", "total"];
                    if (fields.some(function (name) { return !Number.isSafeInteger(Number(page[name])); })) {
                        return { ok: false, message: i18n.t("operator.error.pageTooLarge") };
                    }
                    fields.forEach(function (name) { page[name] = Number(page[name]); });
                    return result;
                });
        },
        get: function (id) { return read(path(id)); },
        history: function (id) { return read(path(id) + "/versions"); },
        version: function (id, version) { return read(path(id) + "/versions/" + encodeURIComponent(String(version))); },
        save: function (document, expectedVersion) {
            return http.postJsonText("/operator/entities", numbers.stringify({ expectedVersion: expectedVersion, document: document }))
                .then(function (response) {
                    var result = outcome.saved(response, "operator.done.saved", writeFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        activate: function (id, version) {
            return http.post(path(id) + "/versions/" + encodeURIComponent(String(version)) + "/activate")
                .then(function (response) { return outcome.saved(response, "operator.entityManager.activated", writeFailures); });
        },
        remove: function (id) {
            return http.post(path(id) + "/delete")
                .then(function (response) { return outcome.saved(response, "operator.done.deleted", deleteFailures); });
        },
        restore: function (id) {
            return http.post(path(id) + "/restore")
                .then(function (response) { return outcome.saved(response, "operator.done.restored", deleteFailures); });
        },
        hardDelete: function (id) {
            return http.post(path(id) + "/hard/delete")
                .then(function (response) { return outcome.saved(response, "operator.entityManager.permanentlyDeleted", deleteFailures); });
        }
    };
});
