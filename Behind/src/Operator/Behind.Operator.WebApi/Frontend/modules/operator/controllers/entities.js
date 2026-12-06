define(["modules/operator/viewmodels/entities", "modules/operator/models/managementcomponents"],
    function (EntityViewModel) {
    return function Controller(context) {
        this.exec = function () {
            var model = new EntityViewModel();
            context.renderView("<operator-entities-tab params=\"model: $data\"></operator-entities-tab>", model);
            model.activate();
        };
    };
});
