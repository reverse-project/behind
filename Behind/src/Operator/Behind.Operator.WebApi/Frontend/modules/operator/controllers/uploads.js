define(["ko", "text!modules/operator/views/uploads.html", "modules/operator/viewmodels/uploads"],
    function (ko, view, UploadsViewModel) {
    return function Controller(context) {
        this.exec = function () {
            var model = new UploadsViewModel();
            context.renderView(view, model);
            ko.utils.domNodeDisposal.addDisposeCallback(document.getElementById("operator-uploads"), model.dispose);
            model.activate();
        };
    };
});
