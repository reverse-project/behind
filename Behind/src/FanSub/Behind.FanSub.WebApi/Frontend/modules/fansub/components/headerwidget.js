define(["ko", "models/i18n", "text!modules/fansub/components/headerwidget.html"], function (ko, i18n, template) {
    function HeaderWidget(params) {
        this.items = ko.observableArray(ko.unwrap(params.items) || []);
        this.t = i18n.t;
    }

    return { viewModel: HeaderWidget, template: template };
});
