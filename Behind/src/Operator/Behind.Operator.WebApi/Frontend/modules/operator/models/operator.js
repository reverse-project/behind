define(["models/http", "models/results", "models/paging", "models/i18n", "modules/operator/models/numbers"], function (http, results, paging, i18n, numbers) {
    var outcome = results.create({ "version-conflict": "operator.error.conflict" });
    var readFailures = { 401: results.sessionExpired, 403: "operator.error.readDenied", 404: "operator.error.notFound" };
    var writeFailures = { 400: "operator.error.invalid", 401: results.sessionExpired, 403: "operator.error.writeDenied",
        404: "operator.error.notFound", 409: "operator.error.conflict" };
    var executionFailures = { 400: "operator.run.invalid", 401: results.sessionExpired, 403: "operator.error.writeDenied",
        404: "operator.error.notFound" };
    var deleteFailures = { 401: results.sessionExpired, 403: "operator.error.deleteDenied",
        404: "operator.error.notFound", 409: "operator.error.referenced" };

    return {
        list: function (query) {
            return http.getJsonText("/operator/graphs?" + paging.paging(query) + (query.deleted ? "&deleted=true" : ""))
                .then(function (response) {
                    var result = outcome.loaded(response, readFailures);
                    if (!result.ok) { return result; }
                    result.data = numbers.parse(result.data);
                    var page = result.data.graphs;
                    var fields = ["page", "pageCount", "pageSize", "total"];
                    if (fields.some(function (name) { return !Number.isSafeInteger(Number(page[name])); })) {
                        return { ok: false, message: i18n.t("operator.error.pageTooLarge") };
                    }
                    fields.forEach(function (name) { page[name] = Number(page[name]); });
                    return result;
                });
        },
        get: function (id) {
            return http.getJsonText("/operator/graphs/" + encodeURIComponent(id))
                .then(function (response) {
                    var result = outcome.loaded(response, readFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        history: function (id) {
            return http.getJsonText("/operator/graphs/" + encodeURIComponent(id) + "/versions")
                .then(function (response) {
                    var result = outcome.loaded(response, readFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        version: function (id, version) {
            return http.getJsonText("/operator/graphs/" + encodeURIComponent(id) + "/versions/" + encodeURIComponent(String(version)))
                .then(function (response) {
                    var result = outcome.loaded(response, readFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    else { result.status = response.status; }
                    return result;
                });
        },
        activateVersion: function (id, version) {
            return http.post("/operator/graphs/" + encodeURIComponent(id) + "/versions/" + encodeURIComponent(String(version)) + "/activate")
                .then(function (response) { return outcome.saved(response, "operator.version.activated", writeFailures); });
        },
        capabilities: function () {
            return http.get("/operator/capabilities")
                .then(function (response) { return outcome.loaded(response, readFailures); });
        },
        connections: function () {
            return http.get("/operator/connections").then(function (response) { return outcome.loaded(response, readFailures); });
        },
        secrets: function () {
            return http.getJsonText("/operator/secrets").then(function (response) {
                var result = outcome.loaded(response, readFailures);
                if (result.ok) { result.data = numbers.parse(result.data); }
                return result;
            });
        },
        secretOwners: function (search) {
            return http.get("/operator/secrets/owners?limit=100&search=" + encodeURIComponent(search || ""))
                .then(function (response) { return outcome.loaded(response, writeFailures); });
        },
        readSecret: function (id, version) {
            return http.post("/operator/secrets/" + encodeURIComponent(id) + "/value?version=" + encodeURIComponent(String(version)))
                .then(function (response) { return outcome.loaded(response, writeFailures); });
        },
        createSecret: function (value) {
            return http.post("/operator/secrets", value)
                .then(function (response) { return outcome.loaded(response, writeFailures); });
        },
        updateSecret: function (id, value) {
            return http.putJsonText("/operator/secrets/" + encodeURIComponent(id), numbers.stringify(value))
                .then(function (response) {
                    var result = outcome.loaded(response, writeFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        saveConnection: function (id, value) {
            return http.put("/operator/connections/" + encodeURIComponent(id), value)
                .then(function (response) { return outcome.loaded(response, writeFailures); });
        },
        deleteConnection: function (id) {
            return http.delete("/operator/connections/" + encodeURIComponent(id))
                .then(function (response) { return outcome.saved(response, "operator.done.deleted", deleteFailures); });
        },
        saveMap: function (document, expectedVersion, entities) {
            return http.postJsonText("/operator/graph-maps", numbers.stringify({ expectedVersion: expectedVersion, document: document, entities: entities }))
                .then(function (response) {
                    var result = outcome.saved(response, "operator.done.saved", writeFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        validateMap: function (document, entities) {
            return http.postJsonText("/operator/graph-maps/validate", numbers.stringify({ document: document, entities: entities }))
                .then(function (response) {
                    var result = outcome.loaded(response, writeFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        execute: function (id, version, inputs) {
            return http.postJsonText("/operator/graphs/" + encodeURIComponent(id) + "/versions/" +
                encodeURIComponent(String(version)) + "/runs", numbers.stringify({ inputs: inputs }))
                .then(function (response) {
                    var result = outcome.loaded(response, executionFailures);
                    if (result.ok) { result.data = numbers.parse(result.data); }
                    return result;
                });
        },
        remove: function (id) {
            return http.post("/operator/graphs/" + encodeURIComponent(id) + "/delete")
                .then(function (response) { return outcome.saved(response, "operator.done.deleted", deleteFailures); });
        },
        restore: function (id) {
            return http.post("/operator/graphs/" + encodeURIComponent(id) + "/restore")
                .then(function (response) { return outcome.saved(response, "operator.done.restored", deleteFailures); });
        },
        hardDelete: function (id) {
            return http.post("/operator/graphs/" + encodeURIComponent(id) + "/hard/delete")
                .then(function (response) { return outcome.saved(response, "operator.done.permanentlyDeleted", deleteFailures); });
        }
    };
});
