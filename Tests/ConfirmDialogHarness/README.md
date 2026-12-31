# Confirmation dialog browser tests

Drives the real `wwwroot/js/confirm-dialog.js` and `wwwroot/css/confirm-dialog.css` in Chromium against
forms that mirror the app's markup, and a tiny server that counts the POST requests it actually receives.
It proves actions run **only after explicit confirmation** (cancel / Esc / backdrop send nothing), that
double submits are blocked, that validation runs before any prompt, and that wording/tone are correct.

    # from this folder
    ln -s ../../wwwroot/css css && ln -s ../../wwwroot/js js
    npm install --prefix vendor bootstrap@5.3.3 jquery@3.7.1 jquery-validation@1.20.0 jquery-validation-unobtrusive@4.0.0
    pip install playwright && playwright install chromium
    python3 server.py &        # serves http://localhost:8766
    python3 run_tests.py       # expects: 42/42 passed

Node/Python are used only for this optional dev-time test tool; the application itself is unchanged
ASP.NET Core MVC.
