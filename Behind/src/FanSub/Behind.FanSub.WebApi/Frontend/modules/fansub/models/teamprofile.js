define(["models/http"], function (http) {
    return {
        listWorks: function (page, teamId) {
            return http.get("/fansub/catalog/intellectual-properties?page=" + encodeURIComponent(page)
                + "&search=&teamId=" + encodeURIComponent(teamId));
        }
    };
});
