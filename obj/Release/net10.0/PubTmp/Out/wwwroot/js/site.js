// Sidebar navigation.
// - Desktop (>= 992px): the hamburger collapses/expands the sidebar; the choice is remembered.
// - Tablet/mobile: the sidebar is an off-canvas panel opened by the hamburger (body.sidebar-open).
(function () {
    const toggleBtn = document.getElementById('sidebarToggleBtn');
    const backdrop = document.getElementById('sidebarBackdrop');
    if (!toggleBtn) return;

    const desktop = window.matchMedia('(min-width: 992px)');
    const STORAGE_KEY = 'petrocore.sidebarCollapsed';

    function readCollapsed() { try { return localStorage.getItem(STORAGE_KEY) === '1'; } catch (e) { return false; } }
    function writeCollapsed(v) { try { localStorage.setItem(STORAGE_KEY, v ? '1' : '0'); } catch (e) { /* storage unavailable */ } }

    function syncAria() {
        const open = desktop.matches
            ? !document.body.classList.contains('sidebar-collapsed')
            : document.body.classList.contains('sidebar-open');
        toggleBtn.setAttribute('aria-expanded', String(open));
        toggleBtn.setAttribute('aria-label', open ? 'Close navigation' : 'Open navigation');
    }

    function closeMobileSidebar() {
        document.body.classList.remove('sidebar-open');
        syncAria();
    }

    if (desktop.matches && readCollapsed()) document.body.classList.add('sidebar-collapsed');
    syncAria();

    toggleBtn.addEventListener('click', function () {
        if (desktop.matches) {
            const collapsed = document.body.classList.toggle('sidebar-collapsed');
            writeCollapsed(collapsed);
        } else {
            document.body.classList.toggle('sidebar-open');
        }
        syncAria();
    });

    backdrop?.addEventListener('click', function () { closeMobileSidebar(); toggleBtn.focus(); });
    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape' && document.body.classList.contains('sidebar-open')) { closeMobileSidebar(); toggleBtn.focus(); }
    });

    // Leaving the mobile breakpoint must not leave the overlay state behind.
    desktop.addEventListener('change', function () {
        document.body.classList.remove('sidebar-open');
        document.body.classList.toggle('sidebar-collapsed', desktop.matches && readCollapsed());
        syncAria();
    });

    // Close the off-canvas sidebar after navigating to a link inside it.
    document.querySelectorAll('.app-sidebar .side-link').forEach(function (link) {
        link.addEventListener('click', function () { if (!desktop.matches) closeMobileSidebar(); });
    });
})();

// Module 9 — Real-time notifications via SignalR.
// Connects once per authenticated page load; shows a Bootstrap toast for each
// notification pushed from the server (override requests, low fuel, etc).

(function () {
    const bodyHasNav = document.querySelector('.app-sidebar, .app-topbar');
    if (!bodyHasNav) return;

    // Only attempt a hub connection if the user is logged in (nav shows Logout link).
    const isAuthenticated = document.querySelector('form[action*="Logout"]') !== null;
    if (!isAuthenticated || typeof signalR === 'undefined') return;

    let container = document.getElementById('notificationToastContainer');
    if (!container) {
        container = document.createElement('div');
        container.id = 'notificationToastContainer';
        document.body.appendChild(container);
    }

    const connection = new signalR.HubConnectionBuilder()
        .withUrl('/hubs/notifications')
        .withAutomaticReconnect()
        .build();

    connection.on('ReceiveNotification', function (notification) {
        const toast = document.createElement('div');
        toast.className = 'toast align-items-center show mb-2';
        toast.setAttribute('role', 'alert');
        toast.setAttribute('aria-live', 'assertive');
        toast.setAttribute('aria-atomic', 'true');
        const row = document.createElement('div');
        row.className = 'd-flex';
        const body = document.createElement('div');
        body.className = 'toast-body';
        body.textContent = notification.Message || '';
        const close = document.createElement('button');
        close.type = 'button';
        close.className = 'btn-close me-2 m-auto';
        close.setAttribute('aria-label', 'Close notification');
        close.addEventListener('click', function () { toast.remove(); });
        row.append(body, close);
        toast.appendChild(row);
        container.appendChild(toast);

        setTimeout(() => toast.remove(), 8000);

        // Keep the top-bar bell badge current without a page reload.
        let badge = document.getElementById('notificationUnreadBadge');
        if (!badge) {
            const bell = document.querySelector('a.icon-btn[href*="Notifications"]');
            if (bell) {
                badge = document.createElement('span');
                badge.id = 'notificationUnreadBadge';
                badge.className = 'icon-btn-badge';
                badge.textContent = '0';
                bell.appendChild(badge);
            }
        }
        if (badge) {
            const current = parseInt(badge.textContent, 10);
            badge.textContent = String((isNaN(current) ? 0 : current) + 1);
        }
    });

    connection.start().catch(err => console.error('SignalR connection failed:', err));
})();
