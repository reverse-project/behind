define(["models/http", "models/results"], function (http, results) {
    var failure = {
        401: results.sessionExpired,
        403: "databaseMigrator.denied",
        409: "databaseMigrator.busy"
    };
    var outcome = results.create({});

    return {
        status: function () {
            return http.get("/database-migrator/status").then(function (response) {
                return outcome.loaded(response, failure);
            });
        },
        start: function () {
            return http.post("/database-migrator/start").then(function (response) {
                return outcome.saved(response, "databaseMigrator.started", failure);
            });
        },
        abort: function () {
            return http.post("/database-migrator/abort").then(function (response) {
                return outcome.saved(response, "databaseMigrator.aborted", failure);
            });
        }
    };
});
