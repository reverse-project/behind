define(["ko", "models/session", "modules/database-migrator/models/databasemigrator"], function (ko, session, migrator) {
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
            self.running.dispose();
        };

        self.refresh();
    };
});
