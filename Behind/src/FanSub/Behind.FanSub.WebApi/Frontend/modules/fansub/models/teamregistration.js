define(["models/http"], function (http) {
    var path = "/fansub/team-registration-requests";
    var guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

    function validResponse(data) {
        return data && typeof data.teamId === "string" && guid.test(data.teamId)
            && Number.isSafeInteger(data.teamVersion) && data.teamVersion > 0
            && typeof data.requestId === "string" && guid.test(data.requestId)
            && Number.isSafeInteger(data.requestVersion) && data.requestVersion > 0;
    }

    return {
        submit: function (profile) {
            return http.post(path, profile).then(function (response) {
                if (response.ok && !validResponse(response.data)) {
                    throw new Error("Invalid team registration response.");
                }
                return response;
            });
        }
    };
});
