define(["ko", "text!modules/operator/views/editor.html", "modules/operator/viewmodels/editor", "modules/operator/models/canvas",
    "modules/operator/models/entityeditorcomponent", "modules/operator/models/managementcomponents"], function (ko, view, OperatorEditorViewModel) {
    return function Controller(context) {
        this.exec = function () {
            var model = new OperatorEditorViewModel();
            context.renderView(view, model);
            ko.utils.domNodeDisposal.addDisposeCallback(document.getElementById("operator-editor"), model.dispose);
            model.activate();
        };
    };
});
