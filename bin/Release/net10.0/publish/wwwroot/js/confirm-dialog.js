/*
 * AppConfirm: the single, central confirmation-popup and toast service.
 *
 * Views never contain popup code. Every state-changing (POST) form is intercepted
 * automatically and the right dialog is chosen from the form's action name
 * (Delete, Approve, Reject, Cancel, ToggleActive, Logout, ...). Views only add
 * optional data-* attributes to supply wording or the affected record:
 *
 *   data-confirm="delete|approve|reject|cancel|save|update|create|submit|override|
 *                 activate|deactivate|enable|disable|generate|regenerate|payment|
 *                 password|review|logout|generic|off"
 *   data-confirm-subject="Station Alpha"          name / reference of the record
 *   data-confirm-subject-from="[name=name]"       read the subject from a field in the form
 *   data-confirm-detail-from="#a | #b option:checked"   extra summary line (joined with " · ")
 *   data-confirm-detail="static detail line"
 *   data-confirm-message="Text with {subject}"    overrides the preset message
 *   data-confirm-title / -button / -cancel / -note / -tone / -icon   further overrides
 *
 * Attributes may sit on the form, on the submit button, or on any ancestor (e.g. <tr>)
 * for the subject. Links/buttons outside forms can use data-confirm too.
 *
 * Security note: this layer is UX only. Authorization, anti-forgery and validation
 * stay enforced on the server for every request.
 *
 * Programmatic use:  AppConfirm.show({ preset: 'delete', subject: 'Vehicle AA-123' }).then(ok => ...)
 *                    AppConfirm.toast({ type: 'success', message: 'Saved.' })
 */
(function () {
    'use strict';

    // ------------------------------------------------------------------ presets
    // icon: warning | danger | success | info | question ; tone: danger | success | warning | info
    const PRESETS = {
        delete:     { icon: 'warning',  tone: 'danger',  title: 'Delete record?',        message: 'Are you sure you want to delete {subject}? This action cannot be undone.', noun: 'this record',   confirm: 'Yes, delete',        loading: 'Deleting…',    focus: 'cancel' },
        approve:    { icon: 'success',  tone: 'success', title: 'Approve request?',      message: 'Are you sure you want to approve {subject}?',                              noun: 'this request',  confirm: 'Yes, approve',       loading: 'Approving…' },
        reject:     { icon: 'warning',  tone: 'warning', title: 'Reject request?',       message: 'Are you sure you want to reject {subject}?',                               noun: 'this request',  confirm: 'Yes, reject',        loading: 'Rejecting…',   focus: 'cancel' },
        cancel:     { icon: 'warning',  tone: 'warning', title: 'Cancel request?',       message: 'Are you sure you want to cancel {subject}?',                               noun: 'this request',  confirm: 'Yes, cancel it',     cancelText: 'No, keep it', loading: 'Cancelling…', focus: 'cancel' },
        save:       { icon: 'question', tone: 'info',    title: 'Save changes?',         message: 'Do you want to save these changes?',                                       noun: 'these changes', confirm: 'Yes, save',          loading: 'Saving…' },
        update:     { icon: 'info',     tone: 'info',    title: 'Update information?',   message: 'Are you sure you want to update this information?',                        noun: 'this information', confirm: 'Yes, update',     loading: 'Updating…' },
        create:     { icon: 'question', tone: 'info',    title: 'Create record?',        message: 'Do you want to create this record?',                                       noun: 'this record',   confirm: 'Yes, create',        loading: 'Creating…' },
        submit:     { icon: 'question', tone: 'info',    title: 'Submit?',               message: 'Are you sure you want to submit {subject}?',                               noun: 'this form',     confirm: 'Yes, submit',        loading: 'Submitting…' },
        override:   { icon: 'question', tone: 'warning', title: 'Submit override request?', message: 'Submit {subject} to the Super Admin for approval? You will not be able to edit it after submission.', noun: 'this override request', confirm: 'Yes, submit request', loading: 'Submitting…' },
        activate:   { icon: 'success',  tone: 'success', title: 'Activate?',             message: 'Are you sure you want to activate {subject}?',                             noun: 'this record',   confirm: 'Yes, activate',      loading: 'Activating…' },
        deactivate: { icon: 'warning',  tone: 'warning', title: 'Deactivate?',           message: 'Are you sure you want to deactivate {subject}?',                           noun: 'this record',   confirm: 'Yes, deactivate',    loading: 'Deactivating…', focus: 'cancel' },
        enable:     { icon: 'success',  tone: 'success', title: 'Enable?',               message: 'Are you sure you want to enable {subject}?',                               noun: 'this record',   confirm: 'Yes, enable',        loading: 'Enabling…' },
        disable:    { icon: 'warning',  tone: 'warning', title: 'Disable?',              message: 'Are you sure you want to disable {subject}?',                              noun: 'this record',   confirm: 'Yes, disable',       loading: 'Disabling…',    focus: 'cancel' },
        toggle:     { icon: 'question', tone: 'warning', title: 'Change status?',        message: 'Are you sure you want to change the status of {subject}?',                 noun: 'this record',   confirm: 'Yes, change it',     loading: 'Updating…' },
        generate:   { icon: 'question', tone: 'info',    title: 'Generate?',             message: 'Are you sure you want to generate {subject} using the current configurations?', noun: 'this document', confirm: 'Yes, generate', loading: 'Generating…' },
        regenerate: { icon: 'warning',  tone: 'warning', title: 'Regenerate?',           message: 'Are you sure you want to regenerate {subject}?',                           noun: 'this document', confirm: 'Yes, regenerate',    loading: 'Regenerating…' },
        payment:    { icon: 'question', tone: 'success', title: 'Confirm payment?',      message: 'Do you want to record this payment and complete the sale?',                noun: 'this payment',  confirm: 'Yes, confirm payment', loading: 'Processing payment…' },
        password:   { icon: 'warning',  tone: 'warning', title: 'Reset password?',       message: 'Are you sure you want to reset the password for {subject}?',               noun: 'this user',     confirm: 'Yes, reset password', loading: 'Resetting…',  focus: 'cancel' },
        review:     { icon: 'question', tone: 'info',    title: 'Mark as reviewed?',     message: 'Are you sure you want to mark {subject} as reviewed?',                     noun: 'this item',     confirm: 'Yes, mark reviewed', loading: 'Saving…' },
        logout:     { icon: 'warning',  tone: 'warning', title: 'Log out?',              message: 'Are you sure you want to log out?',                                        noun: '',              confirm: 'Yes, log out',       loading: 'Logging out…' },
        generic:    { icon: 'question', tone: 'info',    title: 'Please confirm',        message: 'Do you want to continue with this action?',                                noun: 'this item',     confirm: 'Yes, continue',      loading: 'Processing…' }
    };

    // POST actions that must never prompt (searches, language switch, sign-in, previews, inbox read-state).
    const NO_CONFIRM_ACTIONS = /^(login|setlanguage|search|searchvehicle|previewrequest|markread|markallread)$/;

    const ICON_GLYPHS = { warning: '!', danger: '!', info: 'i', question: '?' };
    const SVG_NS = 'http://www.w3.org/2000/svg';

    // ------------------------------------------------------------------ helpers
    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text != null) node.textContent = text;
        return node;
    }
    function svg(pathD) {
        const s = document.createElementNS(SVG_NS, 'svg');
        s.setAttribute('viewBox', '0 0 24 24');
        s.setAttribute('aria-hidden', 'true');
        const p = document.createElementNS(SVG_NS, 'path');
        p.setAttribute('d', pathD);
        s.appendChild(p);
        return s;
    }
    const CHECK = 'M5 12.5l4.5 4.5L19 7.5';
    const CROSS = 'M6 6l12 12M18 6L6 18';

    function readValue(node) {
        if (!node) return '';
        if (node.tagName === 'SELECT') return (node.selectedOptions[0]?.text || '').trim();
        if ('value' in node && node.tagName !== 'BUTTON' && node.tagName !== 'LI') return String(node.value || '').trim();
        return (node.textContent || '').replace(/\s+/g, ' ').trim();
    }
    function attr(name, ...nodes) {
        for (const n of nodes) {
            if (n && n.dataset && n.dataset[name] != null && n.dataset[name] !== '') return n.dataset[name];
        }
        return null;
    }
    function inherited(name, start) {
        const holder = start && start.closest ? start.closest('[data-confirm-' + name.replace(/[A-Z]/g, m => '-' + m.toLowerCase()) + ']') : null;
        return holder ? holder.dataset['confirm' + name[0].toUpperCase() + name.slice(1)] : null;
    }

    // ------------------------------------------------------------------ dialog
    let overlay, dialog, iconBox, titleEl, messageEl, detailEl, noteEl, confirmBtn, cancelBtn;
    let activeResolve = null, lastFocused = null, busy = false, activeOptions = null, hideTimer = null;

    function build() {
        if (overlay) return;
        overlay = el('div', 'ac-overlay');
        overlay.hidden = true;
        dialog = el('div', 'ac-dialog');
        dialog.setAttribute('role', 'alertdialog');
        dialog.setAttribute('aria-modal', 'true');
        dialog.tabIndex = -1;
        iconBox = el('div', 'ac-icon');
        iconBox.setAttribute('aria-hidden', 'true');
        titleEl = el('h2', 'ac-title'); titleEl.id = 'acTitle';
        messageEl = el('p', 'ac-message'); messageEl.id = 'acMessage';
        detailEl = el('p', 'ac-detail');
        noteEl = el('p', 'ac-note');
        const actions = el('div', 'ac-actions');
        cancelBtn = el('button', 'ac-btn ac-cancel'); cancelBtn.type = 'button';
        confirmBtn = el('button', 'ac-btn ac-confirm'); confirmBtn.type = 'button';
        actions.append(cancelBtn, confirmBtn);
        dialog.append(iconBox, titleEl, messageEl, detailEl, noteEl, actions);
        dialog.setAttribute('aria-labelledby', 'acTitle');
        dialog.setAttribute('aria-describedby', 'acMessage');
        overlay.appendChild(dialog);
        document.body.appendChild(overlay);

        cancelBtn.addEventListener('click', () => finish(false));
        confirmBtn.addEventListener('click', onConfirmClick);
        overlay.addEventListener('mousedown', e => { if (e.target === overlay && !busy) finish(false); });
        overlay.addEventListener('keydown', onKeydown);
    }

    function renderMessage(template, subject, noun) {
        messageEl.textContent = '';
        const parts = String(template).split('{subject}');
        parts.forEach((part, i) => {
            if (part) messageEl.appendChild(document.createTextNode(part));
            if (i < parts.length - 1) {
                if (subject) messageEl.appendChild(el('strong', null, subject));
                else messageEl.appendChild(document.createTextNode(noun || 'this item'));
            }
        });
    }

    function setIcon(kind) {
        iconBox.className = 'ac-icon ac-icon-' + kind;
        iconBox.textContent = '';
        if (kind === 'success') iconBox.appendChild(svg(CHECK));
        else if (kind === 'danger') iconBox.appendChild(svg(CROSS));
        else iconBox.textContent = ICON_GLYPHS[kind] || '?';
    }

    function show(options) {
        build();
        if (activeResolve) return Promise.resolve(false); // one dialog at a time
        const preset = PRESETS[options.preset] || PRESETS.generic;
        const o = Object.assign({}, preset, options);
        activeOptions = o;
        const tone = o.tone || preset.tone;
        overlay.className = 'ac-overlay ac-tone-' + tone;
        setIcon(o.icon || preset.icon);
        titleEl.textContent = o.title;
        renderMessage(o.message, o.subject, o.noun);
        detailEl.textContent = o.detail || '';
        detailEl.hidden = !o.detail;
        noteEl.textContent = o.note || '';
        noteEl.hidden = !o.note;
        confirmBtn.textContent = o.confirm;
        cancelBtn.textContent = o.cancelText || 'Cancel';
        confirmBtn.disabled = cancelBtn.disabled = false;
        busy = false;

        clearTimeout(hideTimer);
        lastFocused = document.activeElement;
        overlay.hidden = false;
        document.body.classList.add('ac-lock');
        requestAnimationFrame(() => overlay.classList.add('ac-visible'));
        (o.focus === 'cancel' ? cancelBtn : confirmBtn).focus({ preventScroll: true });

        return new Promise(resolve => { activeResolve = resolve; });
    }

    function onConfirmClick() {
        if (busy) return;
        if (activeOptions && activeOptions.holdOpen) {
            // Keep the dialog up in a loading state until the page navigates; blocks double clicks.
            busy = true;
            overlay.classList.add('ac-busy');
            confirmBtn.disabled = cancelBtn.disabled = true;
            confirmBtn.textContent = '';
            confirmBtn.append(el('span', 'ac-spinner'), document.createTextNode(activeOptions.loading || 'Processing…'));
            const resolve = activeResolve; activeResolve = null; resolve(true);
        } else {
            finish(true);
        }
    }

    function finish(result) {
        const resolve = activeResolve;
        activeResolve = null;
        close();
        if (resolve) resolve(result);
    }

    function close() {
        if (!overlay || overlay.hidden) return;
        overlay.classList.remove('ac-visible', 'ac-busy');
        busy = false;
        const hide = () => { overlay.hidden = true; document.body.classList.remove('ac-lock'); };
        clearTimeout(hideTimer);
        if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) hide(); else hideTimer = setTimeout(hide, 170);
        if (lastFocused && typeof lastFocused.focus === 'function' && document.contains(lastFocused)) lastFocused.focus({ preventScroll: true });
        activeResolve = null;
    }

    function onKeydown(e) {
        if (e.key === 'Escape') {
            if (busy) { e.preventDefault(); return; }
            e.preventDefault(); finish(false); return;
        }
        if (e.key !== 'Tab') return;
        const focusables = [cancelBtn, confirmBtn].filter(b => !b.disabled && b.offsetParent !== null);
        if (!focusables.length) { e.preventDefault(); return; }
        const first = focusables[0], last = focusables[focusables.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
    }

    // ------------------------------------------------------------------ toasts
    function toast(opts) {
        const o = typeof opts === 'string' ? { message: opts } : opts;
        const type = ['success', 'error', 'warning', 'info'].includes(o.type) ? o.type : 'info';
        let stack = document.querySelector('.ac-toast-stack');
        if (!stack) { stack = el('div', 'ac-toast-stack'); document.body.appendChild(stack); }

        const t = el('div', 'ac-toast ac-toast-' + type);
        t.setAttribute('role', type === 'error' ? 'alert' : 'status');
        t.setAttribute('aria-live', type === 'error' ? 'assertive' : 'polite');
        const icon = el('div', 'ac-toast-icon');
        if (type === 'success') icon.appendChild(svg(CHECK));
        else if (type === 'error') icon.appendChild(svg(CROSS));
        else icon.textContent = type === 'warning' ? '!' : 'i';
        const body = el('div', 'ac-toast-body');
        const title = o.title || ({ success: 'Success', error: 'Something went wrong', warning: 'Warning', info: 'Notice' })[type];
        body.append(el('div', 'ac-toast-title', title), el('div', 'ac-toast-text', o.message || ''));
        const closeBtn = el('button', 'ac-toast-close', '×');
        closeBtn.type = 'button'; closeBtn.setAttribute('aria-label', 'Dismiss notification');
        t.append(icon, body, closeBtn);
        stack.appendChild(t);
        requestAnimationFrame(() => t.classList.add('ac-in'));

        let timer = null;
        const remove = () => { clearTimeout(timer); t.classList.remove('ac-in'); setTimeout(() => t.remove(), 260); };
        const arm = () => { timer = setTimeout(remove, o.timeout || (type === 'error' ? 12000 : 6000)); };
        closeBtn.addEventListener('click', remove);
        t.addEventListener('mouseenter', () => clearTimeout(timer));
        t.addEventListener('mouseleave', arm);
        arm();
        return t;
    }

    // ------------------------------------------------------------------ inference
    function actionName(form, submitter) {
        const raw = (submitter && submitter.getAttribute && submitter.getAttribute('formaction')) || form.getAttribute('action') || location.pathname;
        let path;
        try { path = new URL(raw, location.href).pathname; } catch (e) { path = String(raw); }
        const segments = path.split('/').filter(Boolean);
        // skip route ids such as /Stations/Delete/12
        let i = segments.length - 1;
        while (i > 0 && /^(\d+|[0-9a-f-]{32,36})$/i.test(segments[i])) i--;
        return { name: (segments[i] || '').toLowerCase(), controller: (segments[0] || '').toLowerCase() };
    }

    function hasRecordId(form) {
        const idField = form.querySelector('input[type=hidden][name="id" i]');
        return !!(idField && idField.value && idField.value !== '0');
    }

    function inferPreset(form, submitter) {
        const { name, controller } = actionName(form, submitter);
        if (NO_CONFIRM_ACTIONS.test(name)) return null;
        const text = ((submitter && (submitter.textContent || submitter.value || submitter.title)) || '').trim().toLowerCase();

        if (name === 'logout') return 'logout';
        if (/^(delete|remove)/.test(name)) return 'delete';
        if (/^approve/.test(name)) return 'approve';
        if (/^(reject|decline)/.test(name)) return 'reject';
        if (/^cancel/.test(name)) return 'cancel';
        if (/^disable/.test(name)) return 'disable';
        if (/^enable/.test(name)) return 'enable';
        if (/^toggle|^setstatus|^changestatus/.test(name)) {
            if (/deactivat|disabl|pause|suspend|inactiv/.test(text)) return 'deactivate';
            if (/activat|enabl|resume/.test(text)) return 'activate';
            return 'toggle';
        }
        if (/^regenerate/.test(name)) return 'regenerate';
        if (/^generate/.test(name)) return 'generate';
        if (/^submit/.test(name)) return controller === 'override' ? 'override' : 'submit';
        if (/^resetpassword/.test(name)) return 'password';
        if (/^markreviewed/.test(name)) return 'review';
        if (controller === 'fueltransactions' && name === 'create') return 'payment';
        if (/^savedraft/.test(name)) return 'save';
        if (/^(create|register|add)/.test(name)) return 'create';
        if (/^save/.test(name)) return hasRecordId(form) ? 'update' : 'save';
        if (/^(edit|update|assign|record|receipt|stationreceipt|appearance)/.test(name)) return 'update';
        return 'generic';
    }

    function resolveConfig(trigger, form, submitter) {
        const explicit = attr('confirm', submitter, trigger, form);
        if (explicit === 'off' || explicit === 'false' || (form && form.closest('[data-confirm="off"]'))) return null;
        let presetKey = explicit && explicit !== 'auto' ? explicit : null;
        if (!presetKey) {
            presetKey = form ? inferPreset(form, submitter) : 'generic';
            if (!presetKey) return null;
        }
        if (!PRESETS[presetKey]) presetKey = 'generic';

        const src = [submitter, trigger, form].filter(Boolean);
        const cfg = { preset: presetKey };

        // subject: explicit attribute > value read from a form field > nearest ancestor (e.g. <tr>)
        let subject = attr('confirmSubject', ...src);
        if (!subject) {
            const from = attr('confirmSubjectFrom', ...src);
            if (from && form) subject = readValue(form.querySelector(from));
        }
        if (!subject) subject = inherited('subject', form || trigger) || inherited('subject', submitter);
        if (subject) cfg.subject = subject.length > 90 ? subject.slice(0, 87) + '…' : subject;

        // optional extra summary line (e.g. sale total + payment method)
        let detail = attr('confirmDetail', ...src);
        const detailFrom = attr('confirmDetailFrom', ...src);
        if (!detail && detailFrom) {
            detail = detailFrom.split('|').map(s => readValue(document.querySelector(s.trim()))).filter(Boolean).join(' · ');
        }
        if (detail) cfg.detail = detail;

        const map = { confirmTitle: 'title', confirmMessage: 'message', confirmButton: 'confirm', confirmCancel: 'cancelText', confirmNote: 'note', confirmTone: 'tone', confirmIcon: 'icon', confirmLoading: 'loading' };
        Object.keys(map).forEach(k => { const v = attr(k, ...src); if (v) cfg[map[k]] = v; });
        return cfg;
    }

    // ------------------------------------------------------------------ form handling
    const LOCK_TIMEOUT_MS = 60000;

    function submittersOf(form) {
        return Array.from(form.querySelectorAll('button:not([type=button]):not([type=reset]), input[type=submit]'));
    }

    function lockForm(form, submitter) {
        form.dataset.acSubmitting = '1';
        const buttons = submittersOf(form);
        buttons.forEach(b => {
            b.dataset.acWasDisabled = b.disabled ? '1' : '0';
            b.disabled = true;
        });
        const target = submitter || buttons[0];
        if (target && target.tagName === 'BUTTON') {
            target.dataset.acHtml = target.innerHTML;
            target.classList.add('ac-loading');
            target.setAttribute('aria-busy', 'true');
            target.prepend(el('span', 'ac-spinner'));
        }
        form._acTimer = setTimeout(() => { unlockForm(form); close(); }, LOCK_TIMEOUT_MS);
    }

    function unlockForm(form) {
        clearTimeout(form._acTimer);
        delete form.dataset.acSubmitting;
        delete form.dataset.acConfirmed;
        submittersOf(form).forEach(b => {
            if (b.dataset.acWasDisabled === '0') b.disabled = false;
            if (b.dataset.acHtml != null) { b.innerHTML = b.dataset.acHtml; delete b.dataset.acHtml; }
            b.classList.remove('ac-loading');
            b.removeAttribute('aria-busy');
        });
    }

    function findSubmitter(e, form) {
        if (e.submitter) return e.submitter;
        const a = document.activeElement;
        return a && form.contains(a) && /^(button|input)$/i.test(a.tagName) && /submit/i.test(a.type || 'submit') ? a : null;
    }

    function resubmit(form, submitter) {
        if (typeof form.requestSubmit === 'function') {
            try { form.requestSubmit(submitter || undefined); return; } catch (err) { /* fall through */ }
        }
        if (submitter && submitter.name) {
            const hidden = document.createElement('input');
            hidden.type = 'hidden'; hidden.name = submitter.name; hidden.value = submitter.value;
            form.appendChild(hidden);
        }
        HTMLFormElement.prototype.submit.call(form);
    }

    function opensElsewhere(form, submitter) {
        const t = (submitter && submitter.getAttribute('formtarget')) || form.getAttribute('target');
        return !!t && t !== '_self';
    }

    document.addEventListener('submit', function (e) {
        const form = e.target;
        if (!(form instanceof HTMLFormElement)) return;
        if ((form.getAttribute('method') || 'get').toLowerCase() !== 'post') return;

        // Block repeat submissions while a confirmed request is in flight.
        if (form.dataset.acSubmitting === '1') { e.preventDefault(); return; }
        // A validator (jquery-validate / handlers) already rejected this submit: do not prompt.
        if (e.defaultPrevented) { delete form.dataset.acConfirmed; return; }

        const submitter = findSubmitter(e, form);

        const proceed = () => {
            if (opensElsewhere(form, submitter)) return; // new tab/window: nothing to lock
            // Lock after the browser has collected the form data (disabled buttons are not submitted).
            setTimeout(() => { if (!e.defaultPrevented) lockForm(form, submitter); }, 0);
        };

        if (form.dataset.acConfirmed === '1') { delete form.dataset.acConfirmed; proceed(); return; }

        const cfg = resolveConfig(null, form, submitter);
        if (!cfg) { proceed(); return; }

        e.preventDefault();
        cfg.holdOpen = !opensElsewhere(form, submitter);
        show(cfg).then(ok => {
            if (!ok) return; // cancel / close / Esc: nothing is submitted
            form.dataset.acConfirmed = '1';
            resubmit(form, submitter);
            if (cfg.holdOpen) setTimeout(() => { if (form.dataset.acSubmitting !== '1') { delete form.dataset.acConfirmed; close(); } }, 0);
            else close();
        });
    }, false);

    // ------------------------------------------------------------------ links and plain buttons
    document.addEventListener('click', function (e) {
        const trigger = e.target.closest('a[data-confirm], button[type=button][data-confirm]');
        if (!trigger) return;
        if (trigger.dataset.confirm === 'off') return;
        if (trigger.dataset.acOk === '1') { delete trigger.dataset.acOk; return; }
        const cfg = resolveConfig(trigger, null, null);
        if (!cfg) return;
        e.preventDefault();
        cfg.holdOpen = false;
        show(cfg).then(ok => {
            if (!ok) return;
            trigger.dataset.acOk = '1';
            trigger.click();
        });
    }, true);

    // ------------------------------------------------------------------ restore state / flash messages
    window.addEventListener('pageshow', function (e) {
        if (!e.persisted) return;
        document.querySelectorAll('form[data-ac-submitting]').forEach(unlockForm);
        close();
    });

    function showFlash() {
        let hasError = false;
        document.querySelectorAll('[data-flash-type]').forEach(node => {
            const type = node.dataset.flashType;
            if (type === 'error') hasError = true;
            toast({ type: type, message: node.dataset.flashMessage || node.textContent.trim() });
            node.remove();
        });
        // Server round-trip returned validation problems: tell the user without hiding the field errors.
        const summary = document.querySelector('.validation-summary-errors li, .text-danger.validation-summary-errors');
        if (!hasError && summary) toast({ type: 'error', title: 'Could not complete the action', message: 'Please review the highlighted errors and try again.' });
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', showFlash); else showFlash();

    window.AppConfirm = { show: show, close: close, toast: toast, presets: PRESETS };
})();
