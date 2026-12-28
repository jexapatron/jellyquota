// Usage Quota notice.
// Shows a pop-up when the signed-in user has reached a daily limit. It appears once per
// page load, so every refresh shows it again until the limit resets.
// It draws its own pop-up instead of using Jellyfin's internals, which change between versions.
(function () {
    'use strict';

    var shown = {};        // "user|library" pairs already announced on this page load
    var lastUser = null;
    var lastCheck = 0;

    function box() {
        var el = document.getElementById('usageQuotaNotices');
        if (!el) {
            el = document.createElement('div');
            el.id = 'usageQuotaNotices';
            el.setAttribute('role', 'alert');
            el.style.cssText = 'position:fixed;left:1em;right:1em;bottom:calc(1em + env(safe-area-inset-bottom));' +
                'z-index:100000;display:flex;flex-direction:column;align-items:center;gap:.5em;pointer-events:none';
            document.body.appendChild(el);
        }
        return el;
    }

    function toast(text) {
        var item = document.createElement('div');
        item.style.cssText = 'pointer-events:auto;max-width:32em;background:#303030;color:#fff;border-left:4px solid #e5a00d;' +
            'border-radius:4px;padding:.8em 1em;box-shadow:0 4px 12px rgba(0,0,0,.5);cursor:pointer';
        item.textContent = text;           // textContent: library names are never treated as HTML
        item.title = 'Click to dismiss';
        item.onclick = function () { item.remove(); };
        box().appendChild(item);
        setTimeout(function () { item.remove(); }, 15000);
    }

    function check() {
        var api = window.ApiClient;
        if (!api || !api.accessToken || !api.accessToken()) {
            lastUser = null;               // signed out
            return;
        }

        var user = api.getCurrentUserId();
        // Check right after sign-in, then once a minute.
        if (user === lastUser && Date.now() - lastCheck < 60000) {
            return;
        }
        lastUser = user;
        lastCheck = Date.now();

        fetch(api.getUrl('UsageQuota/Me'), {
            headers: { Authorization: 'MediaBrowser Token="' + api.accessToken() + '"' },
            cache: 'no-store'
        })
            .then(function (response) { return response.ok ? response.json() : []; })
            .then(function (libraries) {
                libraries.forEach(function (row) {
                    // Jellyfin may send PascalCase or camelCase names.
                    var exceeded = row.Exceeded !== undefined ? row.Exceeded : row.exceeded;
                    var name = row.Library || row.library;
                    var key = user + '|' + name;
                    if (!exceeded) {
                        delete shown[key]; // reset or lifted: announce again if it happens again
                    } else if (!shown[key]) {
                        shown[key] = true;
                        toast('Daily data limit reached for ' + name + '. It resets at midnight (server time).');
                    }
                });
            })
            .catch(function () { lastCheck = 0; });
    }

    setInterval(check, 3000);
})();
