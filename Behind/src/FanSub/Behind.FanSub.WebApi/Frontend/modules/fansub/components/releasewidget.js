define(["ko", "models/i18n", "text!modules/fansub/components/releasewidget.html"],
function (ko, i18n, template) {
    function ReleaseWidget(params) {
        this.items = ko.observableArray(ko.unwrap(params.items) || []);
        this.date = i18n.date;
        this.t = i18n.t;
    }

    return { viewModel: ReleaseWidget, template: template };
});
