define(["ko", "text!modules/operator/views/entity-editor.html", "modules/operator/models/datarecordscomponent"], function (ko, template) {
    if (!ko.components.isRegistered("operator-entity-editor")) {
        ko.components.register("operator-entity-editor", {
            template: template,
            viewModel: { createViewModel: function (params) { return { editor: params.editor }; } }
        });
    }
});
