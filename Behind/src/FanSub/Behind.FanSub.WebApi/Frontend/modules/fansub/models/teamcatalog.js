define(["models/http"], function (http) {
    return {
        list: function (page, search, language) {
            var url = "/fansub/catalog/teams?page=" + encodeURIComponent(page)
                + "&search=" + encodeURIComponent(search || "");
            if (language) {
                url += "&language=" + encodeURIComponent(language);
            }
            return http.get(url);
        },
        get: function (id) {
            return http.get("/fansub/catalog/teams/" + encodeURIComponent(id));
        }
    };
});
