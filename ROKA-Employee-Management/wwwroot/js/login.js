/* =========================================================
   ROKA – Login page behavior
   Place at: wwwroot/js/login.js
   Every element is looked up by the same id used in login.html
   (and exposed to tests as data-testid with the identical value).
   Server-side errors are rendered by Login.cshtml into the same elements.
   ========================================================= */
(function () {
    "use strict";

    var form = document.getElementById("login-form");
    var emailInput = document.getElementById("login-email-input");
    var emailError = document.getElementById("login-email-error");
    var passwordInput = document.getElementById("login-password-input");
    var passwordError = document.getElementById("login-password-error");
    var toggleButton = document.getElementById("login-password-toggle");
    var toggleIcon = document.getElementById("login-password-toggle-icon");
    var formError = document.getElementById("login-form-error");
    var submitButton = document.getElementById("login-submit-button");

    if (!form) return;

    /* ---------- Show / hide password ---------- */
    // Icon URLs come from the Razor view (data-icon-*), so virtual paths stay correct.
    var ICON_HIDE = toggleButton.getAttribute("data-icon-hide"); // masked  (crossed eye)
    var ICON_SHOW = toggleButton.getAttribute("data-icon-show"); // visible (open eye)

    toggleButton.addEventListener("click", function () {
        var reveal = passwordInput.type === "password";
        passwordInput.type = reveal ? "text" : "password";
        toggleIcon.src = reveal ? ICON_SHOW : ICON_HIDE;
        toggleButton.setAttribute("aria-pressed", String(reveal));
        toggleButton.setAttribute("aria-label", reveal ? "Hide password" : "Show password");
        passwordInput.focus();
    });

    /* ---------- Validation helpers ---------- */
    var EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

    function setError(input, errorEl, message) {
        if (message) {
            errorEl.textContent = message;
            errorEl.hidden = false;
            input.setAttribute("aria-invalid", "true");
        } else {
            errorEl.textContent = "";
            errorEl.hidden = true;
            input.removeAttribute("aria-invalid");
        }
    }

    function validateEmail() {
        var value = emailInput.value.trim();
        var message = "";
        if (!value) message = "Email is required.";
        else if (!EMAIL_PATTERN.test(value)) message = "Enter a valid email address.";
        setError(emailInput, emailError, message);
        return !message;
    }

    function validatePassword() {
        var message = passwordInput.value ? "" : "Password is required.";
        setError(passwordInput, passwordError, message);
        return !message;
    }

    function clearFormError() {
        formError.textContent = "";
        formError.hidden = true;
    }

    // Validate on blur, then clear errors live as the user fixes them.
    emailInput.addEventListener("blur", validateEmail);
    passwordInput.addEventListener("blur", validatePassword);
    emailInput.addEventListener("input", function () {
        clearFormError();
        if (emailInput.hasAttribute("aria-invalid")) validateEmail();
    });
    passwordInput.addEventListener("input", function () {
        clearFormError();
        if (passwordInput.hasAttribute("aria-invalid")) validatePassword();
    });

    /* ---------- Submit ---------- */
    form.addEventListener("submit", function (event) {
        var emailOk = validateEmail();
        var passwordOk = validatePassword();

        if (!emailOk || !passwordOk) {
            event.preventDefault();
            (emailOk ? passwordInput : emailInput).focus();
            return;
        }

        // Valid: let the browser POST the form to Account/Login (server re-validates).
        // Disable the button so a double-click can't submit twice.
        submitButton.setAttribute("aria-busy", "true");
        window.setTimeout(function () { submitButton.disabled = true; }, 0);
    });

    /* ---------- Small public API for the backend phase / tests ---------- */
    window.RokaLogin = {
        showError: function (message) {
            formError.textContent = message;
            formError.hidden = false;
        },
        setBusy: function (busy) {
            submitButton.disabled = !!busy;
            submitButton.setAttribute("aria-busy", String(!!busy));
        }
    };
})();
