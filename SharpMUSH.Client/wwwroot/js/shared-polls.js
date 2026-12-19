// Reads the portal repeats for a character (an application's unread count, who is online), made once for every tab
// that shows that character. terminal-share-worker.js runs one of these for the whole browser; terminal-share.js
// runs one in the page where there is no shared worker. SharedPolls is the C# side.
//
// A tab watches a route under its character's key, with how often to read it and its session token. The first watch
// of a route reads it at once and then on a timer, at the shortest interval any watcher asked for; a later watch of
// the same route is answered with the last result, when it is no older than its interval, and reads it at once
// otherwise. Every result goes to every tab watching. A refresh reads it now, unless a read is under way (the refresh
// gets that one's answer) or the last answer is fresh enough for it. The read goes out with the token of the tab
// that last gave one; a 401 tries another watching tab's token before it is passed on. The timer stops once no tab
// watches the route.
(function (scope) {
    "use strict";

    // How long a read waits for its answer.
    var TIMEOUT_MS = 30000;

    scope.SharpMUSHSharedPolls = function (env) {
        // key + "\n" + url -> { url, every, timer, last: { status, body, at }, reading, watchers: [watcher], token }
        var routes = {};

        function post(watcher, status, body) {
            try {
                watcher.port.postMessage({ op: "polled", id: watcher.id, status: status, body: body });
            } catch (e) { /* the page is gone: forgotten on the next sweep */ }
        }

        function shortest(route) {
            var every = 0;
            for (var i = 0; i < route.watchers.length; i++) {
                var asked = route.watchers[i].every;
                if (asked > 0 && (every === 0 || asked < every)) every = asked;
            }
            return every;
        }

        function schedule(route) {
            var every = shortest(route);
            if (every === route.every) return;
            if (route.timer !== null) env.clearInterval(route.timer);
            route.every = every;
            route.timer = every > 0 ? env.setInterval(function () { read(route); }, every) : null;
        }

        function tokens(route) {
            var list = [];
            if (route.token) list.push(route.token);
            for (var i = route.watchers.length - 1; i >= 0; i--) {
                var token = route.watchers[i].token;
                if (token && list.indexOf(token) < 0) list.push(token);
            }
            return list.length > 0 ? list : [null];
        }

        function ask(route, list, index) {
            var token = list[index];
            var headers = token ? { Authorization: "Bearer " + token } : {};
            var request;
            try {
                var init = { headers: headers, credentials: "include", cache: "no-store" };
                // A read that never settles would hold every later read of the route: it gives up as unanswered.
                if (typeof AbortSignal !== "undefined" && typeof AbortSignal.timeout === "function") init.signal = AbortSignal.timeout(TIMEOUT_MS);
                request = Promise.resolve(env.fetch(route.url, init));
            } catch (e) {
                request = Promise.reject(e);
            }
            return request
                .then(function (response) {
                    return response.text().then(function (body) { return { status: response.status, body: body }; });
                })
                .then(function (answer) {
                    if (answer.status === 401 && index + 1 < list.length) return ask(route, list, index + 1);
                    if (answer.status !== 401) route.token = token;
                    return answer;
                }, function () {
                    return { status: 0, body: null };
                });
        }

        function read(route) {
            if (route.reading !== null) return route.reading;
            route.reading = ask(route, tokens(route), 0).then(function (answer) {
                route.reading = null;
                route.last = { status: answer.status, body: answer.body, at: env.now() };
                var watchers = route.watchers.slice();
                for (var i = 0; i < watchers.length; i++) post(watchers[i], answer.status, answer.body);
            });
            return route.reading;
        }

        function find(port, id) {
            for (var name in routes) {
                if (!Object.prototype.hasOwnProperty.call(routes, name)) continue;
                var route = routes[name];
                for (var i = 0; i < route.watchers.length; i++) {
                    if (route.watchers[i].port === port && route.watchers[i].id === id) return { name: name, route: route, index: i };
                }
            }
            return null;
        }

        function drop(found) {
            found.route.watchers.splice(found.index, 1);
            if (found.route.watchers.length > 0) {
                schedule(found.route);
                return;
            }
            if (found.route.timer !== null) env.clearInterval(found.route.timer);
            delete routes[found.name];
        }

        function fresh(route, ms) {
            return route.last !== null && env.now() - route.last.at < ms;
        }

        return {
            // A tab watches url for its character (key) every ms (0: only when refreshed), sending token.
            watch: function (port, id, key, url, every, token) {
                var name = key + "\n" + url;
                var route = routes[name];
                if (!route) route = routes[name] = { url: url, every: 0, timer: null, last: null, reading: null, watchers: [], token: null };
                var watcher = { port: port, id: id, every: every > 0 ? every : 0, token: token || null };
                route.watchers.push(watcher);
                if (token) route.token = token;
                schedule(route);
                if (route.reading !== null) return;
                if (route.last !== null && (watcher.every === 0 || fresh(route, watcher.every))) post(watcher, route.last.status, route.last.body);
                else read(route);
            },

            // Reads the route now for every tab watching it, unless an answer younger than within ms is there: then
            // the asking tab gets that one.
            refresh: function (port, id, token, within) {
                var found = find(port, id);
                if (!found) return;
                var route = found.route;
                var watcher = route.watchers[found.index];
                if (token) watcher.token = route.token = token;
                if (route.reading === null && within > 0 && fresh(route, within)) {
                    post(watcher, route.last.status, route.last.body);
                    return;
                }
                read(route);
            },

            unwatch: function (port, id) {
                var found = find(port, id);
                if (found) drop(found);
            },

            // A page that went: every watch it held goes.
            forget: function (port) {
                for (var name in routes) {
                    if (!Object.prototype.hasOwnProperty.call(routes, name)) continue;
                    var route = routes[name];
                    for (var i = route.watchers.length - 1; i >= 0; i--) {
                        if (route.watchers[i].port === port) drop({ name: name, route: route, index: i });
                    }
                }
            }
        };
    };
})(typeof self !== "undefined" ? self : this);
