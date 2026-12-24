define(["models/http", "models/session", "models/contentlocale"], function (http, session, contentLocale) {
    function request(method, path, body) {
        var owner = session.generation();
        var locale = contentLocale.current();
        var signedIn = session.isSignedIn();
        var url = new URL(path, window.location.origin);
        if (url.origin !== window.location.origin || !url.pathname.startsWith("/fansub/")) {
            return Promise.reject(new Error("Invalid FanSub endpoint."));
        }

        function send() {
            var headers = {};
            var token = session.accessToken();
            if (token) {
                headers.Authorization = "Bearer " + token;
            }
            if (locale) {
                headers["X-Content-Locale"] = locale;
            }
            if (body) {
                headers["Content-Type"] = body.type || "application/octet-stream";
            }
            return fetch(url.href, { method: method, headers: headers, body: body, redirect: "error" }).then(function (response) {
                if (owner !== session.generation()) {
                    return { ok: false, status: 0, stale: true };
                }
                if (response.ok && method === "GET") {
                    return response.blob().then(function (blob) {
                        return owner === session.generation()
                            ? { ok: true, status: response.status, data: blob }
                            : { ok: false, status: 0, stale: true };
                    });
                }
                return response.text().then(function (text) {
                    var data = null;
                    if (text) {
                        try {
                            data = JSON.parse(text);
                        } catch (error) {
                            data = text;
                        }
                    }
                    return owner === session.generation()
                        ? { ok: response.ok, status: response.status, data: data }
                        : { ok: false, status: 0, stale: true };
                });
            });
        }

        return send().then(function (response) {
            if (response.status !== 401 || !signedIn || owner !== session.generation()) {
                return response;
            }
            return http.loadSession().then(function (renewal) {
                if (renewal.ok && renewal.data && renewal.data.refreshed && owner === session.generation()) {
                    return send();
                }
                return owner === session.generation() ? response : { ok: false, status: 0, stale: true };
            });
        });
    }

    return {
        upload: function (path, file) { return request("POST", path, file); },
        image: function (path) { return request("GET", path); },
        download: function (path) { return request("GET", path); }
    };
});
