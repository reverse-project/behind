define(["jquery", "controllers/index", "controllers/site", "models/sites"], function ($, IndexController, SiteController, sites) {
    return function HomeController(context) {
        var self = this;

        self.exec = function () {
            return sites.loadIndexRoute().then(function (route) {
                if (!route.ok) {
                    console.error("Custom index route could not be loaded", route.status);
                }
                if (route.ok && route.data && context.follow(route.data)) {
                    return;
                }
                return sites.loadIndex().then(function (result) {
                    var Controller = result.ok ? SiteController : IndexController;
                    var options = result.ok ? $.extend({}, context, { params: {}, loaded: result }) : context;

                    new Controller(options).exec();
                });
            });
        };
    };
});
