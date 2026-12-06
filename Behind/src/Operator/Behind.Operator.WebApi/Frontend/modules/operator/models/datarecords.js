define(["models/http", "models/results", "models/i18n", "modules/operator/models/numbers"], function (http, results, i18n, numbers) {
    var outcome = results.create({});
    var failures = { 400: "operator.records.invalid", 401: results.sessionExpired, 403: "operator.records.denied",
        404: "operator.records.notFound", 409: "operator.records.conflict" };
    function collection(model) { return "/operator/data-models/" + encodeURIComponent(model) + "/records"; }
    function read(url) {
        return http.getJsonText(url).then(function (response) {
            var result = outcome.loaded(response, failures);
            if (result.ok) { result.data = numbers.parse(result.data); }
            return result;
        });
    }
    function change(url, message) {
        return http.post(url).then(function (response) { return outcome.saved(response, message, failures); });
    }
    return {
        list: function (model, page, deleted) {
            return read(collection(model) + "?page=" + encodeURIComponent(page) + (deleted ? "&deleted=true" : ""))
                .then(function (result) {
                    if (!result.ok) { return result; }
                    var page = result.data.records;
                    if (["page", "pageCount", "pageSize", "total"].some(function (name) { return !Number.isSafeInteger(Number(page[name])); })) {
                        return { ok: false, message: i18n.t("operator.records.pageTooLarge") };
                    }
                    ["page", "pageCount", "pageSize", "total"].forEach(function (name) { page[name] = Number(page[name]); });
                    return result;
                });
        },
        history: function (model, id) { return read(collection(model) + "/" + encodeURIComponent(id) + "/versions"); },
        get: function (model, id, version) {
            return read(collection(model) + "/" + encodeURIComponent(id) + "/versions/" + encodeURIComponent(String(version)));
        },
        save: function (model, version, values, expectedVersion, expectedKey) {
            return http.postJsonText("/operator/data-models/" + encodeURIComponent(model) + "/versions/" +
                encodeURIComponent(String(version)) + "/records",
                numbers.stringify({ expectedVersion: expectedVersion, expectedKey: expectedKey, values: values }))
                .then(function (response) {
                    var result = outcome.loaded(response, failures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        remove: function (model, id) { return change(collection(model) + "/" + encodeURIComponent(id) + "/delete", "operator.records.deleted"); },
        restore: function (model, id) { return change(collection(model) + "/" + encodeURIComponent(id) + "/restore", "operator.records.restored"); },
        hardDelete: function (model, id) { return change(collection(model) + "/" + encodeURIComponent(id) + "/hard/delete", "operator.records.permanentlyDeleted"); }
    };
});
