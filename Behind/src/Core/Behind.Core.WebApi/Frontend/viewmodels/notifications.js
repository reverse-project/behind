define(["ko", "models/notifications"], function (ko, notifications) {
    ko.bindingHandlers.notificationsDispose = {
        init: function (element, valueAccessor) {
            ko.utils.domNodeDisposal.addDisposeCallback(element, function () { valueAccessor().dispose(); });
        }
    };
    return function () {
        var state = notifications.create(false);
        state.activate = function () {
            return Promise.all([state.load(), state.push.refresh()]);
        };
        return state;
    };
});
