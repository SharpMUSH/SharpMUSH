// Runs before package scripts inside the verified srcdoc. The port is created by this document,
// so even navigation before its first load cannot redirect a bootstrap or a pending reply.
function bootstrapFrame(channel, hostOrigin) {
    const pair = new MessageChannel();
    const port = pair.port1;
    port.onmessage = event => {
        const data = event.data;
        if (data?.type !== 'init' || data.channel !== channel || data.hostOrigin !== hostOrigin) return;
        const deliver = () => window.dispatchEvent(new MessageEvent('message', {
            data, source: parent, origin: hostOrigin, ports: [port]
        }));
        if (document.readyState !== 'complete') window.addEventListener('load', deliver, { once: true });
        else deliver();
    };
    // The game's theme as it changes while the page is open: the frame cannot see the host's stylesheets, so the host
    // sends its tokens again and they replace the :root rule it wrote into the page.
    port.addEventListener('message', event => {
        const data = event.data;
        if (data?.type !== 'tokens' || data.channel !== channel || !data.tokens || typeof data.tokens !== 'object') return;
        const style = document.getElementById('sharp-tokens');
        if (!style) return;
        style.textContent = ':root{' + Object.entries(data.tokens)
            .filter(([name, value]) => /^--[a-z0-9-]{1,64}$/.test(name) && typeof value === 'string' && value.length <= 2048
                && !/[<>{};\\]|url\(/i.test(value))
            .map(([name, value]) => name + ':' + value).join(';') + '}';
    });
    port.start();
    window.addEventListener('pagehide', () => {
        port.postMessage({ type: 'hosted-dispose', channel });
        port.close();
    }, { once: true });
    parent.postMessage({ type: 'hosted-ready', channel }, hostOrigin === 'null' ? '*' : hostOrigin, [pair.port2]);
}

// The game's theme tokens as the host page has them, for a frame that cannot read the host's stylesheets: every custom
// property on <html> with a plain name and a value that holds no markup, no rule punctuation and nothing to load.
const maxTokens = 400;
export function themeTokens(environment) {
    if (typeof environment.getComputedStyle !== 'function') return {};
    const style = environment.getComputedStyle(environment.document.documentElement);
    const tokens = {};
    for (let i = 0, kept = 0; i < style.length && kept < maxTokens; i++) {
        const name = style[i];
        if (!/^--[a-z0-9-]{1,64}$/.test(name)) continue;
        const value = style.getPropertyValue(name).trim();
        if (value.length === 0 || value.length > 2048 || /[<>{};\\]|url\(/i.test(value)) continue;
        tokens[name] = value; kept++;
    }
    return tokens;
}
const tokenRule = tokens => ':root{' + Object.entries(tokens).map(([name, value]) => name + ':' + value).join(';') + '}';

// Calls send(tokens) whenever the host's theme changes them: its parts are data attributes on <html>, and its tokens a
// <style id="sharp-theme"> the theme provider rewrites. Returns stop(), and settle(tokens), which records tokens the
// frame was given some other way as the ones it has.
function watchTheme(environment, send) {
    if (typeof environment.MutationObserver !== 'function') return { stop() {}, settle() {} };
    let last = JSON.stringify(themeTokens(environment)), timer = null;
    const changed = () => {
        if (timer !== null) return;
        timer = environment.setTimeout(() => {
            timer = null;
            const tokens = themeTokens(environment), text = JSON.stringify(tokens);
            if (text !== last) { last = text; send(tokens); }
        }, 100);
    };
    const observer = new environment.MutationObserver(changed);
    observer.observe(environment.document.documentElement, { attributes: true });
    const theme = environment.document.getElementById('sharp-theme');
    if (theme) observer.observe(theme, { childList: true, characterData: true, subtree: true });
    return {
        stop() { observer.disconnect(); if (timer !== null) environment.clearTimeout(timer); },
        settle(tokens) { last = JSON.stringify(tokens); }
    };
}

const validRooms = rooms => Array.isArray(rooms) && rooms.length >= 1 && rooms.length <= 100
    && rooms.every(id => Number.isInteger(id) && id >= 0 && id <= 2147483647);

// Three attribute names, or nothing for the server's default (X, Y and Z).
const validCoordinates = names => names === undefined
    || (Array.isArray(names) && names.length === 3 && names.every(name => typeof name === 'string' && /^[A-Za-z0-9_`-]{1,64}$/.test(name)));

// One line the player could type, as api/commands takes it: at most 8192 characters, no line break.
const validCommand = command => typeof command === 'string' && command.trim().length > 0 && command.length <= 8192
    && !/[\r\n]/.test(command);

// A room document is a plain object of at most 4 MiB as JSON.
const maxDocumentLength = 4 * 1024 * 1024;
function validDocument(document) {
    if (document === null || typeof document !== 'object' || Array.isArray(document)) return false;
    try { return JSON.stringify(document).length <= maxDocumentLength; } catch { return false; }
}

// The requests a package may make, each checked here before it reaches the authenticated API. Reads name rooms;
// a plan names a document and changes nothing; an apply is confirmed by the player in the host before anything changes;
// a command runs as the character with the package's own token, which the player allows in the host and the frame never sees.
function bridgeCall(data) {
    switch (data.type) {
        case 'topology':
        case 'document': {
            if (!validRooms(data.rooms) || !validCoordinates(data.coordinates)) return null;
            const coordinates = data.coordinates ?? null;
            return data.type === 'topology'
                ? { method: ['ReadTopology', data.rooms, coordinates], reply: 'topology-result' }
                : { method: ['ReadRoomDocument', data.rooms, coordinates], reply: 'document-result' };
        }
        case 'command': return validCommand(data.command) ? { method: ['RunCommand', data.command], reply: 'command-result' } : null;
        case 'plan': return validDocument(data.document) ? { method: ['PlanRoomDocument', data.document], reply: 'plan-result' } : null;
        case 'apply': return validDocument(data.document) ? { method: ['ApplyRoomDocument', data.document], reply: 'apply-result' } : null;
        default: return null;
    }
}

// A play subscription the frame asks for (bridge message version 1): package names the host further limits to what the
// package's ui.json declares, how it starts, and whether the player's own softcode may reach it.
const validPackages = packages => Array.isArray(packages) && packages.length <= 32
    && packages.every(name => typeof name === 'string' && name.length >= 1 && name.length <= 128);
function playSubscription(data) {
    if (data.v !== 1 || !Number.isSafeInteger(data.requestId) || !validPackages(data.packages)) return null;
    const delivery = data.delivery ?? 'each';
    if (delivery !== 'each' && delivery !== 'latest') return null;
    return { packages: data.packages, delivery, acceptSelfSent: data.acceptSelfSent === true };
}

// A package cannot download from its sandboxed frame, so the host saves a JSON file for it: a plain name, at most 2 MiB.
const maxSavedLength = 2 * 1024 * 1024;
function saveFile(environment, data) {
    if (typeof data.name !== 'string' || !/^[A-Za-z0-9][A-Za-z0-9._-]{0,79}\.json$/.test(data.name)
        || typeof data.text !== 'string' || data.text.length > maxSavedLength) return;
    const url = environment.URL.createObjectURL(new environment.Blob([data.text], { type: 'application/json' }));
    const link = environment.document.createElement('a');
    link.href = url; link.download = data.name; link.rel = 'noopener';
    environment.document.body.append(link); link.click(); link.remove();
    environment.setTimeout(() => environment.URL.revokeObjectURL(url), 1000);
}

export function mount(id, bootstrap, dotnet, environment = window) {
    const frame = environment.document.getElementById(id);
    if (!frame) throw new Error('Hosted application frame is missing.');
    if (typeof bootstrap.html !== 'string') throw new Error('Verified application HTML is missing.');
    const channel = environment.crypto.randomUUID(), hostOrigin = environment.location.origin;
    const config = structuredClone(bootstrap.config);
    let disposed = false, initialized = false, active = false, busy = false, playing = false, connection;
    const tokens = themeTokens(environment);
    const watcher = watchTheme(environment, changed => {
        if (!disposed && active) connection.postMessage({ type: 'tokens', channel, tokens: changed });
    });
    // The bridge's traffic in the console, while this browser logs the application's (app-traffic.js). Play events
    // are left to the play session, which logs each with what became of it.
    const app = typeof bootstrap.app === 'string' ? bootstrap.app : null;
    const logging = () => app !== null && environment.SharpMUSH?.appTraffic?.isOn(app) === true;
    // A message the bridge accepts may still not be JSON (a cycle); the log says so rather than stopping the call.
    const text = value => { try { return JSON.stringify(value); } catch (error) { return `(not shown: ${error.message})`; } };
    const fromFrame = (data, note) => {
        if (logging()) environment.SharpMUSH.appTraffic.log({ app, channel: 'bridge', direction: note ? 'drop' : 'out',
            title: String(data?.type ?? 'message'), sent: text(data), note, problem: Boolean(note) });
    };
    const send = message => {
        if (message.type !== 'play-event' && logging()) {
            // A refusal comes as the message's own error, or for a command as its result's.
            const error = message.error ?? message.result?.error;
            environment.SharpMUSH.appTraffic.log({ app, channel: 'bridge', direction: 'in', title: message.type,
                received: text(message), note: error ? `Refused: ${error}` : undefined, problem: Boolean(error) });
        }
        connection.postMessage(message);
    };
    const revoke = () => { active = false; if (connection) { connection.onmessage = null; connection.close(); } };
    const ready = event => {
        if (disposed || initialized || event.source !== frame.contentWindow || event.origin !== 'null'
            || event.data?.type !== 'hosted-ready' || event.data.channel !== channel || event.ports.length !== 1) return;
        initialized = true;
        environment.removeEventListener('message', ready);
        connection = event.ports[0];
        active = true;
        connection.onmessage = async event => {
            const data = event.data;
            if (disposed || !active) return;
            if (data?.channel !== channel) { fromFrame(data, 'Ignored: it names another channel than the one the host gave this page.'); return; }
            if (data.type === 'hosted-dispose') {
                fromFrame(data);
                revoke();
                if (playing) dotnet.invokeMethodAsync('PlayEndAll').catch(() => {});
                return;
            }
            if (data.type === 'save-file') { fromFrame({ type: data.type, name: data.name, length: data.text?.length }); saveFile(environment, data); return; }
            if (data.type === 'play-subscribe') {
                const subscription = playSubscription(data);
                if (!subscription) { fromFrame(data, 'Refused: a play-subscribe needs v 1, a whole-number requestId, at most 32 package names of 1 to 128 characters, and delivery "each" or "latest".'); return; }
                fromFrame(data);
                let reply;
                try {
                    reply = await dotnet.invokeMethodAsync('PlaySubscribe', subscription.packages, subscription.delivery,
                        subscription.acceptSelfSent);
                } catch { reply = null; }
                if (!disposed && active) send(reply
                    ? { type: 'play-subscribed', v: 1, channel, requestId: data.requestId, subscription: reply.subscription, state: reply.state }
                    : { type: 'play-subscribed', v: 1, channel, requestId: data.requestId, error: 'The play session could not be opened.' });
                // Its events, cached ones first, are held until the frame has the id they carry.
                if (reply) {
                    playing = true;
                    dotnet.invokeMethodAsync('PlayStart', reply.subscription).catch(() => {});
                }
                return;
            }
            if (data.type === 'play-unsubscribe') {
                fromFrame(data, Number.isSafeInteger(data.subscription) ? undefined : 'Refused: subscription is not a whole number.');
                if (Number.isSafeInteger(data.subscription)) dotnet.invokeMethodAsync('PlayUnsubscribe', data.subscription).catch(() => {});
                return;
            }
            const call = bridgeCall(data);
            if (busy || !call || !Number.isSafeInteger(data.requestId)) {
                fromFrame(data, !call ? 'Refused: not a request the host answers, or its fields are out of bounds.'
                    : !Number.isSafeInteger(data.requestId) ? 'Refused: requestId is not a whole number.'
                    : 'Refused: the host is still answering the previous request.');
                return;
            }
            fromFrame(data);
            busy = true;
            try {
                const result = await dotnet.invokeMethodAsync(...call.method);
                if (!disposed && active) send({ type: call.reply, channel, requestId: data.requestId, result });
            } catch {
                if (!disposed && active) send({ type: call.reply, channel, requestId: data.requestId,
                    error: 'The game could not answer for the current character.' });
            } finally { busy = false; }
        };
        connection.start();
        const current = themeTokens(environment);
        send({ type: 'init', channel, hostOrigin,
            instanceId: bootstrap.instanceId, configVersion: bootstrap.configVersion, config, tokens: current });
        // The theme may have changed while the frame loaded; its page still holds the tokens it was written with.
        if (JSON.stringify(current) !== JSON.stringify(tokens)) connection.postMessage({ type: 'tokens', channel, tokens: current });
        watcher.settle(current);
    };
    environment.addEventListener('message', ready);
    const document = new environment.DOMParser().parseFromString(bootstrap.html, 'text/html');
    for (const base of document.querySelectorAll('base')) base.remove();
    const base = document.createElement('base'); base.href = bootstrap.entryUrl;
    // The theme's tokens come first in the page, so the package's own styles can use them and still override them.
    const themeStyle = document.createElement('style');
    themeStyle.id = 'sharp-tokens';
    themeStyle.textContent = tokenRule(tokens);
    document.head.prepend(themeStyle);
    const script = document.createElement('script');
    script.textContent = `(${bootstrapFrame.toString()})(${JSON.stringify(channel)},${JSON.stringify(hostOrigin)});`;
    document.head.prepend(script);
    document.head.prepend(base);
    frame.srcdoc = '<!doctype html>\n' + document.documentElement.outerHTML;
    return {
        dispose() { disposed = true; watcher.stop(); revoke(); environment.removeEventListener('message', ready); },
        // One play event for one of the frame's subscriptions, as the host serialized it.
        playEvent(subscription, event) {
            if (!disposed && active) connection.postMessage({ type: 'play-event', v: 1, channel, subscription, event });
        }
    };
}
