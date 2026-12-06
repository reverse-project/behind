define(["modules/operator/viewmodels/reports", "modules/operator/models/managementcomponents"],
    function (ReportsViewModel) {
    return function Controller(context) {
        this.exec = function () {
            var model = new ReportsViewModel();
            context.renderView("<operator-reports-tab params=\"model: $data\"></operator-reports-tab>", model);
            model.activate();
        };
    };
});
