define(["ko", "models/session", "models/i18n", "modules/database-migrator/models/databasemigrator"], function (ko, session, i18n, migrator) {
    return function DatabaseMigratorViewModel() {
        var self = this;
        var pollTimer = null;
        var refreshTicket = 0;
        var disposed = false;
        self.isSignedIn = session.isSignedIn;
        self.canManage = ko.pureComputed(function () {
            return session.hasGrant("RawDatabase.Manage");
        });
        self.state = ko.observable("Idle");
        self.stage = ko.observable("");
        self.rowsCopied = ko.observable(0);
        self.message = ko.observable("");
        self.error = ko.observable("");
        self.busy = ko.observable(false);
        self.stateLabel = ko.pureComputed(function () {
            return i18n.tOr("databaseMigrator.state." + self.state(), self.state());
        });
        self.stageLabel = ko.pureComputed(function () {
            var stage = self.stage();
            if (stage.indexOf("copy:") === 0) {
                return i18n.tOr("databaseMigrator.copyTable", stage, [stage.substring(5)]);
            }
            if (stage.indexOf("incremental:") === 0) {
                return i18n.tOr("databaseMigrator.incrementalTable", stage, [stage.substring(12)]);
            }
            return stage
                ? i18n.tOr("databaseMigrator.stage." + stage, stage)
                : "";
        });
        self.running = ko.pureComputed(function () {
            return ["Queued", "Running", "Aborting"].indexOf(self.state()) >= 0;
        });

        var schedulePoll = function () {
            if (pollTimer !== null) {
                window.clearTimeout(pollTimer);
                pollTimer = null;
            }

            if (self.running()) {
                pollTimer = window.setTimeout(function () {
                    pollTimer = null;
                    self.refresh();
                }, 1000);
            }
        };

        self.refresh = function () {
            var ticket = ++refreshTicket;
            return migrator.status().then(function (result) {
                if (disposed || ticket !== refreshTicket) {
                    return;
                }
                if (result.ok) {
                    self.state(result.data.state);
                    self.stage(result.data.stage);
                    self.rowsCopied(result.data.rowsCopied);
                    self.error(result.data.error || "");
                } else {
                    self.message(result.message);
                }
                schedulePoll();
            });
        };

        self.start = function () {
            self.busy(true);
            return migrator.start().then(function (result) {
                self.message(result.message);
                self.busy(false);
                return self.refresh();
            });
        };

        self.abort = function () {
            self.busy(true);
            return migrator.abort().then(function (result) {
                self.message(result.message);
                self.busy(false);
                return self.refresh();
            });
        };

        self.dispose = function () {
            disposed = true;
            refreshTicket++;
            if (pollTimer !== null) {
                window.clearTimeout(pollTimer);
            }
            self.canManage.dispose();
            self.stateLabel.dispose();
            self.stageLabel.dispose();
            self.running.dispose();
        };

        self.refresh();
    };
});
