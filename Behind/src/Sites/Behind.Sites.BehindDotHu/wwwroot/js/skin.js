(function () {
    var bindSkipLink = function () {
        var link = document.querySelector(".bh-skip-link");
        var main = document.getElementById("main-container");

        if (link && main) {
            link.addEventListener("click", function () {
                main.focus();
                main.scrollIntoView();
            });

            window.require(["config"], function () {
                window.require(["ko", "models/i18n"], function (ko, i18n) {
                    ko.applyBindings(i18n, link);
                });
            });
        }
    };

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", bindSkipLink, { once: true });
    } else {
        bindSkipLink();
    }
})();
