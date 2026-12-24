document.querySelector(".bh-skip-link").addEventListener("click", function () {
    var main = document.getElementById("main-container");
    if (main) {
        main.focus();
        main.scrollIntoView();
    }
});
