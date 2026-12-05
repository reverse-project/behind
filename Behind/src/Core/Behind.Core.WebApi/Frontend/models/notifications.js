define(["ko", "models/http", "models/session", "models/i18n", "models/pager", "models/invalidation", "models/webpush"], function (ko, http, session, i18n, createPager, invalidation, push) {
    var safeLink = function (link) {
        try {
            var url = new URL(link || "#/notifications", window.location.origin);
            if (url.origin === window.location.origin && url.pathname === "/" && url.hash.indexOf("#/") === 0) {
                return url.hash;
            }
        } catch (error) {
            return "#/notifications";
        }
        return "#/notifications";
    };

    var create = function (poll) {
        var alive = true;
        var generation = 0;
        var mutation = 0;
        var timer = null;
        var state = {
            isSignedIn: session.isSignedIn,
            items: ko.observableArray([]),
            unreadCount: ko.observable(0),
            folder: ko.observable("inbox"),
            loading: ko.observable(false),
            busy: ko.observable(false),
            error: ko.observable(""),
            t: i18n.t,
            dateTime: i18n.dateTime,
            push: push,
            safeLink: safeLink
        };
        state.pager = createPager(function () { return state.load(); });
        var current = function (ticket, owner) {
            return alive && ticket === generation && owner === session.generation() && session.isSignedIn();
        };
        var stopTimer = function () {
            if (timer !== null) {
                window.clearTimeout(timer);
                timer = null;
            }
        };
        var schedule = function () {
            stopTimer();
            var seconds = push.pollIntervalSeconds();
            if (poll && alive && session.isSignedIn() && seconds > 0) {
                timer = window.setTimeout(function () {
                    timer = null;
                    state.load();
                }, seconds * 1000);
            }
        };
        state.load = function () {
            stopTimer();
            var ticket = ++generation;
            var owner = session.generation();
            state.error("");
            if (!session.isSignedIn()) {
                state.items([]);
                state.unreadCount(0);
                state.loading(false);
                state.busy(false);
                return Promise.resolve();
            }
            state.loading(true);
            var url = "/notifications?folder=" + state.folder() + "&page=" + state.pager.page();
            return http.get(url, { "Cache-Control": "no-store" }).then(function (response) {
                if (!current(ticket, owner)) {
                    return;
                }
                if (!response.ok) {
                    state.error(i18n.t("notifications.requestFailed"));
                    return;
                }
                var data = response.data;
                if (state.pager.isOutOfRange(data)) {
                    state.pager.clampIfOutOfRange(data);
                    return state.load();
                }
                state.items(data.items || []);
                state.unreadCount(data.unreadCount || 0);
                state.pager.update(data);
            }).catch(function () {
                if (current(ticket, owner)) {
                    state.error(i18n.t("notifications.requestFailed"));
                }
            }).finally(function () {
                if (current(ticket, owner)) {
                    state.loading(false);
                    schedule();
                }
            });
        };
        state.selectFolder = function (folder) {
            state.folder(folder);
            state.pager.page(1);
            state.items([]);
            return state.load();
        };
        var action = function (item, command, open) {
            if (!alive || !session.isSignedIn() || state.busy()) {
                return Promise.resolve();
            }
            var owner = session.generation();
            var ticket = ++mutation;
            state.busy(true);
            state.error("");
            return http.post("/notifications/" + encodeURIComponent(item.id) + "/" + command, { version: item.version }).then(function (response) {
                if (!alive || ticket !== mutation || owner !== session.generation()) {
                    return;
                }
                if (!response.ok) {
                    state.error(i18n.t(response.status === 409 ? "notifications.conflict" : "notifications.requestFailed"));
                    if (response.status === 409) {
                        return state.load().then(function () {
                            if (alive && owner === session.generation()) {
                                state.error(i18n.t("notifications.conflict"));
                            }
                        });
                    }
                    return;
                }
                if (open) {
                    window.location.hash = safeLink(item.link);
                }
                return invalidation.invalidate("notifications");
            }).catch(function () {
                if (alive && ticket === mutation && owner === session.generation()) {
                    state.error(i18n.t("notifications.requestFailed"));
                }
            }).finally(function () {
                if (alive && ticket === mutation && owner === session.generation()) {
                    state.busy(false);
                }
            });
        };
        state.read = function (item) { return action(item, "read", false); };
        state.archive = function (item) { return action(item, "archive", false); };
        state.restore = function (item) { return action(item, "restore", false); };
        state.open = function (item) {
            if (item.isRead) {
                window.location.hash = safeLink(item.link);
                return Promise.resolve();
            }
            return action(item, "read", true);
        };
        var reset = function () {
            ++generation;
            ++mutation;
            stopTimer();
            state.items([]);
            state.unreadCount(0);
            state.loading(false);
            state.busy(false);
            state.error("");
            state.folder("inbox");
            state.pager.update({ page: 1, pageCount: 0, total: 0 });
            return state.load();
        };
        var identitySubscription = session.generation.subscribe(reset);
        var invalidationSubscription = invalidation.subscribe("notifications", state.load);
        var pollingSubscription = push.pollIntervalSeconds.subscribe(schedule);
        state.dispose = function () {
            alive = false;
            ++generation;
            ++mutation;
            stopTimer();
            state.items([]);
            state.unreadCount(0);
            state.loading(false);
            state.busy(false);
            identitySubscription.dispose();
            invalidationSubscription.dispose();
            pollingSubscription.dispose();
            Object.keys(state.pager).forEach(function (key) {
                if (state.pager[key] && typeof state.pager[key].dispose === "function") {
                    state.pager[key].dispose();
                }
            });
        };
        return state;
    };
    return { create: create, safeLink: safeLink };
});
