define(["ko", "text!modules/operator/views/datarecords.html", "modules/operator/viewmodels/datarecords"], function (ko, template, DataRecords) {
    if (!ko.components.isRegistered("operator-data-records")) {
        ko.components.register("operator-data-records", {
            template: template,
            viewModel: { createViewModel: function (params) { return new DataRecords(params.editor); } }
        });
    }
});
