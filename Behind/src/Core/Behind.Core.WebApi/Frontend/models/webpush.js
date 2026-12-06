define(["ko", "models/http", "models/session", "models/i18n"], function (ko, http, session, i18n) {
    var browserSupport = window.isSecureContext && "serviceWorker" in navigator && "PushManager" in window && "Notification" in window;
    var ios = /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
    var installed = navigator.standalone === true || (window.matchMedia && window.matchMedia("(display-mode: standalone)").matches);
    var supported = browserSupport && (!ios || installed);
    var state = {
        supported: !!supported,
        needsInstall: ios && !installed,
        enabled: ko.observable(false),
        active: ko.observable(false),
        busy: ko.observable(false),
        error: ko.observable(""),
        pollIntervalSeconds: ko.observable(0)
    };
    var publicKey = "";
    var queue = Promise.resolve();
    var serialize = function (work) {
        queue = queue.catch(function () {}).then(work);
        return queue;
    };
    var current = function (owner) {
        return owner === session.generation() && session.isSignedIn();
    };
    var registration = function () {
        return browserSupport ? navigator.serviceWorker.getRegistration("/") : Promise.resolve(null);
    };
    var clearDevice = async function () {
        var worker = await registration();
        if (!worker) {
            return;
        }
        if (worker.active) {
            worker.active.postMessage({ type: "notifications-clear" });
        }
        var subscription = await worker.pushManager.getSubscription();
        if (subscription) {
            await subscription.unsubscribe();
        }
    };
    var config = async function (owner) {
        if (!current(owner)) {
            return;
        }
        state.error("");
        state.active(false);
        state.enabled(false);
        publicKey = "";
        var response;
        try {
            response = await http.get("/notifications/push/config", { "Cache-Control": "no-store" });
        } catch (error) {
            await clearDevice();
            throw error;
        }
        if (!current(owner)) {
            return;
        }
        if (!response.ok) {
            state.error(i18n.t("notifications.pushFailed"));
            await clearDevice();
            return;
        }
        publicKey = response.data.publicKey || "";
        state.enabled(response.data.enabled === true && !!publicKey);
        var seconds = Number(response.data.pollIntervalSeconds);
        state.pollIntervalSeconds(Number.isFinite(seconds) && seconds > 0 ? seconds : 0);
        if (!supported) {
            return;
        }
        var worker = await registration();
        var subscription = worker && await worker.pushManager.getSubscription();
        if (!current(owner)) {
            return;
        }
        state.active(false);
        if (!subscription) {
            return;
        }
        var own;
        try {
            own = await http.get("/notifications/push/subscriptions", { "Cache-Control": "no-store" });
        } catch (error) {
            await clearDevice();
            throw error;
        }
        if (!current(owner)) {
            return;
        }
        if (own.ok && state.enabled() && own.data.some(function (item) { return item.endpoint === subscription.endpoint; })) {
            state.active(true);
        } else {
            await clearDevice();
            if (!own.ok && current(owner)) {
                state.error(i18n.t("notifications.pushFailed"));
            }
        }
    };
    var reset = function () {
        var owner = session.generation();
        state.enabled(false);
        state.active(false);
        state.busy(false);
        state.error("");
        state.pollIntervalSeconds(0);
        publicKey = "";
        var cleanup = clearDevice().catch(function () {
            if (owner === session.generation()) {
                state.error(i18n.t("notifications.pushFailed"));
            }
        });
        serialize(async function () {
            await cleanup;
            await config(owner);
        }).catch(function () {
            if (owner === session.generation()) {
                state.error(i18n.t("notifications.pushFailed"));
            }
        });
    };
    session.generation.subscribe(reset);
    var keyBytes = function (value) {
        var padding = "=".repeat((4 - value.length % 4) % 4);
        var bytes = window.atob((value + padding).replace(/-/g, "+").replace(/_/g, "/"));
        return Uint8Array.from(bytes, function (character) { return character.charCodeAt(0); });
    };
    var removeOwnEndpoint = async function (owner, endpoint) {
        if (!current(owner)) {
            return;
        }
        var own = await http.get("/notifications/push/subscriptions", { "Cache-Control": "no-store" });
        if (!current(owner) || !own.ok) {
            return;
        }
        for (var item of own.data) {
            if (!current(owner)) {
                return;
            }
            if (item.endpoint === endpoint) {
                await http.delete("/notifications/push/subscriptions/" + encodeURIComponent(item.id) +
                    "?version=" + encodeURIComponent(item.version));
            }
        }
    };
    state.enable = function () {
        if (!supported || state.needsInstall || !state.enabled() || state.busy() || !session.isSignedIn()) {
            return Promise.resolve();
        }
        var owner = session.generation();
        var key = publicKey;
        state.busy(true);
        state.error("");
        state.active(false);
        var consent;
        try {
            consent = Promise.resolve(window.Notification.requestPermission()).catch(function () { return null; });
        } catch (error) {
            state.busy(false);
            state.error(i18n.t("notifications.pushFailed"));
            return Promise.resolve();
        }
        return serialize(async function () {
            var permission = await consent;
            if (!current(owner)) {
                return;
            }
            if (!state.enabled() || publicKey !== key) {
                state.error(i18n.t("notifications.pushUnavailable"));
                return;
            }
            if (permission !== "granted") {
                state.error(i18n.t(permission === null ? "notifications.pushFailed" : "notifications.pushDenied"));
                return;
            }
            var worker = await navigator.serviceWorker.register("/notification-worker.js", { scope: "/" });
            await navigator.serviceWorker.ready;
            if (!current(owner)) {
                return;
            }
            var subscription;
            try {
                subscription = await worker.pushManager.getSubscription();
                if (!subscription) {
                    subscription = await worker.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: keyBytes(key) });
                }
                if (!current(owner)) {
                    await clearDevice();
                    return;
                }
                var value = subscription.toJSON();
                var response = await http.post("/notifications/push/subscriptions", { endpoint: value.endpoint, keys: value.keys });
                if (!response.ok || !current(owner)) {
                    await clearDevice();
                    if (!response.ok && current(owner)) {
                        await removeOwnEndpoint(owner, subscription.endpoint);
                    }
                    if (current(owner)) {
                        state.error(i18n.t("notifications.pushFailed"));
                    }
                    return;
                }
                state.active(true);
            } catch (error) {
                await clearDevice();
                if (subscription && current(owner)) {
                    await removeOwnEndpoint(owner, subscription.endpoint);
                }
                throw error;
            }
        }).catch(function () {
            if (current(owner)) {
                state.error(i18n.t("notifications.pushFailed"));
            }
        }).finally(function () {
            if (owner === session.generation()) {
                state.busy(false);
            }
        });
    };
    state.disable = function (force) {
        if (!supported || (state.busy() && force !== true) || !session.isSignedIn()) {
            return Promise.resolve();
        }
        var owner = session.generation();
        state.busy(true);
        state.error("");
        return serialize(async function () {
            if (!current(owner)) {
                return;
            }
            var worker = await registration();
            var subscription = worker && await worker.pushManager.getSubscription();
            var failed = false;
            try {
                var own = subscription && await http.get("/notifications/push/subscriptions", { "Cache-Control": "no-store" });
                if (!current(owner)) {
                    return;
                }
                failed = own && !own.ok;
                if (own && own.ok) {
                    var entries = own.data.filter(function (item) { return item.endpoint === subscription.endpoint; });
                    for (var item of entries) {
                        if (!current(owner)) {
                            return;
                        }
                        var response = await http.delete("/notifications/push/subscriptions/" + encodeURIComponent(item.id) +
                            "?version=" + encodeURIComponent(item.version));
                        failed = failed || !response.ok;
                    }
                }
            } catch (error) {
                failed = true;
            }
            await clearDevice();
            if (current(owner)) {
                state.active(false);
                if (failed) {
                    state.error(i18n.t("notifications.pushDisableFailed"));
                }
            }
        }).catch(function () {
            if (current(owner)) {
                state.error(i18n.t("notifications.pushFailed"));
            }
        }).finally(function () {
            if (owner === session.generation()) {
                state.busy(false);
            }
        });
    };
    session.registerIdentityCleanup(function () {
        return state.disable(true);
    });
    state.refresh = function () {
        var owner = session.generation();
        return serialize(function () { return config(owner); }).catch(function () {
            if (current(owner)) {
                state.error(i18n.t("notifications.pushFailed"));
            }
        });
    };
    var initialOwner = session.generation();
    serialize(function () {
        return session.isSignedIn() ? config(initialOwner) : clearDevice();
    }).catch(function () {
        if (initialOwner === session.generation()) {
            state.error(i18n.t("notifications.pushFailed"));
        }
    });
    return state;
});
