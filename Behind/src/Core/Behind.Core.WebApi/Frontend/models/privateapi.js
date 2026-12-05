define(["models/http", "models/i18n", "models/invalidation"], function (http, i18n, invalidation) {
    var error = function (response) {
        var data = response && response.data;
        return (data && (data.message || data.detail || data.title)) || i18n.t("privateMessages.requestFailed");
    };
    var query = function (values) {
        return Object.keys(values).map(function (key) {
            return encodeURIComponent(key) + "=" + encodeURIComponent(values[key]);
        }).join("&");
    };
    return {
        get: http.get,
        post: function (url, body) {
            return http.post(url, body).then(function (response) {
                return invalidation.after("notifications", response);
            });
        },
        error: error,
        query: query
    };
});
