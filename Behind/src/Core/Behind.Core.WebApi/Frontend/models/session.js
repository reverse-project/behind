define(["jquery", "ko"], function ($, ko) {
    var storageKey = "behind.session";
    var impersonatorKey = "behind.impersonator";

    var restore = function (key) {
        try {
            return JSON.parse(window.localStorage.getItem(key));
        } catch (error) {
            return null;
        }
    };

    var tokens = ko.observable(restore(storageKey));
    var stashed = ko.observable(restore(impersonatorKey));
    var verified = ko.observable(false);
    var identityCleanup = function () { return Promise.resolve(); };

    var sessionIdentity = function (token) {
        if (!token) {
            return null;
        }

        try {
            var payload = token.split(".")[1].replace(/-/g, "+").replace(/_/g, "/");
            var sessionId = JSON.parse(window.atob(payload)).session_id;
            return typeof sessionId === "string" && sessionId ? sessionId : token;
        } catch (error) {
            return token;
        }
    };

    var generation = ko.observable(0);
    ko.pureComputed(function () {
        var current = tokens();
        return sessionIdentity(current && current.accessToken);
    }).subscribe(function () {
        generation(generation() + 1);
    });

    window.addEventListener("storage", function (event) {
        if (event.storageArea !== window.localStorage) {
            return;
        }

        if (event.key === null || event.key === storageKey) {
            tokens(restore(storageKey));
        }

        if (event.key === null || event.key === impersonatorKey) {
            stashed(restore(impersonatorKey));
        }
    });

    var persist = function (value) {
        window.localStorage.setItem(storageKey, JSON.stringify(value));
        tokens(value);
    };

    var stash = function (value) {
        if (value === null) {
            window.localStorage.removeItem(impersonatorKey);
        } else {
            window.localStorage.setItem(impersonatorKey, JSON.stringify(value));
        }

        stashed(value);
    };

    var begin = function (response) {
        return {
            accessToken: response.accessToken,
            refreshToken: response.refreshToken,
            expires: response.expires
        };
    };

    return {
        registerIdentityCleanup: function (cleanup) {
            identityCleanup = cleanup;
        },
        prepareIdentityChange: function () {
            return identityCleanup();
        },
        generation: ko.pureComputed(function () { return generation(); }),
        isSignedIn: ko.pureComputed(function () {
            return tokens() !== null;
        }),
        accessToken: function () {
            var current = tokens();
            return current ? current.accessToken : null;
        },
        refreshHeaders: function () {
            var current = tokens();
            return current && current.refreshToken ? { "X-Refresh-Token": current.refreshToken } : {};
        },
        displayName: ko.pureComputed(function () {
            var current = tokens();
            return current ? current.displayName || "" : "";
        }),
        identify: function (displayName, grants) {
            var current = tokens();

            if (current && (current.displayName !== displayName || !current.grants
                || current.grants.length !== grants.length || current.grants.some(function (grant, index) {
                    return grant !== grants[index];
                }))) {
                persist($.extend({}, current, { displayName: displayName, grants: grants }));
            }
        },
        grants: ko.pureComputed(function () {
            var current = tokens();
            return current && current.grants ? current.grants : null;
        }),
        hasGrant: function (name) {
            var current = tokens();
            return !!current && !!current.grants && current.grants.indexOf(name) >= 0;
        },
        renew: function (refreshed) {
            var current = tokens();

            if (current) {
                persist($.extend({}, current, {
                    accessToken: refreshed.accessToken,
                    expires: refreshed.expires,
                    refreshToken: refreshed.refreshToken
                }));
            }
        },
        start: function (response) {
            stash(null);
            persist(begin(response));
        },
        confirmImpersonation: function (impersonated) {
            if (impersonated === false) {
                stash(null);
            }

            verified(true);
        },
        isImpersonating: ko.pureComputed(function () {
            return verified() && stashed() !== null && tokens() !== null;
        }),
        impersonate: function (response) {
            verified(true);
            stash(tokens());
            persist(begin(response));
        },
        stopImpersonating: function () {
            var original = stashed();

            stash(null);

            if (original) {
                persist(original);
            } else {
                window.localStorage.removeItem(storageKey);
                tokens(null);
            }
        },
        end: function () {
            window.localStorage.removeItem(storageKey);
            tokens(null);
            stash(null);
        }
    };
});
