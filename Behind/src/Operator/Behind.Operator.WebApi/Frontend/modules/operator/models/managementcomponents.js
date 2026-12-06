define(["ko", "text!modules/operator/views/entities.html", "text!modules/operator/views/reports.html",
    "modules/operator/models/entityeditorcomponent", "modules/operator/models/reportexplorercanvas"],
    function (ko, entities, reports) {
    function register(name, view) {
        if (!ko.components.isRegistered(name)) {
            ko.components.register(name, {
                template: "<!-- ko with: model -->" + view + "<!-- /ko -->",
                viewModel: {
                    createViewModel: function (params) {
                        var model = ko.unwrap(params.model);
                        return { model: model, dispose: function () { model.dispose(); } };
                    }
                }
            });
        }
    }
    register("operator-entities-tab", entities);
    register("operator-reports-tab", reports);
});
