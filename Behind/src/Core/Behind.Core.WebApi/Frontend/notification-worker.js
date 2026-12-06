var safeNotificationUrl = function (link) {
    var fallback = new URL("/#/notifications", self.location.origin);
    try {
        var url = new URL(link || fallback.href, self.location.origin);
        if (url.origin === self.location.origin && !url.username && !url.password && url.pathname === "/" && url.hash.indexOf("#/") === 0) {
            return url.href;
        }
    } catch (error) {
        return fallback.href;
    }
    return fallback.href;
};

self.addEventListener("install", function (event) {
    event.waitUntil(self.skipWaiting());
});
self.addEventListener("activate", function (event) {
    event.waitUntil(self.clients.claim());
});
self.addEventListener("message", function (event) {
    if (event.data && event.data.type === "notifications-clear") {
        event.waitUntil(self.registration.getNotifications().then(function (notifications) {
            notifications.forEach(function (notification) { notification.close(); });
        }));
    }
});
self.addEventListener("push", function (event) {
    var payload = {};
    try {
        payload = event.data ? event.data.json() : {};
        if (!payload || typeof payload !== "object") {
            payload = {};
        }
    } catch (error) {
        payload = {};
    }
    event.waitUntil(self.registration.showNotification(
        typeof payload.title === "string" ? payload.title : "Behind",
        {
            body: typeof payload.body === "string" ? payload.body : "",
            data: { link: safeNotificationUrl(payload.link) }
        }
    ));
});
self.addEventListener("notificationclick", function (event) {
    event.notification.close();
    var url = safeNotificationUrl(event.notification.data && event.notification.data.link);
    event.waitUntil(self.clients.matchAll({ type: "window", includeUncontrolled: true }).then(async function (windows) {
        for (var client of windows) {
            try {
                if (new URL(client.url).origin === self.location.origin) {
                    await client.navigate(url);
                    return await client.focus();
                }
            } catch (error) {
                continue;
            }
        }
        return self.clients.openWindow(url);
    }));
});
