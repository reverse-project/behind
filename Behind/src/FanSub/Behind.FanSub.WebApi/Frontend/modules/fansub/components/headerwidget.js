define(["ko", "text!modules/fansub/components/headerwidget.html"], function (ko, template) {
    function HeaderWidget(params) {
        this.items = ko.observableArray(ko.unwrap(params.items) || []);
    }

    return { viewModel: HeaderWidget, template: template };
});
