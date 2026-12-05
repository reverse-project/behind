define(["models/notifications", "models/session", "bootstrap", "text!components/notificationbell.html"], function (notifications, session, bootstrap, template) {
    var sequence = 0;
    return {
        viewModel: {
            createViewModel: function (params, componentInfo) {
                var state = notifications.create(true);
                var disposed = false;
                var element = componentInfo && componentInfo.element;
                var dispose = state.dispose;
                state.previewId = "notification-preview-" + (++sequence);
                var toggle = function () {
                    return element && element.querySelector(".behind-notification-bell");
                };
                state.closePreview = function () {
                    var button = toggle();
                    var dropdown = button && bootstrap.Dropdown.getInstance(button);
                    if (dropdown) {
                        dropdown.hide();
                    }
                    var navigation = element && element.closest(".navbar-collapse");
                    if (navigation && navigation.classList.contains("show")) {
                        bootstrap.Collapse.getOrCreateInstance(navigation, { toggle: false }).hide();
                    }
                    return true;
                };
                state.openPreview = function (item) {
                    var owner = session.generation();
                    return state.open(item).then(function () {
                        if (!disposed && owner === session.generation() && !state.error()) {
                            state.closePreview();
                        }
                    });
                };
                state.dispose = function () {
                    disposed = true;
                    var button = toggle();
                    var dropdown = button && bootstrap.Dropdown.getInstance(button);
                    if (dropdown) {
                        dropdown.dispose();
                    }
                    dispose();
                };
                state.load();
                return state;
            }
        },
        template: template
    };
});
