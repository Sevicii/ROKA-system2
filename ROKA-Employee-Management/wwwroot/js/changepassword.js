// Change Password page: show / hide each password field (same icons as the Sign In page).
(function () {
    "use strict";

    document.querySelectorAll(".cp-toggle").forEach(function (button) {
        var input = document.getElementById(button.dataset.target);
        var icon = button.querySelector("img");
        if (!input || !icon) return;

        button.addEventListener("click", function () {
            var show = input.type === "password";
            input.type = show ? "text" : "password";
            icon.src = show ? button.dataset.iconShow : button.dataset.iconHide;
            button.setAttribute("aria-pressed", String(show));
            button.setAttribute("aria-label", button.getAttribute("aria-label").replace(show ? "Show" : "Hide", show ? "Hide" : "Show"));
        });
    });
})();
